using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Accounting;
using Server.Crucible.Audit;
using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Kestrel.Auth
{
    //
    // Signs the WebUX in against the accounts stored by the game
    // server. Password verification uses Account.CheckPassword, so
    // the configured hash mode (plain, MD5, SHA1, SHA512) is honoured
    // and old hashes are upgraded on a successful sign in.
    //
    public sealed class WebAuthApi : IKestrelApi
    {
        private const string Prefix = "/api/auth/";

        private static readonly JsonSerializerOptions SerializerOptions =
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };

        public string Name => "Web Auth";

        public bool CanHandle(string path)
        {
            return path != null &&
                   path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public async Task HandleAsync(HttpContext context, string path)
        {
            switch (path)
            {
                case "/api/auth/session":
                    await HandleSessionAsync(context);
                    return;

                case "/api/auth/login":
                    await HandleLoginAsync(context);
                    return;

                case "/api/auth/logout":
                    await HandleLogoutAsync(context);
                    return;
            }

            await WriteJsonAsync(
                context,
                404,
                "{\"ok\":false,\"error\":\"Unknown auth route.\"}");
        }

        private static async Task HandleSessionAsync(HttpContext context)
        {
            WebSession session = WebSessions.FromRequest(context);

            if (session == null)
            {
                await WriteJsonAsync(
                    context,
                    200,
                    "{\"authenticated\":false" +
                    ",\"minimumAccess\":" + Quote(WebSessions.MinimumAccess) +
                    "}");

                return;
            }

            await WriteJsonAsync(
                context,
                200,
                "{\"authenticated\":true" +
                ",\"username\":" + Quote(session.Username) +
                ",\"accessLevel\":" + Quote(session.AccessLevel) +
                ",\"canUseTools\":" + Boolean(session.CanUseTools) +
                ",\"minimumAccess\":" + Quote(WebSessions.MinimumAccess) +
                "}");
        }

        private static async Task HandleLoginAsync(HttpContext context)
        {
            if (!HttpMethods.IsPost(context.Request.Method))
            {
                await WriteJsonAsync(
                    context,
                    405,
                    "{\"ok\":false,\"error\":\"Use POST to sign in.\"}");

                return;
            }

            LoginRequest request = null;

            try
            {
                request = await JsonSerializer.DeserializeAsync<LoginRequest>(
                    context.Request.Body,
                    SerializerOptions);
            }
            catch (JsonException)
            {
                request = null;
            }

            string username = request?.Username?.Trim();
            string password = request?.Password;

            if (String.IsNullOrEmpty(username) || String.IsNullOrEmpty(password))
            {
                await WriteJsonAsync(
                    context,
                    400,
                    "{\"ok\":false,\"error\":\"Account and password are required.\"}");

                return;
            }

            string address =
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            //
            // Shared with the game login, so both surfaces stop at the same
            // number of failures from one address.
            //
            if (LoginThrottle.IsLocked(address, out TimeSpan cooldown))
            {
                PanelAudit.Record(
                    "-",
                    address,
                    "POST",
                    "/api/auth/login",
                    "refused",
                    "sign-in throttled: the address is cooling down");

                int minutes = Math.Max(
                    1,
                    (int)Math.Ceiling(cooldown.TotalMinutes));

                await WriteJsonAsync(
                    context,
                    429,
                    "{\"ok\":false,\"error\":" +
                    Quote(
                        "Too many failed sign-ins. Try again in " +
                        minutes + " minute(s).") +
                    "}");

                return;
            }

            LoginResult result;
            string failure;

            try
            {
                result = await GameThread.Run(
                    () => ValidateAccount(username, password));

                failure = null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Web Auth] Sign in failed: {ex}");

                result = null;
                failure = "Could not reach the game world.";
            }

            if (failure != null || !result.Ok)
            {
                LoginThrottle.RecordFailure(address);

                //
                // The account name is recorded and the password never is: the
                // summary is written here from named values, not from the
                // request body.
                //
                PanelAudit.Record(
                    username ?? "-",
                    address,
                    "POST",
                    "/api/auth/login",
                    "refused",
                    failure ?? result.Error);

                await WriteJsonAsync(
                    context,
                    401,
                    "{\"ok\":false,\"error\":" +
                    Quote(failure ?? result.Error) + "}");

                return;
            }

            LoginThrottle.RecordSuccess(address);

            WebSession session = WebSessions.Create(
                result.Username,
                result.AccessLevel);

            WebSessions.Attach(context, session);

            Console.WriteLine(
                $"[Web Auth] {session.Username} signed in from {address}.");

            PanelAudit.Record(
                session.Username,
                address,
                "POST",
                "/api/auth/login",
                "ok",
                "signed in as " + session.AccessLevel);

            await WriteJsonAsync(
                context,
                200,
                "{\"ok\":true" +
                ",\"username\":" + Quote(session.Username) +
                ",\"accessLevel\":" + Quote(session.AccessLevel) +
                ",\"canUseTools\":" + Boolean(session.CanUseTools) +
                ",\"minimumAccess\":" + Quote(WebSessions.MinimumAccess) +
                "}");
        }

        private static async Task HandleLogoutAsync(HttpContext context)
        {
            WebSession session = WebSessions.FromRequest(context);

            if (session != null)
            {
                WebSessions.Remove(session);
            }

            WebSessions.Clear(context);

            await WriteJsonAsync(context, 200, "{\"ok\":true}");
        }

        private static LoginResult ValidateAccount(string username, string password)
        {
            IAccount account = Accounts.GetAccount(username);

            if (account == null || account.Banned || !account.CheckPassword(password))
            {
                return LoginResult.Failed("Invalid account or password.");
            }

            return LoginResult.Success(account.Username, account.AccessLevel);
        }

        private static async Task WriteJsonAsync(
            HttpContext context,
            int status,
            string json)
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            context.Response.Headers["Cache-Control"] = "no-store";

            await context.Response.WriteAsync(json);
        }

        private static string Quote(object value)
        {
            return JsonSerializer.Serialize(
                value?.ToString() ?? String.Empty);
        }

        private static string Boolean(bool value)
        {
            return value ? "true" : "false";
        }

        private sealed class LoginRequest
        {
            public string Username { get; set; }

            public string Password { get; set; }
        }

        private sealed class LoginResult
        {
            public bool Ok { get; private set; }

            public string Error { get; private set; }

            public string Username { get; private set; }

            public AccessLevel AccessLevel { get; private set; }

            public static LoginResult Failed(string error)
            {
                return new LoginResult
                {
                    Ok = false,
                    Error = error
                };
            }

            public static LoginResult Success(
                string username,
                AccessLevel accessLevel)
            {
                return new LoginResult
                {
                    Ok = true,
                    Username = username,
                    AccessLevel = accessLevel
                };
            }
        }
    }
}
