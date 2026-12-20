// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Xunit;

namespace Server.Tests
{
    public class CoreArgumentsTests
    {
        [Fact]
        public void ArgumentListJoinsToTheSameArgumentsString()
        {
            Assert.Equal(string.Join(" ", Core.ArgumentList), Core.Arguments);

            foreach (string argument in Core.ArgumentList)
            {
                Assert.False(
                    argument.Contains(' '),
                    "a flag with a space would have been split by the old join: " + argument);
            }
        }
    }
}
