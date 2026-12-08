using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;

using Microsoft.AspNetCore.Http;

namespace Server.Crucible.Kestrel
{
    //
    // A signed in Crucible WebUX visitor.
    //
    // The token is only ever sent to the browser in an HttpOnly
    // cookie, it is never echoed back in a response body.
    //
    public sealed class WebSession
    {
        public string Token { get; set; }

        public string Username { get; set; }

        public AccessLevel AccessLevel { get; set; }

        public DateTime CreatedUtc { get; set; }

        public DateTime ExpiresUtc { get; set; }

        public bool IsExpired => DateTime.UtcNow >= ExpiresUtc;

        public bool CanUseTools =>
            AccessLevel >= WebSessions.MinimumAccess;
    }

    public static class WebSessions
    {
        public const string CookieName = "crucible_web";

        //
        // Access level required for the spawn manager, both the page
        // and its API. Lower ranked accounts can sign in and use the
        // rest of the WebUX but are refused there.
        //
        public static AccessLevel MinimumAccess = AccessLevel.GameMaster;

        //
        // The Prototyping Lab is one rank stricter than the spawn
        // manager: it authors definitions and behaviour graphs, which
        // can create arbitrary world content on the next spawn. Seer
        // and above may use it.
        //
        public static AccessLevel LabMinimumAccess = AccessLevel.Seer;

        public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

        private static readonly ConcurrentDictionary<string, WebSession> _sessions =
            new ConcurrentDictionary<string, WebSession>(StringComparer.Ordinal);

        public static WebSession Create(string username, AccessLevel accessLevel)
        {
            Prune();

            byte[] tokenBytes = new byte[32];

            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(tokenBytes);
            }

            string token = Convert.ToBase64String(tokenBytes)
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');

            var session = new WebSession
            {
                Token = token,
                Username = username,
                AccessLevel = accessLevel,
                CreatedUtc = DateTime.UtcNow,
                ExpiresUtc = DateTime.UtcNow + Lifetime
            };

            _sessions[token] = session;

            return session;
        }

        public static WebSession Find(string token)
        {
            if (String.IsNullOrEmpty(token))
            {
                return null;
            }

            if (!_sessions.TryGetValue(token, out WebSession session))
            {
                return null;
            }

            if (session.IsExpired)
            {
                Remove(token);

                return null;
            }

            session.ExpiresUtc = DateTime.UtcNow + Lifetime;

            return session;
        }

        public static WebSession FromRequest(HttpContext context)
        {
            if (context == null)
            {
                return null;
            }

            return Find(context.Request.Cookies[CookieName]);
        }

        public static void Remove(string token)
        {
            if (!String.IsNullOrEmpty(token))
            {
                _sessions.TryRemove(token, out _);
            }
        }

        public static void Attach(HttpContext context, WebSession session)
        {
            context.Response.Cookies.Append(
                CookieName,
                session.Token,
                new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Path = "/",
                    MaxAge = Lifetime,
                    IsEssential = true,

                    // The web host speaks plain HTTP on the local network.
                    Secure = false
                });
        }

        public static void Clear(HttpContext context)
        {
            context.Response.Cookies.Delete(
                CookieName,
                new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Path = "/",
                    IsEssential = true,
                    Secure = false
                });
        }

        private static void Prune()
        {
            if (_sessions.IsEmpty)
            {
                return;
            }

            foreach (var pair in _sessions)
            {
                if (pair.Value.IsExpired)
                {
                    Remove(pair.Key);
                }
            }
        }
    }
}
