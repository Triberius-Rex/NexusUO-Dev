// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Accounting;
using Server.Crucible.Audit;
using Server.Crucible.Kestrel;
using Server.Misc;
using Server.Network;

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

                case "/api/auth/register":
                    await HandleRegisterAsync(context);
                    return;

                case "/api/auth/password":
                    await HandleChangePasswordAsync(context);
                    return;

                case "/api/auth/signout-all":
                    await HandleSignOutAllAsync(context);
                    return;

                case "/api/auth/accounts":
                    await HandleAccountsAsync(context);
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

            if (!await IsAllowedOriginAsync(context, "/api/auth/login"))
            {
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

            IPAddress remote = context.Connection.RemoteIpAddress;

            if (remote != null && remote.IsIPv4MappedToIPv6)
            {
                remote = remote.MapToIPv4();
            }

            string address = remote?.ToString() ?? "unknown";

            if (remote != null && global::Server.Firewall.IsBlocked(remote))
            {
                PanelAudit.Record(
                    "-",
                    address,
                    "POST",
                    "/api/auth/login",
                    "refused",
                    "firewall blocked this address");

                await WriteJsonAsync(
                    context,
                    403,
                    "{\"ok\":false,\"error\":\"This address is blocked.\"}");

                return;
            }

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

        private static async Task HandleChangePasswordAsync(HttpContext context)
        {
            if (!HttpMethods.IsPost(context.Request.Method))
            {
                await WriteJsonAsync(
                    context,
                    405,
                    "{\"ok\":false,\"error\":\"Use POST to change the password.\"}");

                return;
            }

            WebSession session = WebSessions.FromRequest(context);

            if (session == null)
            {
                await WriteJsonAsync(
                    context,
                    401,
                    "{\"ok\":false,\"error\":\"Not signed in.\",\"login\":\"/login\"}");

                return;
            }

            PasswordChangeRequest request = null;

            try
            {
                request = await JsonSerializer.DeserializeAsync<PasswordChangeRequest>(
                    context.Request.Body,
                    SerializerOptions);
            }
            catch (JsonException)
            {
                request = null;
            }

            string currentPassword = request?.CurrentPassword;
            string newPassword = request?.NewPassword;
            string confirmPassword = request?.ConfirmPassword;

            if (String.IsNullOrEmpty(currentPassword) ||
                String.IsNullOrEmpty(newPassword) ||
                String.IsNullOrEmpty(confirmPassword))
            {
                await WriteJsonAsync(
                    context,
                    400,
                    "{\"ok\":false,\"error\":\"Current password, new password and confirmation are required.\"}");

                return;
            }

            if (!String.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
            {
                await WriteJsonAsync(
                    context,
                    400,
                    "{\"ok\":false,\"error\":\"The new passwords do not match.\"}");

                return;
            }

            if (!IsAcceptableNewPassword(session.Username, newPassword, out string policyMessage))
            {
                await WriteJsonAsync(
                    context,
                    400,
                    "{\"ok\":false,\"error\":" + Quote(policyMessage) + "}");

                return;
            }

            IPAddress remote = context.Connection.RemoteIpAddress;

            if (remote != null && remote.IsIPv4MappedToIPv6)
            {
                remote = remote.MapToIPv4();
            }

            string address = remote?.ToString() ?? "unknown";

            if (LoginThrottle.IsLocked(address, out TimeSpan cooldown))
            {
                PanelAudit.Record(
                    session.Username,
                    address,
                    "POST",
                    "/api/auth/password",
                    "refused",
                    "password change throttled: the address is cooling down");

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

            PasswordChangeResult result;
            string failure;

            try
            {
                result = await GameThread.Run(
                    () => ChangePassword(session.Username, currentPassword, newPassword));

                failure = null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Web Auth] Password change failed: {ex}");

                result = null;
                failure = "Could not reach the game world.";
            }

            if (failure != null || !result.Ok)
            {
                LoginThrottle.RecordFailure(address);

                PanelAudit.Record(
                    session.Username,
                    address,
                    "POST",
                    "/api/auth/password",
                    "refused",
                    failure ?? result.Error);

                await WriteJsonAsync(
                    context,
                    400,
                    "{\"ok\":false,\"error\":" +
                    Quote(failure ?? result.Error) + "}");

                return;
            }

            LoginThrottle.RecordSuccess(address);

            int webSessionsRemoved = WebSessions.RemoveAllForUser(session.Username);

            WebSessions.Clear(context);

            Console.WriteLine(
                $"[Web Auth] {session.Username} changed the account password from {address}; " +
                $"signed out {webSessionsRemoved} web session(s) and kicked " +
                $"{result.GameSessionsKicked} game session(s).");

            PanelAudit.Record(
                session.Username,
                address,
                "POST",
                "/api/auth/password",
                "ok",
                $"changed account password; signed out {webSessionsRemoved} web session(s) " +
                $"and kicked {result.GameSessionsKicked} game session(s)");

            await WriteJsonAsync(context, 200, "{\"ok\":true,\"relogin\":true}");
        }

        private static async Task HandleRegisterAsync(HttpContext context)
        {
            if (!global::Server.Crucible.Frameworks.Kestrel.KestrelHost.WebAccountCreationEnabled)
            {
                await WriteJsonAsync(
                    context,
                    403,
                    "{\"ok\":false,\"error\":\"Account registration is turned off.\"}");

                return;
            }

            if (!HttpMethods.IsPost(context.Request.Method))
            {
                await WriteJsonAsync(
                    context,
                    405,
                    "{\"ok\":false,\"error\":\"Use POST to create an account.\"}");

                return;
            }

            if (!await IsAllowedOriginAsync(context, "/api/auth/register"))
            {
                return;
            }

            RegisterRequest request = null;

            try
            {
                request = await JsonSerializer.DeserializeAsync<RegisterRequest>(
                    context.Request.Body,
                    SerializerOptions);
            }
            catch (JsonException)
            {
                request = null;
            }

            string username = request?.Username;
            string password = request?.Password;
            string confirmPassword = request?.ConfirmPassword;

            if (String.IsNullOrEmpty(username) ||
                String.IsNullOrEmpty(password) ||
                String.IsNullOrEmpty(confirmPassword))
            {
                await WriteJsonAsync(
                    context,
                    400,
                    "{\"ok\":false,\"error\":\"Account name, password and confirmation are required.\"}");

                return;
            }

            if (!String.Equals(password, confirmPassword, StringComparison.Ordinal))
            {
                await WriteJsonAsync(
                    context,
                    400,
                    "{\"ok\":false,\"error\":\"The passwords do not match.\"}");

                return;
            }

            if (!IsAcceptableNewPassword(username, password, out string policyMessage))
            {
                await WriteJsonAsync(
                    context,
                    400,
                    "{\"ok\":false,\"error\":" + Quote(policyMessage) + "}");

                return;
            }

            IPAddress remote = context.Connection.RemoteIpAddress;

            if (remote != null && remote.IsIPv4MappedToIPv6)
            {
                remote = remote.MapToIPv4();
            }

            string address = remote?.ToString() ?? "unknown";

            if (remote != null && global::Server.Firewall.IsBlocked(remote))
            {
                PanelAudit.Record(
                    "-",
                    address,
                    "POST",
                    "/api/auth/register",
                    "refused",
                    "firewall blocked this address");

                await WriteJsonAsync(
                    context,
                    403,
                    "{\"ok\":false,\"error\":\"This address is blocked.\"}");

                return;
            }

            //
            // Per-address registration limit, checked before the game thread
            // and before any password hashing. A successful registration
            // still counts, so a script cannot create accounts back to back.
            //
            if (RegistrationThrottle.IsLocked(address, out TimeSpan registrationCooldown))
            {
                PanelAudit.Record(
                    username ?? "-",
                    address,
                    "POST",
                    "/api/auth/register",
                    "refused",
                    "registration throttled: the address is cooling down");

                int registrationMinutes = Math.Max(
                    1,
                    (int)Math.Ceiling(registrationCooldown.TotalMinutes));

                await WriteJsonAsync(
                    context,
                    429,
                    "{\"ok\":false,\"error\":" +
                    Quote(
                        "Too many account registrations from this address. " +
                        "Try again in " + registrationMinutes + " minute(s).") +
                    "}");

                return;
            }

            RegistrationThrottle.RecordAttempt(address);

            LoginResult result;
            string failure;

            try
            {
                result = await GameThread.Run(
                    () => RegisterAccount(username, password, remote));

                failure = null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Web Auth] Registration failed: {ex}");

                result = null;
                failure = "Could not reach the game world.";
            }

            if (failure != null || !result.Ok)
            {
                PanelAudit.Record(
                    username ?? "-",
                    address,
                    "POST",
                    "/api/auth/register",
                    "refused",
                    failure ?? result.Error);

                await WriteJsonAsync(
                    context,
                    400,
                    "{\"ok\":false,\"error\":" +
                    Quote(failure ?? result.Error) + "}");

                return;
            }

            WebSession session = WebSessions.Create(
                result.Username,
                result.AccessLevel);

            WebSessions.Attach(context, session);

            Console.WriteLine(
                $"[Web Auth] {session.Username} registered from {address}.");

            PanelAudit.Record(
                session.Username,
                address,
                "POST",
                "/api/auth/register",
                "ok",
                "created account and signed in as " + session.AccessLevel);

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

        private static async Task HandleSignOutAllAsync(HttpContext context)
        {
            if (!HttpMethods.IsPost(context.Request.Method))
            {
                await WriteJsonAsync(
                    context,
                    405,
                    "{\"ok\":false,\"error\":\"Use POST to sign an account out.\"}");

                return;
            }

            WebSession session = WebSessions.FromRequest(context);

            if (session == null)
            {
                await WriteJsonAsync(
                    context,
                    401,
                    "{\"ok\":false,\"error\":\"Not signed in.\",\"login\":\"/login\"}");

                return;
            }

            string address = RemoteAddress(context);

            if (session.AccessLevel < WebSessions.OwnerMinimumAccess)
            {
                PanelAudit.Record(
                    session.Username,
                    address,
                    "POST",
                    "/api/auth/signout-all",
                    "refused",
                    "sign out every session requires Owner access");

                await WriteJsonAsync(
                    context,
                    403,
                    "{\"ok\":false,\"error\":\"Owner access is required.\"}");

                return;
            }

            SignOutRequest request = null;

            try
            {
                request = await JsonSerializer.DeserializeAsync<SignOutRequest>(
                    context.Request.Body,
                    SerializerOptions);
            }
            catch (JsonException)
            {
                request = null;
            }

            string username = request?.Username?.Trim();

            if (String.IsNullOrEmpty(username))
            {
                await WriteJsonAsync(
                    context,
                    400,
                    "{\"ok\":false,\"error\":\"An account name is required.\"}");

                return;
            }

            int removed = WebSessions.RemoveAllForUser(username);

            Console.WriteLine(
                $"[Web Auth] {session.Username} signed out {removed} web session(s) for {username}.");

            PanelAudit.Record(
                session.Username,
                address,
                "POST",
                "/api/auth/signout-all",
                "ok",
                $"signed out {removed} web session(s) for {username}");

            await WriteJsonAsync(
                context,
                200,
                "{\"ok\":true,\"removed\":" + removed + "}");
        }

        //
        // The same new-password rules for both web forms: long enough,
        // printable, and not the account name itself. Existing accounts keep
        // signing in with a password made before these rules; they apply only
        // when a password is chosen or changed.
        //
        internal static bool IsAcceptableNewPassword(
            string username,
            string password,
            out string message)
        {
            if (!AccountHandler.IsPasswordLongEnough(password, out message))
            {
                return false;
            }

            if (!AccountHandler.IsPasswordPrintable(password))
            {
                message = "Password must use only printable characters.";
                return false;
            }

            return AccountHandler.IsPasswordDifferentFromName(
                username,
                password,
                out message);
        }

        //
        // A signed-in Owner's account list for the Accounts page. It shows only
        // the name, rank and whether a game client is in the world; it never
        // returns a password field, an address or a character list.
        //
        private static async Task HandleAccountsAsync(HttpContext context)
        {
            if (!HttpMethods.IsGet(context.Request.Method))
            {
                await WriteJsonAsync(
                    context,
                    405,
                    "{\"ok\":false,\"error\":\"Use GET to list accounts.\"}");

                return;
            }

            WebSession session = WebSessions.FromRequest(context);

            if (session == null)
            {
                await WriteJsonAsync(
                    context,
                    401,
                    "{\"ok\":false,\"error\":\"Not signed in.\",\"login\":\"/login\"}");

                return;
            }

            string address = RemoteAddress(context);

            if (session.AccessLevel < WebSessions.OwnerMinimumAccess)
            {
                PanelAudit.Record(
                    session.Username,
                    address,
                    "GET",
                    "/api/auth/accounts",
                    "refused",
                    "the account list requires Owner access");

                await WriteJsonAsync(
                    context,
                    403,
                    "{\"ok\":false,\"error\":\"Owner access is required.\"}");

                return;
            }

            var rows = new List <IAccount>();

            foreach (IAccount account in Accounts.GetAccounts())
            {
                if (account != null)
                {
                    rows.Add(account);
                }
            }

            rows.Sort(
                (left, right) => StringComparer.OrdinalIgnoreCase.Compare(
                    left.Username,
                    right.Username));

            var json = new System.Text.StringBuilder();

            json.Append("{\"ok\":true,\"accounts\":[");

            for (int index = 0; index < rows.Count; index++)
            {
                if (index > 0)
                {
                    json.Append(',');
                }

                IAccount account = rows[index];

                json.Append("{\"username\":")
                    .Append(Quote(account.Username))
                    .Append(",\"accessLevel\":")
                    .Append(Quote(account.AccessLevel))
                    .Append(",\"inGame\":")
                    .Append(Boolean(IsAccountInGame(account.Username)))
                    .Append('}');
            }

            json.Append("]}");

            await WriteJsonAsync(context, 200, json.ToString());
        }

        //
        // True while a game client for this account has a character in the
        // world. Sitting at the character list is not counted.
        //
        private static bool IsAccountInGame(string username)
        {
            for (int index = 0; index < NetState.Instances.Count; index++)
            {
                NetState state = NetState.Instances[index];

                if (state != null &&
                    state.Mobile != null &&
                    state.Account != null &&
                    String.Equals(
                        state.Account.Username,
                        username,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static PasswordChangeResult ChangePassword(
            string username,
            string currentPassword,
            string newPassword)
        {
            IAccount account = Accounts.GetAccount(username);

            if (account == null || account.Banned)
            {
                return PasswordChangeResult.Failed("Account not found.");
            }

            if (!account.CheckPassword(currentPassword))
            {
                return PasswordChangeResult.Failed("Current password is incorrect.");
            }

            account.SetPassword(newPassword);

            int kicked = KickGameSessions(username);

            return PasswordChangeResult.Success(kicked);
        }

        private static LoginResult RegisterAccount(
            string username,
            string password,
            IPAddress address)
        {
            Account account = AccountHandler.RegisterAccount(
                username,
                password,
                address,
                out string error);

            if (account == null)
            {
                return LoginResult.Failed(error ?? "The account could not be created.");
            }

            return LoginResult.Success(account.Username, account.AccessLevel);
        }

        //
        // Disconnects every game client signed in with this account. This
        // runs on the game thread inside ChangePassword, and mirrors [Kick:
        // the client is told why and its connection is closed.
        //
        private static int KickGameSessions(string username)
        {
            var targets = new List<NetState>();

            for (int i = 0; i < NetState.Instances.Count; i++)
            {
                NetState state = NetState.Instances[i];

                if (state != null &&
                    state.Account != null &&
                    String.Equals(state.Account.Username, username, StringComparison.OrdinalIgnoreCase))
                {
                    targets.Add(state);
                }
            }

            for (int i = 0; i < targets.Count; i++)
            {
                NetState state = targets[i];

                if (state.Mobile != null)
                {
                    state.Mobile.SendMessage(
                        "Your account password was changed. Sign in again with the new password.");
                }

                state.Dispose();
            }

            return targets.Count;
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

        //
        // The sign-in and registration forms run before a session exists, so
        // they have no CSRF token to carry. A browser still sends Origin (or
        // Referer) on a POST; when that names another host the request is
        // refused before the body is read or a password is checked.
        //
        private static async Task<bool> IsAllowedOriginAsync(
            HttpContext context,
            string route)
        {
            if (WebSessions.IsTrustedOrigin(context))
            {
                return true;
            }

            PanelAudit.Record(
                "-",
                RemoteAddress(context),
                context.Request.Method,
                route,
                "refused",
                "cross-origin request refused");

            await WriteJsonAsync(
                context,
                403,
                "{\"ok\":false,\"error\":\"Cross-site requests are not allowed here.\"}");

            return false;
        }

        private static string RemoteAddress(HttpContext context)
        {
            IPAddress remote = context.Connection.RemoteIpAddress;

            if (remote != null && remote.IsIPv4MappedToIPv6)
            {
                remote = remote.MapToIPv4();
            }

            return remote?.ToString() ?? "unknown";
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

        private sealed class PasswordChangeRequest
        {
            public string CurrentPassword { get; set; }

            public string NewPassword { get; set; }

            public string ConfirmPassword { get; set; }
        }

        private sealed class SignOutRequest
        {
            public string Username { get; set; }
        }

        private sealed class RegisterRequest
        {
            public string Username { get; set; }

            public string Password { get; set; }

            public string ConfirmPassword { get; set; }
        }

        private sealed class PasswordChangeResult
        {
            public bool Ok { get; private set; }

            public string Error { get; private set; }

            public int GameSessionsKicked { get; private set; }

            public static PasswordChangeResult Failed(string error)
            {
                return new PasswordChangeResult
                {
                    Ok = false,
                    Error = error
                };
            }

            public static PasswordChangeResult Success(int gameSessionsKicked)
            {
                return new PasswordChangeResult
                {
                    Ok = true,
                    GameSessionsKicked = gameSessionsKicked
                };
            }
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
