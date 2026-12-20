// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

using NexusUO.Headless.Protocol;
using NexusUO.Headless.World;

namespace NexusUO.Headless.Tools
{
    /// <summary>
    ///     Logs in and does nothing else, so a real person can act on the character
    ///     from another client, or a later run can take over. The shard drops a
    ///     connection that sends it nothing for 90 seconds (NetState.CheckAlive), so
    ///     this sends a 0x73 ping every 20 seconds, which is what a client does.
    /// </summary>
    public static class Stand
    {
        public static int Run(SessionOptions options, int seconds, TextWriter output)
        {
            using var session = new Session(options);

            session.Connect();
            session.Enter();

            WorldState world = session.World;
            string name = string.IsNullOrEmpty(world.PlayerName) ? options.Account : world.PlayerName;

            output.WriteLine($"standing as {name} 0x{world.PlayerSerial:X8} at {world.X},{world.Y},{world.Z}");
            output.WriteLine($"watching for {seconds} s. Press Ctrl+C to stop.");

            int journal = world.Journal.Count;
            int effects = world.Effects.Count;
            int properties = world.PropertyListCount;
            object gump = world.LatestGump;
            long nextPing = 20000;
            byte sequence = 0;

            var clock = Stopwatch.StartNew();

            while (clock.Elapsed < TimeSpan.FromSeconds(seconds) && session.Connection.Connected)
            {
                session.Pump();

                for (; journal < world.Journal.Count; ++journal)
                {
                    output.WriteLine($"journal: {world.Journal[journal]}");
                }

                for (; effects < world.Effects.Count; ++effects)
                {
                    output.WriteLine($"effect:  {world.Effects[effects]}");
                }

                if (world.PropertyListCount != properties)
                {
                    properties = world.PropertyListCount;
                    int serial = world.LastPropertySerial;
                    string lines = world.Properties.TryGetValue(serial, out var tooltip) && tooltip.Count > 0
                        ? string.Join(" | ", tooltip)
                        : "(empty)";

                    output.WriteLine($"tooltip 0x{serial:X8}: {lines}");
                }

                if (world.LatestGump != null && !ReferenceEquals(world.LatestGump, gump))
                {
                    gump = world.LatestGump;
                    output.WriteLine($"gump:    {gump}");
                }

                if (clock.ElapsedMilliseconds >= nextPing)
                {
                    session.Connection.Send(ClientPackets.Ping(++sequence));
                    nextPing += 20000;
                }

                Thread.Sleep(50);
            }

            string reason = session.Connection.Connected
                ? "still connected"
                : session.Connection.Fault != null
                    ? $"the connection faulted: {session.Connection.Fault.Message}"
                    : "the shard closed the connection";

            string tail = string.Join(" ", session.Connection.ReceivedIds.Skip(Math.Max(0, session.Connection.ReceivedIds.Count - 12)).Select(id => $"0x{id:X2}"));

            output.WriteLine($"stopped after {clock.Elapsed.TotalSeconds:F0} s at {world.X},{world.Y},{world.Z} ({reason})");

            if (tail.Length > 0)
            {
                output.WriteLine($"last packets: {tail}");
            }

            return session.Connection.Connected ? 0 : 1;
        }
    }
}
