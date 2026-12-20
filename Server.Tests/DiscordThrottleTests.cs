// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server.Crucible.Frameworks.Discord;

using Xunit;

namespace Server.Tests
{
    //
    // The wrong-token counter behind the Discord status endpoint: after ten
    // failures in a minute one address is refused until the window passes, and
    // another address is unaffected.
    //
    public class DiscordThrottleTests
    {
        [Fact]
        public void TenFailuresBlockOnlyThatCallerForOneMinute()
        {
            var throttle = new DiscordThrottle();
            DateTime start = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

            for (int attempt = 0; attempt < 10; attempt++)
            {
                Assert.False(throttle.IsBlocked("10.0.0.1", start));

                throttle.RecordFailure("10.0.0.1", start);
            }

            Assert.True(throttle.IsBlocked("10.0.0.1", start));
            Assert.False(throttle.IsBlocked("10.0.0.2", start));

            Assert.True(throttle.IsBlocked("10.0.0.1", start.AddSeconds(59)));
            Assert.False(
                throttle.IsBlocked("10.0.0.1", start.AddSeconds(61)));
        }

        [Fact]
        public void AGoodTokenClearsTheCount()
        {
            var throttle = new DiscordThrottle();
            DateTime now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

            for (int attempt = 0; attempt < 5; attempt++)
            {
                throttle.RecordFailure("10.0.0.1", now);
            }

            throttle.Reset("10.0.0.1");

            for (int attempt = 0; attempt < 5; attempt++)
            {
                throttle.RecordFailure("10.0.0.1", now);
            }

            Assert.False(throttle.IsBlocked("10.0.0.1", now));
        }
    }
}
