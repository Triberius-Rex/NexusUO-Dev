using System;
using System.Linq;

using Microsoft.AspNetCore.Http;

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
