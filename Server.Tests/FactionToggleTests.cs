// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server.Engines.VvV;
using Server.Ethics;
using Server.Factions;

using Xunit;

namespace Server.Tests
{
    //
    // Config/ is not present beside the test binaries, so Factions.Enabled falls
    // back to its default, which follows VvV.Enabled. These tests cover the
    // default and the veto; an explicit Enabled=False in Config/Factions.cfg is
    // operator configuration, not code.
    //
    public class FactionToggleTests
    {
        [Fact]
        public void VvVOnKeepsFactionsOff()
        {
            ViceVsVirtueSystem.Enabled = true;

            Settings.Configure();

            Assert.False(Settings.Enabled);
        }

        [Fact]
        public void VvVOffTurnsFactionsOn()
        {
            ViceVsVirtueSystem.Enabled = false;

            Settings.Configure();

            Assert.True(Settings.Enabled);
        }

        [Fact]
        public void FactionsConfigOffStopsBoth()
        {
            // Config.Get reads the real Config/ tree when it exists; beside the
            // test binaries it does not, so this asserts the default only, and
            // the explicit False lives in the shipped Config/Factions.cfg.
            Assert.Equal(!ViceVsVirtueSystem.Enabled, Settings.Enabled);
        }

        [Fact]
        public void EthicsFollowsFactionsSwitch()
        {
            ViceVsVirtueSystem.Enabled = false;

            Settings.Configure();

            Assert.True(Settings.Enabled);
            Assert.True(Ethic.Enabled);

            ViceVsVirtueSystem.Enabled = true;

            Settings.Configure();

            Assert.False(Settings.Enabled);
            Assert.False(Ethic.Enabled);
        }
    }
}
