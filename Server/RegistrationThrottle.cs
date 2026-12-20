// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server
{
    //
    // Counts web account registration attempts per address and refuses
    // further tries for a while. It is separate from LoginThrottle: a
    // successful registration still counts, because the limit protects the
    // registration path from a script creating accounts back to back, not
    // only from a script guessing passwords.
    //
    // Three attempts and a one hour cooldown are the defaults in
    // Config/Accounts.cfg.
    //
    public static class RegistrationThrottle
    {
        private static readonly int MaxAttempts =
            Config.Get("Accounts.RegistrationLimit", 3);

        private static readonly TimeSpan Cooldown = Config.Get(
            "Accounts.RegistrationCooldown",
            TimeSpan.FromHours(1.0));

        private static readonly object Sync = new object();

        private static readonly Dictionary<string, Entry> Attempts =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public static bool Enabled => MaxAttempts > 0 && Cooldown > TimeSpan.Zero;

        //
        // True while this address is refused, with the time it has left.
        //
        public static bool IsLocked(string address, out TimeSpan remaining)
        {
            remaining = TimeSpan.Zero;

            if (!Enabled || String.IsNullOrEmpty(address))
            {
                return false;
            }

            lock (Sync)
            {
                if (!Attempts.TryGetValue(address, out Entry entry))
                {
                    return false;
                }

                DateTime now = DateTime.UtcNow;

                if (entry.LockedUntilUtc > now)
                {
                    remaining = entry.LockedUntilUtc - now;

                    return true;
                }

                bool expired = entry.LockedUntilUtc != default(DateTime)
                    ? true
                    : now - entry.FirstUtc > Cooldown;

                if (expired)
                {
                    Attempts.Remove(address);
                }

                return false;
            }
        }

        //
        // Counts one attempt. A try while the address is already locked does
        // not extend the lock.
        //
        public static void RecordAttempt(string address)
        {
            if (!Enabled || String.IsNullOrEmpty(address))
            {
                return;
            }

            lock (Sync)
            {
                DateTime now = DateTime.UtcNow;

                if (Attempts.TryGetValue(address, out Entry entry) &&
                    entry.LockedUntilUtc > now)
                {
                    return;
                }

                if (entry == null ||
                    (entry.LockedUntilUtc != default(DateTime) && entry.LockedUntilUtc <= now) ||
                    now - entry.FirstUtc > Cooldown)
                {
                    entry = new Entry { FirstUtc = now };
                    Attempts[address] = entry;
                }

                entry.Count++;

                if (entry.Count >= MaxAttempts)
                {
                    entry.LockedUntilUtc = now + Cooldown;
                    entry.Count = 0;
                    entry.FirstUtc = now;
                }

                Prune(now);
            }
        }

        private static void Prune(DateTime now)
        {
            if (Attempts.Count < 64)
            {
                return;
            }

            List<string> stale = null;

            foreach (KeyValuePair<string, Entry> pair in Attempts)
            {
                if (pair.Value.LockedUntilUtc <= now &&
                    now - pair.Value.FirstUtc > Cooldown)
                {
                    (stale ?? (stale = new List<string>())).Add(pair.Key);
                }
            }

            if (stale == null)
            {
                return;
            }

            for (int index = 0; index < stale.Count; index++)
            {
                Attempts.Remove(stale[index]);
            }
        }

        private sealed class Entry
        {
            public int Count { get; set; }

            public DateTime FirstUtc { get; set; }

            public DateTime LockedUntilUtc { get; set; }
        }
    }
}
