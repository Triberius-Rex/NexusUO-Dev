// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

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
        //
        // The raw token, held only by the request that created the session, so
        // Attach can put it in the cookie. A session restored from the file
        // has no token: its key is the hash.
        //
        public string Token { get; set; }

        //
        // The SHA-256 hex of the token. This is the dictionary key and the only
        // thing the session file holds.
        //
        public string Hash { get; set; }

        public string Username { get; set; }

        public AccessLevel AccessLevel { get; set; }

        public DateTime CreatedUtc { get; set; }

        //
        // The idle timeout: every request pushes it out by Lifetime. A session
        // that sits unused for that long ends whatever its absolute limit is.
        //
        public DateTime ExpiresUtc { get; set; }

        //
        // The absolute timeout: CreatedUtc plus AbsoluteLifetime. A request
        // cannot push this one out, so a stolen cookie stops working after a
        // week even if it is used every hour.
        //
        public DateTime HardExpiresUtc { get; set; }

        //
        // When this session was last written to the file, so an idle timeout
        // that moves by seconds does not cause a write per request.
        //
        public DateTime SavedUtc { get; set; }

        public bool IsExpired =>
            DateTime.UtcNow >= ExpiresUtc || DateTime.UtcNow >= HardExpiresUtc;

        public bool CanUseTools =>
            AccessLevel >= WebSessions.MinimumAccess;
    }

    //
    // What the account table says about the owner of a restored session. The
    // table lives in Scripts and Server cannot reference it, so Scripts hands
    // WebSessions this shape through AccountResolver at start up.
    //
    public sealed class SessionAccount
    {
        public string Username { get; set; }

        public AccessLevel AccessLevel { get; set; }
    }

    public static class WebSessions
    {
        //
        // Set by Scripts/Crucible/Frameworks/Kestrel/WebSessionAccounts.cs.
        // Answers null when the account is gone or banned. While it is null,
        // LoadFromDisk leaves the file alone rather than signing everybody out.
        //
        public static Func<string, SessionAccount> AccountResolver { get; set; }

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

        //
        // The config page writes files the shard reads at start up, and a
        // wrong value can stop the next boot or lock every account out of
        // the panel. Owner is the top of the rank order, so Developer and
        // CoOwner are refused as well. See Documentation/Engineering/config.md.
        //
        public static AccessLevel OwnerMinimumAccess = AccessLevel.Owner;

        //
        // A ceiling on the rows in web-sessions.json. Each signed-in browser
        // is one row, so a normal panel has a handful; the cap stops a stuck
        // client or script from growing the file without bound. When the cap
        // is reached, the rows that expire soonest are dropped first.
        //
        public const int MaxStoredSessions = 128;

        public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

        //
        // A signed-in session ends after this long even if it is used without a
        // break. Seven days is longer than a rebuild cycle and shorter than a
        // month of a forgotten tab.
        //
        public static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromDays(7);

        //
        // How far the idle timeout must move before the file is rewritten. Every
        // request slides it, and a write per request would put disk I/O on every
        // page load for no gain.
        //
        private static readonly TimeSpan PersistEvery = TimeSpan.FromMinutes(10);

        //
        // Keyed by the token hash, so a session loaded from disk can be found
        // from the cookie without the token itself ever being stored.
        //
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

            DateTime now = DateTime.UtcNow;

            var session = new WebSession
            {
                Token = token,
                Hash = SessionStore.Hash(token),
                Username = username,
                AccessLevel = accessLevel,
                CreatedUtc = now,
                ExpiresUtc = now + Lifetime,
                HardExpiresUtc = now + AbsoluteLifetime,
                SavedUtc = now
            };

            _sessions[session.Hash] = session;

            Persist();

            return session;
        }

        //
        // Reads Saves/Crucible/web-sessions.json and puts back every session
        // that is still inside both timeouts and whose account still exists. The
        // rank comes from the account, not from the file, so a demotion or a
        // deleted account takes effect at the next start.
        //
        // Called once, from KestrelHost.Start, after the accounts are loaded.
        //
        public static int LoadFromDisk()
        {
            List<StoredSession> rows = SessionStore.Read();

            if (rows.Count == 0)
            {
                return 0;
            }

            if (AccountResolver == null)
            {
                //
                // Scripts has not registered the account lookup yet. The rows
                // are still valid, so the file is left as it is and the next
                // start can use them.
                //
                Console.WriteLine(
                    "WARNING: the web session file was not read because the " +
                    "account lookup is not registered yet.");

                return 0;
            }

            DateTime now = DateTime.UtcNow;
            int kept = 0;
            int dropped = 0;

            if (rows.Count > MaxStoredSessions)
            {
                int overCap = rows.Count - MaxStoredSessions;

                rows = rows
                    .OrderByDescending(row => row.ExpiresUtc)
                    .ThenByDescending(row => row.CreatedUtc)
                    .Take(MaxStoredSessions)
                    .ToList();

                dropped += overCap;
            }

            foreach (StoredSession row in rows)
            {
                if (row.ExpiresUtc <= now || now >= row.CreatedUtc + AbsoluteLifetime)
                {
                    dropped++;
                    continue;
                }

                SessionAccount account = Resolve(row.Username);

                if (account == null)
                {
                    dropped++;
                    continue;
                }

                var session = new WebSession
                {
                    Token = null,
                    Hash = row.Hash,
                    Username = account.Username,
                    AccessLevel = account.AccessLevel,
                    CreatedUtc = row.CreatedUtc,
                    ExpiresUtc = row.ExpiresUtc,
                    HardExpiresUtc = row.CreatedUtc + AbsoluteLifetime,
                    SavedUtc = now
                };

                _sessions[session.Hash] = session;

                kept++;
            }

            if (dropped > 0)
            {
                Persist();
            }

            return kept;
        }

        public static WebSession Find(string token)
        {
            string hash = SessionStore.Hash(token);

            if (hash == null)
            {
                return null;
            }

            if (!_sessions.TryGetValue(hash, out WebSession session))
            {
                return null;
            }

            if (session.IsExpired)
            {
                Remove(session);

                return null;
            }

            DateTime now = DateTime.UtcNow;

            session.ExpiresUtc = now + Lifetime;

            if (now - session.SavedUtc >= PersistEvery)
            {
                session.SavedUtc = now;

                Persist();
            }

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

        //
        // The CSRF token for one session. It is derived from the session hash,
        // so it needs no new field in web-sessions.json and a session restored
        // from the file gets the same token its page was given. A request that
        // carries this value for a different session is refused.
        //
        public static string CsrfToken(WebSession session)
        {
            if (session == null || String.IsNullOrEmpty(session.Hash))
            {
                return null;
            }

            return SessionStore.Hash("crucible-csrf:" + session.Hash);
        }

        public static bool ValidateCsrf(WebSession session, string token)
        {
            string expected = CsrfToken(session);

            if (expected == null || String.IsNullOrEmpty(token))
            {
                return false;
            }

            byte[] wanted = Encoding.UTF8.GetBytes(expected);
            byte[] given = Encoding.UTF8.GetBytes(token.Trim().ToLowerInvariant());

            return CryptographicOperations.FixedTimeEquals(wanted, given);
        }

        public static void Remove(WebSession session)
        {
            if (session == null || String.IsNullOrEmpty(session.Hash))
            {
                return;
            }

            if (_sessions.TryRemove(session.Hash, out _))
            {
                Persist();
            }
        }

        //
        // Signs every web session for one account out at once. A password
        // change uses it so another browser that still holds the old session
        // cookie cannot stay signed in.
        //
        public static int RemoveAllForUser(string username)
        {
            if (String.IsNullOrEmpty(username))
            {
                return 0;
            }

            int removed = 0;

            foreach (var pair in _sessions)
            {
                if (pair.Value != null &&
                    String.Equals(pair.Value.Username, username, StringComparison.OrdinalIgnoreCase) &&
                    _sessions.TryRemove(pair.Key, out _))
                {
                    removed++;
                }
            }

            if (removed > 0)
            {
                Persist();
            }

            return removed;
        }

        public static void Remove(string token)
        {
            string hash = SessionStore.Hash(token);

            if (hash != null && _sessions.TryRemove(hash, out _))
            {
                Persist();
            }
        }

        //
        // True when a public form post did not come from another site. A
        // browser sends Origin on a POST and Referer on older browsers and some
        // links, so either is compared with the Host this request carried. A
        // request with neither header is not from a browser form, or came from
        // a client that is not trying to ride a visitor's cookies, and is
        // allowed. Origin "null" (a sandboxed frame or a data: URL) is refused.
        //
        public static bool IsTrustedOrigin(HttpContext context)
        {
            if (context == null)
            {
                return false;
            }

            string origin = context.Request.Headers["Origin"].ToString().Trim();

            if (origin.Length > 0)
            {
                return OriginMatchesHost(context, origin);
            }

            string referer = context.Request.Headers["Referer"].ToString().Trim();

            if (referer.Length > 0)
            {
                return OriginMatchesHost(context, referer);
            }

            return true;
        }

        private static bool OriginMatchesHost(HttpContext context, string value)
        {
            if (String.Equals(value, "null", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!Uri.TryCreate(value, UriKind.Absolute, out Uri uri))
            {
                return false;
            }

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            {
                return false;
            }

            string host = context.Request.Host.Value;

            if (String.IsNullOrEmpty(host))
            {
                return false;
            }

            return String.Equals(uri.Authority, host, StringComparison.OrdinalIgnoreCase);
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

                    // A session cookie is only sent over TLS. On the plain
                    // HTTP listener the browser still accepts it, but it is
                    // not marked Secure, so a site served over HTTPS keeps its
                    // cookie out of a clear-text request. See Config/Kestrel.cfg.
                    Secure = IsSecure(context)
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
                    Secure = IsSecure(context)
                });
        }

        //
        // Set in Config/Kestrel.cfg when a reverse proxy ends TLS and forwards
        // plain HTTP to the shard. Off by default: without it any client could
        // claim its link was encrypted.
        //
        private static readonly bool TrustForwardedProto =
            Config.Get("Kestrel.TrustForwardedProto", false);

        //
        // True when this request arrived over TLS, so the cookie carries the
        // same flag it was set with. Clearing a cookie with a different Secure
        // flag would leave it in the browser.
        //
        private static bool IsSecure(HttpContext context)
        {
            if (context == null)
            {
                return false;
            }

            if (context.Request.IsHttps)
            {
                return true;
            }

            if (!TrustForwardedProto)
            {
                return false;
            }

            string forwarded = context.Request.Headers["X-Forwarded-Proto"];

            if (String.IsNullOrEmpty(forwarded))
            {
                return false;
            }

            //
            // A chain of proxies appends its own entry, so the first one is
            // the scheme the browser used.
            //
            int comma = forwarded.IndexOf(',');

            if (comma >= 0)
            {
                forwarded = forwarded.Substring(0, comma);
            }

            return String.Equals(
                forwarded.Trim(),
                "https",
                StringComparison.OrdinalIgnoreCase);
        }

        private static void Prune()
        {
            if (_sessions.IsEmpty)
            {
                return;
            }

            bool removed = false;

            foreach (var pair in _sessions)
            {
                if (pair.Value.IsExpired && _sessions.TryRemove(pair.Key, out _))
                {
                    removed = true;
                }
            }

            if (removed)
            {
                Persist();
            }
        }

        private static SessionAccount Resolve(string username)
        {
            Func<string, SessionAccount> resolver = AccountResolver;

            if (resolver == null)
            {
                return null;
            }

            try
            {
                return resolver(username);
            }
            catch (Exception e)
            {
                Console.WriteLine(
                    "WARNING: the account lookup failed for a stored session (" +
                    e.Message + ").");

                return null;
            }
        }

        private static void Persist()
        {
            SessionStore.Write(_sessions.Values);
        }
    }
}
