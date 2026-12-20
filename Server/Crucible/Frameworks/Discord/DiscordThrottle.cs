// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible.Frameworks.Discord
{
    //
    // Counts wrong tokens per caller and closes the endpoint to one address for
    // a minute after too many failures, so a weak token cannot be guessed at
    // whatever rate the caller likes. The caller's address is the key, so one
    // noisy address does not lock out a bot polling from another.
    //
    public sealed class DiscordThrottle
    {
        public const int MaxFailures = 10;

        public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        private const int MaxKeys = 1024;

        private readonly object _sync = new object();

        private readonly Dictionary<string, Queue<DateTime>> _failures =
            new Dictionary<string, Queue<DateTime>>(StringComparer.Ordinal);

        public bool IsBlocked(string key, DateTime nowUtc)
        {
            key = key ?? "unknown";

            lock (_sync)
            {
                Queue<DateTime> hits;

                if (!_failures.TryGetValue(key, out hits))
                {
                    return false;
                }

                Prune(hits, nowUtc);

                if (hits.Count == 0)
                {
                    _failures.Remove(key);

                    return false;
                }

                return hits.Count >= MaxFailures;
            }
        }

        public void RecordFailure(string key, DateTime nowUtc)
        {
            key = key ?? "unknown";

            lock (_sync)
            {
                Queue<DateTime> hits;

                if (!_failures.TryGetValue(key, out hits))
                {
                    if (_failures.Count >= MaxKeys)
                    {
                        PruneAll(nowUtc);
                    }

                    if (_failures.Count >= MaxKeys)
                    {
                        _failures.Clear();
                    }

                    hits = new Queue<DateTime>();
                    _failures[key] = hits;
                }

                Prune(hits, nowUtc);
                hits.Enqueue(nowUtc);
            }
        }

        public void Reset(string key)
        {
            key = key ?? "unknown";

            lock (_sync)
            {
                _failures.Remove(key);
            }
        }

        private static void Prune(Queue<DateTime> hits, DateTime nowUtc)
        {
            DateTime cutoff = nowUtc - Window;

            while (hits.Count > 0 && hits.Peek() <= cutoff)
            {
                hits.Dequeue();
            }
        }

        private void PruneAll(DateTime nowUtc)
        {
            var empty = new List<string>();

            foreach (KeyValuePair<string, Queue<DateTime>> pair in _failures)
            {
                Prune(pair.Value, nowUtc);

                if (pair.Value.Count == 0)
                {
                    empty.Add(pair.Key);
                }
            }

            foreach (string key in empty)
            {
                _failures.Remove(key);
            }
        }
    }
}
