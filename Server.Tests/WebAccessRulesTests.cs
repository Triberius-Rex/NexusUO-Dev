// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Frameworks.Kestrel;
using Server.Crucible.Frameworks.Kestrel.Auth;
using Server.Crucible.Kestrel;

using Xunit;

namespace Server.Tests
{
    //
    // RequiredAccess is what both the session check and the sidebar filter
    // read, so one test covers two promises: a rank below the level gets no
    // menu entry, and typing the address gets the refusal page instead.
    //
    // The method is private on purpose. The rule is not meant to be called
    // from anywhere else, and a copy of it here would be a second source of
    // truth, so the test reads the real one.
    //
    public class WebAccessRulesTests
    {
        private static AccessLevel RequiredFor(string path)
        {
            MethodInfo method = typeof(KestrelHost).GetMethod(
                "RequiredAccess",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.NotNull(method);

            return (AccessLevel)method.Invoke(null, new object[] { path });
        }

        //
        // The command reference and the in-browser guides name staff tools and
        // the ranks that may run them. A player sees neither entry in the
        // sidebar, and neither address is served. The gate is the first staff
        // rank, so nothing above it loses a page.
        //
        [Theory]
        [InlineData("/commands")]
        [InlineData("/documentation")]
        [InlineData("/documentation/prototyping-lab")]
        [InlineData("/documentation/spawn-manager")]
        [InlineData("/documentation/quest-engine")]
        [InlineData("/documentation/event-engine")]
        [InlineData("/documentation/tribe-tools")]
        public void StaffGuidesStartAtTheFirstStaffRank(string path)
        {
            Assert.Equal(WebSessions.MinimumAccess, RequiredFor(path));
            Assert.True(RequiredFor(path) > AccessLevel.Player);
        }

        [Theory]
        [InlineData("/")]
        [InlineData("/status")]
        [InlineData("/my-characters")]
        [InlineData("/account")]
        [InlineData("/not-a-page")]
        public void PlayerPagesStayAtPlayer(string path)
        {
            Assert.Equal(AccessLevel.Player, RequiredFor(path));
        }

        [Fact]
        public void StaffToolsKeepTheirRank()
        {
            Assert.Equal(AccessLevel.GameMaster, RequiredFor("/console"));
            Assert.Equal(AccessLevel.GameMaster, RequiredFor("/journal"));
            Assert.Equal(AccessLevel.GameMaster, RequiredFor("/feed"));
            Assert.Equal(AccessLevel.Seer, RequiredFor("/quest-engine"));
        }

        //
        // The config page writes files the shard reads at start up, so it
        // sits above every other page: Owner, not the first staff rank.
        //
        [Fact]
        public void ConfigPageIsOwnerOnly()
        {
            Assert.Equal(WebSessions.OwnerMinimumAccess, RequiredFor("/config"));
            Assert.Equal(WebSessions.OwnerMinimumAccess, RequiredFor("/api/config/files"));
            Assert.Equal(WebSessions.OwnerMinimumAccess, RequiredFor("/api/config/save"));
            Assert.Equal(AccessLevel.Owner, RequiredFor("/config"));
        }

        //
        // The filter compares the session level with the required one, so this
        // ordering is the whole rule.
        //
        private static async Task<DefaultHttpContext> CallSignOutAllAsync(
            WebSession caller,
            string username)
        {
            var context = new DefaultHttpContext();

            context.Request.Method = "POST";
            context.Request.Headers["Cookie"] =
                WebSessions.CookieName + "=" + caller.Token;
            context.Request.Body = new MemoryStream(
                Encoding.UTF8.GetBytes("{\"username\":\"" + username + "\"}"));
            context.Response.Body = new MemoryStream();

            MethodInfo method = typeof(WebAuthApi).GetMethod(
                "HandleSignOutAllAsync",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.NotNull(method);

            await (Task)method.Invoke(null, new object[] { context });

            return context;
        }

        [Fact]
        public async Task OwnerCanSignOutEveryWebSessionForOneAccount()
        {
            string target = "target-" + Guid.NewGuid().ToString("N");

            WebSession owner = WebSessions.Create(
                "owner-" + Guid.NewGuid().ToString("N"),
                AccessLevel.Owner);
            WebSession first = WebSessions.Create(target, AccessLevel.Player);
            WebSession second = WebSessions.Create(target, AccessLevel.Player);

            try
            {
                DefaultHttpContext context = await CallSignOutAllAsync(owner, target);

                Assert.Equal(200, context.Response.StatusCode);
                Assert.Null(WebSessions.Find(first.Token));
                Assert.Null(WebSessions.Find(second.Token));
                Assert.NotNull(WebSessions.Find(owner.Token));

                context.Response.Body.Position = 0;

                string body = new StreamReader(context.Response.Body).ReadToEnd();

                Assert.Contains("\"removed\":2", body);
            }
            finally
            {
                WebSessions.Remove(owner);
                WebSessions.RemoveAllForUser(target);
            }
        }

        [Fact]
        public async Task NonOwnerCannotSignOutAnotherAccountsWebSessions()
        {
            string target = "target-" + Guid.NewGuid().ToString("N");

            WebSession caller = WebSessions.Create(
                "staff-" + Guid.NewGuid().ToString("N"),
                AccessLevel.Seer);
            WebSession victim = WebSessions.Create(target, AccessLevel.Player);

            try
            {
                DefaultHttpContext context = await CallSignOutAllAsync(caller, target);

                Assert.Equal(403, context.Response.StatusCode);
                Assert.NotNull(WebSessions.Find(victim.Token));
            }
            finally
            {
                WebSessions.Remove(caller);
                WebSessions.RemoveAllForUser(target);
            }
        }

        [Fact]
        public async Task CrossSiteSignInIsRefusedBeforeTheBodyIsUsed()
        {
            var context = new DefaultHttpContext();

            context.Request.Method = "POST";
            context.Request.Host = new HostString("shard.example", 5001);
            context.Request.Headers["Origin"] = "https://evil.example";
            context.Request.Body = new MemoryStream(
                Encoding.UTF8.GetBytes("{\"username\":\"x\",\"password\":\"y\"}"));
            context.Response.Body = new MemoryStream();

            MethodInfo method = typeof(WebAuthApi).GetMethod(
                "HandleLoginAsync",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.NotNull(method);

            await (Task)method.Invoke(null, new object[] { context });

            Assert.Equal(403, context.Response.StatusCode);

            context.Response.Body.Position = 0;

            string body = new StreamReader(context.Response.Body).ReadToEnd();

            Assert.Contains("Cross-site", body);
        }

        [Fact]
        public void AccountsPageIsOwnerOnly()
        {
            Assert.Equal(WebSessions.OwnerMinimumAccess, RequiredFor("/accounts"));
            Assert.Equal(WebSessions.OwnerMinimumAccess, RequiredFor("/api/auth/accounts"));
        }

        private static async Task<DefaultHttpContext> CallAccountListAsync(WebSession caller)
        {
            var context = new DefaultHttpContext();

            context.Request.Method = "GET";
            context.Request.Headers["Cookie"] =
                WebSessions.CookieName + "=" + caller.Token;
            context.Response.Body = new MemoryStream();

            MethodInfo method = typeof(WebAuthApi).GetMethod(
                "HandleAccountsAsync",
                BindingFlags.NonPublic | BindingFlags.Static);

            Assert.NotNull(method);

            await (Task)method.Invoke(null, new object[] { context });

            return context;
        }

        [Fact]
        public async Task AccountListIsForOwnersOnly()
        {
            WebSession owner = WebSessions.Create(
                "owner-" + Guid.NewGuid().ToString("N"),
                AccessLevel.Owner);
            WebSession player = WebSessions.Create(
                "player-" + Guid.NewGuid().ToString("N"),
                AccessLevel.Player);

            try
            {
                DefaultHttpContext ownerContext = await CallAccountListAsync(owner);

                Assert.Equal(200, ownerContext.Response.StatusCode);

                ownerContext.Response.Body.Position = 0;

                string body = new StreamReader(ownerContext.Response.Body).ReadToEnd();

                Assert.Contains("\"accounts\":[", body);

                DefaultHttpContext playerContext = await CallAccountListAsync(player);

                Assert.Equal(403, playerContext.Response.StatusCode);
            }
            finally
            {
                WebSessions.Remove(owner);
                WebSessions.Remove(player);
            }
        }

        [Fact]
        public void WebNewPasswordMustDifferFromTheAccountName()
        {
            Assert.False(WebAuthApi.IsAcceptableNewPassword("buffyaccount", "buffyaccount", out string message));
            Assert.Contains("account name", message);

            Assert.False(WebAuthApi.IsAcceptableNewPassword("Buffy", "short", out message));
            Assert.False(WebAuthApi.IsAcceptableNewPassword("Buffy", "bad\u0001password", out message));

            Assert.True(WebAuthApi.IsAcceptableNewPassword("Buffy", "longenough", out message));
            Assert.Null(message);
        }

        [Fact]
        public void SeerOutranksPlayer()
        {
            Assert.True(AccessLevel.Player < AccessLevel.Seer);
        }
    }
}
