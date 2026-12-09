using System;
using System.Collections.Generic;

namespace Server
{
    //
    // Counts failed sign-ins per address and refuses further tries for a
    // while. The game login and the web login share it, so a script cannot
    // move from one to the other to double its tries.
    //
    // The passwords are salted and stretched now: one guess costs about 70 ms
    // of shard CPU. Without a limit, a single script could keep that cost on
    // the game thread all afternoon. Five failures and a ten minute cooldown
    // is the default in Config/Accounts.cfg.
    //
    // The count is per address, not per account, so a list of names from one
    // address is slowed the same way as one name with many passwords.
    //
    public static class LoginThrottle
    {
        private static readonly int MaxFailures =
            Config.Get("Accounts.LoginFailureLimit", 5);

        private static readonly TimeSpan Cooldown = Config.Get(
            "Accounts.LoginFailureCooldown",
            TimeSpan.FromMinutes(10.0));

        private static readonly object Sync = new object();

        private static readonly Dictionary<string, Entry> Failures =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public static bool Enabled => MaxFailures > 0 && Cooldown > TimeSpan.Zero;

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
                if (!Failures.TryGetValue(address, out Entry entry))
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

                //
                // A live count stays, or this call would wipe the failures
                // that the next password is supposed to add to. Only a lock
                // that has run out, or a window older than the cooldown, is
                // cleared here.
                //
                if (expired)
                {
                    Failures.Remove(address);
                }

                return false;
            }
        }

        public static void RecordFailure(string address)
        {
            if (!Enabled || String.IsNullOrEmpty(address))
            {
                return;
            }

            lock (Sync)
            {
                DateTime now = DateTime.UtcNow;

                if (!Failures.TryGetValue(address, out Entry entry) ||
                    now - entry.FirstUtc > Cooldown)
                {
                    entry = new Entry { FirstUtc = now };
                    Failures[address] = entry;
                }

                entry.Count++;

                if (entry.Count >= MaxFailures)
                {
                    entry.LockedUntilUtc = now + Cooldown;
                    entry.Count = 0;
                    entry.FirstUtc = now;
                }

                Prune(now);
            }
        }

        //
        // A good password clears the count, so a player who mistyped twice
        // starts from zero again.
        //
        public static void RecordSuccess(string address)
        {
            if (String.IsNullOrEmpty(address))
            {
                return;
            }

            lock (Sync)
            {
                Failures.Remove(address);
            }
        }

        private static void Prune(DateTime now)
        {
            if (Failures.Count < 64)
            {
                return;
            }

            List<string> stale = null;

            foreach (KeyValuePair<string, Entry> pair in Failures)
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
                Failures.Remove(stale[index]);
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
