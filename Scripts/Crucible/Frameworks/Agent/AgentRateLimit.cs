// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Crucible.Frameworks.Agent
{
    //
    // A small fixed-window rate limit keyed by caller. One instance guards the
    // command box runs, another the agent bridge reads, so a loop on the same
    // machine or the same staff account cannot call as fast as it likes.
    //
    // Kept in the Agent folder because both doors use it, and the keys are the
    // signed-in account name (console) or the caller's address (bridge).
    //
    public sealed class AgentRateLimit
    {
        private const int MaxKeys = 1024;

        private readonly object _sync = new object();

        private readonly Dictionary<string, Queue<DateTime>> _hits =
            new Dictionary<string, Queue<DateTime>>(StringComparer.Ordinal);

        private readonly int _limit;

        private readonly TimeSpan _window;

        public AgentRateLimit(int limit, TimeSpan window)
        {
            _limit = limit < 1 ? 1 : limit;
            _window = window < TimeSpan.Zero ? TimeSpan.Zero : window;
        }

        public int Limit => _limit;

        public bool TryAcquire(string key, DateTime nowUtc)
        {
            key = key ?? "unknown";

            lock (_sync)
            {
                Queue<DateTime> hits;

                if (!_hits.TryGetValue(key, out hits))
                {
                    if (_hits.Count >= MaxKeys)
                    {
                        PruneAll(nowUtc);
                    }

                    if (_hits.Count >= MaxKeys)
                    {
                        _hits.Clear();
                    }

                    hits = new Queue<DateTime>();
                    _hits[key] = hits;
                }

                DateTime cutoff = nowUtc - _window;

                while (hits.Count > 0 && hits.Peek() <= cutoff)
                {
                    hits.Dequeue();
                }

                if (hits.Count >= _limit)
                {
                    return false;
                }

                hits.Enqueue(nowUtc);

                return true;
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                _hits.Clear();
            }
        }

        private void PruneAll(DateTime nowUtc)
        {
            DateTime cutoff = nowUtc - _window;
            var empty = new List<string>();

            foreach (KeyValuePair<string, Queue<DateTime>> pair in _hits)
            {
                while (pair.Value.Count > 0 && pair.Value.Peek() <= cutoff)
                {
                    pair.Value.Dequeue();
                }

                if (pair.Value.Count == 0)
                {
                    empty.Add(pair.Key);
                }
            }

            foreach (string key in empty)
            {
                _hits.Remove(key);
            }
        }
    }
}
