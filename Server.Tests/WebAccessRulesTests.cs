using System.Reflection;

using Server.Crucible.Frameworks.Kestrel;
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
        [Fact]
        public void SeerOutranksPlayer()
        {
            Assert.True(AccessLevel.Player < AccessLevel.Seer);
        }
    }
}
