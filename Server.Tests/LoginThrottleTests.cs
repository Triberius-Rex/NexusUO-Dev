// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Xunit;

namespace Server.Tests
{
    //
    // The throttle keeps process wide state, so every test uses its own
    // address. Config/Accounts.cfg is not present beside the test binaries,
    // so the defaults apply: five failures, ten minute cooldown.
    //
    public class LoginThrottleTests
    {
        private static string NewAddress() =>
            "192.0.2." + Guid.NewGuid().ToString("N");

        [Fact]
        public void FiveFailuresLockTheAddress()
        {
            Assert.True(LoginThrottle.Enabled, "the throttle must be enabled");

            string address = NewAddress();

            for (int index = 0; index < 4; index++)
            {
                LoginThrottle.RecordFailure(address);
            }

            Assert.False(LoginThrottle.IsLocked(address, out _));

            LoginThrottle.RecordFailure(address);

            Assert.True(LoginThrottle.IsLocked(address, out TimeSpan remaining));
            Assert.True(remaining > TimeSpan.FromMinutes(9), "remaining: " + remaining);
            Assert.True(remaining <= TimeSpan.FromMinutes(10));

            // More tries while locked do not unlock it.
            LoginThrottle.RecordFailure(address);

            Assert.True(LoginThrottle.IsLocked(address, out _));

            // Not one address for every other: a second address is unaffected.
            Assert.False(LoginThrottle.IsLocked(NewAddress(), out _));

            LoginThrottle.RecordSuccess(address);

            Assert.False(LoginThrottle.IsLocked(address, out _));
        }

        [Fact]
        public void GoodPasswordClearsPartialCount()
        {
            string address = NewAddress();

            for (int index = 0; index < 4; index++)
            {
                LoginThrottle.RecordFailure(address);
            }

            // Four failures, then a good password: the count starts from zero,
            // so four more failures still do not lock it.
            LoginThrottle.RecordSuccess(address);

            for (int index = 0; index < 4; index++)
            {
                LoginThrottle.RecordFailure(address);
            }

            Assert.False(LoginThrottle.IsLocked(address, out _));

            // Without the clear it would have locked on this fifth failure.
            LoginThrottle.RecordFailure(address);

            Assert.True(LoginThrottle.IsLocked(address, out _));

            LoginThrottle.RecordSuccess(address);
        }

        [Fact]
        public void EmptyAddressIsIgnored()
        {
            LoginThrottle.RecordFailure(null);
            LoginThrottle.RecordFailure(string.Empty);
            LoginThrottle.RecordSuccess(null);

            Assert.False(LoginThrottle.IsLocked(null, out _));
            Assert.False(LoginThrottle.IsLocked(string.Empty, out _));
        }
    }
}
