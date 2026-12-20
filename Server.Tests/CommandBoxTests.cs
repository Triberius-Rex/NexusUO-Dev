// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server.Crucible.Frameworks.Agent;

using Xunit;

namespace Server.Tests
{
    //
    // The command box shared logic: which rows need a confirmation, how the
    // confirm flag is read out of a body, and the rate limit both doors use.
    //
    public class CommandBoxTests
    {
        [Fact]
        public void WorldChangingRowsNeedConfirmation()
        {
            Assert.True(AgentCommands.RequiresConfirmation("Events start top-prize-test"));
            Assert.True(AgentCommands.RequiresConfirmation("[Events start top-prize-test force"));
            Assert.True(AgentCommands.RequiresConfirmation("Events stop top-prize-test"));
        }

        [Fact]
        public void ReadRowsAndUnknownWordsDoNotNeedConfirmation()
        {
            Assert.False(AgentCommands.RequiresConfirmation("Events list"));
            Assert.False(AgentCommands.RequiresConfirmation("Events status id"));
            Assert.False(AgentCommands.RequiresConfirmation("Quests validate"));
            Assert.False(AgentCommands.RequiresConfirmation("Events"));
            Assert.False(AgentCommands.RequiresConfirmation("shutdown nosave"));
            Assert.False(AgentCommands.RequiresConfirmation(string.Empty));
        }

        [Fact]
        public void ConfirmFlagIsReadOnlyFromTrueJson()
        {
            Assert.True(AgentCommands.ReadConfirm("{\"line\":\"Events start id\",\"confirm\":true}"));
            Assert.False(AgentCommands.ReadConfirm("{\"line\":\"Events start id\",\"confirm\":false}"));
            Assert.False(AgentCommands.ReadConfirm("{\"line\":\"Events start id\"}"));
            Assert.False(AgentCommands.ReadConfirm("Events start id"));
            Assert.False(AgentCommands.ReadConfirm(null));
        }

        [Fact]
        public void RateLimitAllowsTheLimitThenRefusesWithinTheWindow()
        {
            var limit = new AgentRateLimit(3, TimeSpan.FromSeconds(10));
            DateTime start = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

            Assert.True(limit.TryAcquire("tester", start));
            Assert.True(limit.TryAcquire("tester", start.AddSeconds(1)));
            Assert.True(limit.TryAcquire("tester", start.AddSeconds(2)));
            Assert.False(limit.TryAcquire("tester", start.AddSeconds(3)));

            // Another caller has its own window.
            Assert.True(limit.TryAcquire("other", start.AddSeconds(3)));

            // After the window, the first caller is allowed again.
            Assert.True(limit.TryAcquire("tester", start.AddSeconds(13)));
        }

        [Fact]
        public void RateLimitResetClearsAllCallers()
        {
            var limit = new AgentRateLimit(1, TimeSpan.FromSeconds(10));
            DateTime start = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

            Assert.True(limit.TryAcquire("tester", start));
            Assert.False(limit.TryAcquire("tester", start));

            limit.Reset();

            Assert.True(limit.TryAcquire("tester", start));
        }
    }
}
