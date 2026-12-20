// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Threading;

using Server.Crucible.Frameworks.Kestrel.Modules.Status;

namespace Server.Crucible.Frameworks.Kestrel
{
    //
    // The values every page carries, published by the game thread.
    //
    // A page load used to queue for these, because OnlinePlayers reads
    // NetState.Instances and StartTime reads Core.StartTime - both belong to
    // the world thread. They are read-only and one second of lag changes
    // nothing on screen, so the game thread keeps a snapshot here and a
    // request reads it without a crossing.
    //
    public static class GlobalTokens
    {
        private const int RefreshMilliseconds = 1000;

        private static Dictionary<string, string> _snapshot;
        private static long _refreshedAt;
        private static bool _hooked;

        //
        // Publishes the first snapshot on the game thread, before the Kestrel
        // host starts at 2000, then refreshes it once a second from the game
        // loop.
        //
        [CallPriority(1990)]
        public static void Initialize()
        {
            Publish();

            if (_hooked)
            {
                return;
            }

            Core.Slice += Refresh;
            _hooked = true;
        }

        //
        // Read by a request thread: no queue, no hand-off. The null path is
        // for a request that somehow arrives before the first publish; the
        // host cannot listen that early, so it is a safety net only.
        //
        public static Dictionary<string, string> Get()
        {
            return Volatile.Read(ref _snapshot) ?? Build();
        }

        private static void Refresh()
        {
            long now = Environment.TickCount64;

            if (now - _refreshedAt < RefreshMilliseconds)
            {
                return;
            }

            Publish();
        }

        private static void Publish()
        {
            _refreshedAt = Environment.TickCount64;

            Volatile.Write(ref _snapshot, Build());
        }

        private static Dictionary<string, string> Build()
        {
            var status =
                StatusPageDataSource.Build();

            return new Dictionary<string, string>
            {
                ["ShardName"] =
                    status.ShardName,

                ["OnlinePlayers"] =
                    status.OnlinePlayers.ToString(),

                ["StartTime"] =
                    status.StartTime,

                ["Uptime"] =
                    status.Uptime,

                ["Version"] =
                    status.Version,

                ["CurrentYear"] =
                    DateTime.UtcNow.Year.ToString()
            };
        }
    }
}
