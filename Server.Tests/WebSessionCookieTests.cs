// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Frameworks.Kestrel;
using Server.Crucible.Kestrel;

using Xunit;

namespace Server.Tests
{
    //
    // The cookie flag is checked through the call the panel makes, so the test
    // sees the header the browser would receive. Config/Kestrel.cfg is not
    // present beside the test binaries, so Kestrel.TrustForwardedProto is off,
    // which is the shipped setting.
    //
    public class WebSessionCookieTests
    {
        private static string IssueCookie(string scheme, string forwardedProto)
        {
            var context = new DefaultHttpContext();

            context.Request.Scheme = scheme;

            if (forwardedProto != null)
            {
                context.Request.Headers["X-Forwarded-Proto"] = forwardedProto;
            }

            WebSessions.Attach(context, WebSessions.Create("tester", AccessLevel.Player));

            return context.Response.Headers.SetCookie.ToString();
        }

        private static bool IsSecure(string setCookie) =>
            setCookie
                .Split(';')
                .Any(part => string.Equals(
                    part.Trim(),
                    "Secure",
                    StringComparison.OrdinalIgnoreCase));

        [Fact]
        public void RemoveAllForUserSignsOutEverySessionForThatAccount()
        {
            string username = "session-test-" + Guid.NewGuid().ToString("N");

            WebSession first = WebSessions.Create(username, AccessLevel.Player);
            WebSession second = WebSessions.Create(username, AccessLevel.Player);
            WebSession other = WebSessions.Create(username + "-other", AccessLevel.Player);

            try
            {
                Assert.Equal(2, WebSessions.RemoveAllForUser(username));
                Assert.Null(WebSessions.Find(first.Token));
                Assert.Null(WebSessions.Find(second.Token));
                Assert.NotNull(WebSessions.Find(other.Token));
            }
            finally
            {
                WebSessions.Remove(other);
            }
        }

        [Fact]
        public void CsrfTokenIsStableAndBoundToTheSession()
        {
            WebSession first = WebSessions.Create(
                "csrf-test-" + Guid.NewGuid().ToString("N"),
                AccessLevel.Player);
            WebSession second = WebSessions.Create(
                "csrf-test-" + Guid.NewGuid().ToString("N"),
                AccessLevel.Player);

            try
            {
                string token = WebSessions.CsrfToken(first);

                Assert.False(string.IsNullOrEmpty(token));
                Assert.Equal(token, WebSessions.CsrfToken(first));
                Assert.NotEqual(token, WebSessions.CsrfToken(second));
                Assert.True(WebSessions.ValidateCsrf(first, token));
                Assert.False(WebSessions.ValidateCsrf(first, WebSessions.CsrfToken(second)));
                Assert.False(WebSessions.ValidateCsrf(first, null));
                Assert.False(WebSessions.ValidateCsrf(null, token));
            }
            finally
            {
                WebSessions.Remove(first);
                WebSessions.Remove(second);
            }
        }

        private static DefaultHttpContext RequestFrom(string origin, string referer)
        {
            var context = new DefaultHttpContext();

            context.Request.Host = new HostString("shard.example", 5001);

            if (origin != null)
            {
                context.Request.Headers["Origin"] = origin;
            }

            if (referer != null)
            {
                context.Request.Headers["Referer"] = referer;
            }

            return context;
        }

        [Fact]
        public void TrustedOriginMatchesTheRequestHost()
        {
            // No Origin and no Referer: not a browser form, so allowed.
            Assert.True(WebSessions.IsTrustedOrigin(RequestFrom(null, null)));

            // Same host and port, either scheme; Origin wins over Referer.
            Assert.True(WebSessions.IsTrustedOrigin(
                RequestFrom("https://shard.example:5001", null)));
            Assert.True(WebSessions.IsTrustedOrigin(
                RequestFrom("http://shard.example:5001", null)));
            Assert.True(WebSessions.IsTrustedOrigin(
                RequestFrom("https://shard.example:5001", "https://evil.example/x")));

            // Another host or port, a sandboxed frame's "null", and a bad URL
            // are refused.
            Assert.False(WebSessions.IsTrustedOrigin(
                RequestFrom("https://evil.example", null)));
            Assert.False(WebSessions.IsTrustedOrigin(
                RequestFrom("https://shard.example:5002", null)));
            Assert.False(WebSessions.IsTrustedOrigin(RequestFrom("null", null)));

            // Referer is the fallback when Origin is absent.
            Assert.True(WebSessions.IsTrustedOrigin(
                RequestFrom(null, "https://shard.example:5001/config")));
            Assert.False(WebSessions.IsTrustedOrigin(
                RequestFrom(null, "https://evil.example/page")));
            Assert.False(WebSessions.IsTrustedOrigin(RequestFrom(null, "not a url")));
        }

        [Fact]
        public void SessionFileKeepsAtMostTheCapAndDropsSoonestToExpire()
        {
            string folder = Path.Combine(
                Path.GetTempPath(),
                "nexusuo-session-cap-" + Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(folder);

                SessionStore.RootOverride = folder;

                DateTime now = DateTime.UtcNow;
                var sessions = new List<WebSession>();

                for (int i = 0; i < WebSessions.MaxStoredSessions + 20; i++)
                {
                    sessions.Add(new WebSession
                    {
                        Hash = "hash" + i.ToString("D4"),
                        Username = "user" + i,
                        CreatedUtc = now.AddMinutes(-i),
                        ExpiresUtc = now.AddHours(24 - i)
                    });
                }

                SessionStore.Write(sessions);

                List<StoredSession> rows = SessionStore.Read();

                Assert.Equal(WebSessions.MaxStoredSessions, rows.Count);
                Assert.Contains(rows, row => row.Hash == "hash0000");
                Assert.Contains(rows, row => row.Hash == "hash0127");
                Assert.DoesNotContain(rows, row => row.Hash == "hash0128");
                Assert.DoesNotContain(rows, row => row.Hash == "hash0147");
            }
            finally
            {
                SessionStore.RootOverride = null;

                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
        }

        [Fact]
        public void ScriptNonceIsAddedOnlyToScriptOpenTags()
        {
            string html =
                "<p>text</p>\n" +
                "<script>run();</script>\n" +
                "<script src=\"/a.js\"></script>\n" +
                "<p>&lt;script&gt;</p>";

            string result = KestrelHost.AddScriptNonce(html, "nonce123");

            Assert.Contains("<script nonce=\"nonce123\">run();</script>", result);
            Assert.Contains("<script nonce=\"nonce123\" src=\"/a.js\"></script>", result);
            Assert.Contains("&lt;script&gt;", result);
            Assert.DoesNotContain("&lt;script nonce", result);
        }

        [Fact]
        public void SecureFlagFollowsTheScheme()
        {
            string overTls = IssueCookie("https", null);

            Assert.Contains(WebSessions.CookieName, overTls);
            Assert.True(IsSecure(overTls), overTls);

            string overPlainHttp = IssueCookie("http", null);

            Assert.Contains(WebSessions.CookieName, overPlainHttp);
            Assert.False(IsSecure(overPlainHttp), overPlainHttp);

            // The proxy header is ignored while Kestrel.TrustForwardedProto is
            // off: a client must not be able to claim its link was encrypted.
            string spoofed = IssueCookie("http", "https");

            Assert.False(IsSecure(spoofed), spoofed);
        }
    }
}
