// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server.Crucible.Frameworks.Discord;

using Xunit;

namespace Server.Tests
{
    //
    // The endpoint is public, so the token check is the only thing between a
    // stranger and a shard status. These tests cover every way it can say no,
    // and the shape of the body a bot reads.
    //
    public class DiscordStatusTests
    {
        [Fact]
        public void DisabledFeatureAnswersNothing()
        {
            Assert.False(DiscordStatus.Allows(false, "secret", "secret"));
        }

        [Fact]
        public void EnabledWithoutTokenAnswersNothing()
        {
            Assert.False(DiscordStatus.Allows(true, string.Empty, string.Empty));
            Assert.False(DiscordStatus.Allows(true, "   ", "   "));
            Assert.False(DiscordStatus.Allows(true, null, "secret"));
        }

        [Fact]
        public void WrongTokenAnswersNothing()
        {
            Assert.False(DiscordStatus.Allows(true, "secret", "Secret"));
            Assert.False(DiscordStatus.Allows(true, "secret", "secre"));
            Assert.False(DiscordStatus.Allows(true, "secret", "secrets"));
            Assert.False(DiscordStatus.Allows(true, "secret", null));
        }

        [Fact]
        public void RightTokenAnswers()
        {
            Assert.True(DiscordStatus.Allows(true, "secret", "secret"));

            // A token with symbols and spaces is compared as it is written.
            Assert.True(DiscordStatus.Allows(true, "a b:c|d", "a b:c|d"));
        }

        [Fact]
        public void BodyReportsTheShard()
        {
            DateTime start = new DateTime(2026, 12, 9, 5, 0, 0, DateTimeKind.Utc);
            DateTime now = start.Add(new TimeSpan(1, 2, 3, 4));

            DiscordStatusView view =
                DiscordStatus.Build("NexusUO Dev", 7, start, now);

            Assert.True(view.Ok);
            Assert.True(view.Up);
            Assert.Equal("NexusUO Dev", view.Shard);
            Assert.Equal(7, view.PlayersOnline);
            Assert.Equal("01.02:03:04", view.Uptime);
            Assert.Equal("2026-12-09T05:00:00Z", view.Started);
            Assert.Equal("2026-12-10T07:03:04Z", view.Checked);
        }

        [Fact]
        public void BodyNeverGoesBackwards()
        {
            DateTime start = new DateTime(2026, 12, 9, 5, 0, 0, DateTimeKind.Utc);

            DiscordStatusView view =
                DiscordStatus.Build(string.Empty, -3, start, start.AddMinutes(-5));

            Assert.Equal("NexusUO", view.Shard);
            Assert.Equal(0, view.PlayersOnline);
            Assert.Equal("00.00:00:00", view.Uptime);
        }

        [Fact]
        public void BodyReportsTheBuildVersionWhenGiven()
        {
            DateTime start = new DateTime(2026, 12, 9, 5, 0, 0, DateTimeKind.Utc);

            DiscordStatusView plain =
                DiscordStatus.Build("NexusUO Dev", 0, start, start);
            DiscordStatusView versioned =
                DiscordStatus.Build("NexusUO Dev", 0, start, start, "0.5.0.0");

            Assert.Equal(string.Empty, plain.Version);
            Assert.Equal("0.5.0.0", versioned.Version);
        }
    }
}
