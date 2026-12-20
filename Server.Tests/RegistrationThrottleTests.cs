// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Xunit;

namespace Server.Tests
{
    //
    // RegistrationThrottle keeps process wide state, so every test uses its
    // own address. Config/Accounts.cfg is not present beside the test
    // binaries, so the defaults apply: three attempts, one hour cooldown.
    //
    public class RegistrationThrottleTests
    {
        private static string NewAddress() =>
            "198.51.100." + Guid.NewGuid().ToString("N");

        [Fact]
        public void ThreeAttemptsLockTheAddress()
        {
            Assert.True(RegistrationThrottle.Enabled, "the throttle must be enabled");

            string address = NewAddress();

            RegistrationThrottle.RecordAttempt(address);
            Assert.False(RegistrationThrottle.IsLocked(address, out _));

            RegistrationThrottle.RecordAttempt(address);
            Assert.False(RegistrationThrottle.IsLocked(address, out _));

            RegistrationThrottle.RecordAttempt(address);

            Assert.True(RegistrationThrottle.IsLocked(address, out TimeSpan remaining));
            Assert.True(remaining > TimeSpan.FromMinutes(59), "remaining: " + remaining);
            Assert.True(remaining <= TimeSpan.FromHours(1));

            // Another address is unaffected.
            Assert.False(RegistrationThrottle.IsLocked(NewAddress(), out _));

            // A try while locked does not extend the lock.
            TimeSpan before = remaining;
            RegistrationThrottle.RecordAttempt(address);
            Assert.True(RegistrationThrottle.IsLocked(address, out TimeSpan after));
            Assert.True(after <= before);
        }

        [Fact]
        public void EmptyAddressIsIgnored()
        {
            RegistrationThrottle.RecordAttempt(null);
            RegistrationThrottle.RecordAttempt(string.Empty);

            Assert.False(RegistrationThrottle.IsLocked(null, out _));
            Assert.False(RegistrationThrottle.IsLocked(string.Empty, out _));
        }
    }
}
