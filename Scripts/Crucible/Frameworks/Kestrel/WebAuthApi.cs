using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Accounting;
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

        private const int MaxAttempts = 5;

        private static readonly TimeSpan AttemptWindow = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan LockoutTime = TimeSpan.FromMinutes(1);

        private static readonly object _attemptLock = new object();

        private static readonly Dictionary<string, AttemptRecord> _attempts =
            new Dictionary<string, AttemptRecord>(StringComparer.OrdinalIgnoreCase);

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

            if (IsLockedOut(address))
            {
                await WriteJsonAsync(
                    context,
                    429,
                    "{\"ok\":false,\"error\":\"Too many attempts. Try again in a minute.\"}");

                return;
            }

            LoginResult result;
            string failure;

            try
            {
                result = await OnGameThread(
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
                RecordFailure(address);

                await WriteJsonAsync(
                    context,
                    401,
                    "{\"ok\":false,\"error\":" +
                    Quote(failure ?? result.Error) + "}");

                return;
            }

            ClearFailures(address);

            WebSession session = WebSessions.Create(
                result.Username,
                result.AccessLevel);

            WebSessions.Attach(context, session);

            Console.WriteLine(
                $"[Web Auth] {session.Username} signed in from {address}.");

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
                WebSessions.Remove(session.Token);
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

        private static Task<T> OnGameThread<T>(Func<T> action)
        {
            var completion = new TaskCompletionSource<T>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            Timer.DelayCall(TimeSpan.Zero, () =>
            {
                try
                {
                    completion.TrySetResult(action());
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            });

            return completion.Task;
        }

        private static bool IsLockedOut(string address)
        {
            lock (_attemptLock)
            {
                if (!_attempts.TryGetValue(address, out AttemptRecord record))
                {
                    return false;
                }

                if (record.LockedUntilUtc > DateTime.UtcNow)
                {
                    return true;
                }

                return false;
            }
        }

        private static void RecordFailure(string address)
        {
            lock (_attemptLock)
            {
                if (!_attempts.TryGetValue(address, out AttemptRecord record) ||
                    DateTime.UtcNow - record.FirstUtc > AttemptWindow)
                {
                    record = new AttemptRecord
                    {
                        FirstUtc = DateTime.UtcNow
                    };

                    _attempts[address] = record;
                }

                record.Count++;

                if (record.Count >= MaxAttempts)
                {
                    record.LockedUntilUtc = DateTime.UtcNow + LockoutTime;
                    record.Count = 0;
                    record.FirstUtc = DateTime.UtcNow;
                }
            }
        }

        private static void ClearFailures(string address)
        {
            lock (_attemptLock)
            {
                _attempts.Remove(address);
            }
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

        private sealed class AttemptRecord
        {
            public int Count { get; set; }

            public DateTime FirstUtc { get; set; }

            public DateTime LockedUntilUtc { get; set; }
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
