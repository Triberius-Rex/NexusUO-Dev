// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

using NexusUO.Headless.Transport;
using NexusUO.Headless.World;

namespace NexusUO.Headless.Tools
{
    /// <summary>
    ///     Connects, logs in and prints every packet the shard sends with a count.
    ///     This is the first thing to run on a new build: the client stops on an id
    ///     it does not know, so the output is the list of packets nobody has parsed.
    /// </summary>
    public static class Census
    {
        public static int Run(SessionOptions options, int seconds, TextWriter output)
        {
            var counts = new SortedDictionary<int, int>();
            var sizes = new Dictionary<int, (int Min, int Max)>();

            options.KeepPacketLog = false;
            options.OnPacket = packet =>
            {
                counts.TryGetValue(packet.Id, out int n);
                counts[packet.Id] = n + 1;

                if (!sizes.TryGetValue(packet.Id, out (int Min, int Max) range))
                {
                    sizes[packet.Id] = (packet.Data.Length, packet.Data.Length);
                }
                else
                {
                    sizes[packet.Id] = (Math.Min(range.Min, packet.Data.Length), Math.Max(range.Max, packet.Data.Length));
                }
            };

            using var session = new Session(options);

            try
            {
                session.Connect();
                session.Enter();
            }
            catch (UnknownPacketException unknown)
            {
                output.WriteLine($"STOPPED: {unknown.Message}");
                output.WriteLine("Add the id to Transport/PacketLengths.cs and a parser to Protocol/ServerPackets.cs.");

                return 2;
            }

            var sw = Stopwatch.StartNew();

            while (sw.Elapsed.TotalSeconds < seconds)
            {
                session.Pump();
                Thread.Sleep(25);
            }

            output.WriteLine($"session {session.Describe}, version {options.Version}");
            output.WriteLine($"packets: {counts.Values.Sum()} in {sw.Elapsed.TotalSeconds:0.0} s, {counts.Count} distinct ids");
            output.WriteLine();
            output.WriteLine("  id    count   size");

            foreach (KeyValuePair<int, int> entry in counts)
            {
                (int min, int max) = sizes[entry.Key];
                string size = min == max ? min.ToString() : $"{min}-{max}";

                output.WriteLine($"  0x{entry.Key:X2}  {entry.Value,6}   {size}");
            }

            if (session.World.Journal.Count > 0)
            {
                output.WriteLine();
                output.WriteLine("journal:");
                output.WriteLine(session.World.JournalText(10));
            }

            return 0;
        }
    }

    /// <summary>
    ///     Sends broken input on purpose. The shard should answer or close, never
    ///     hang, and a fresh login afterwards proves it is still serving.
    /// </summary>
    public static class Fuzzer
    {
        public static int Run(SessionOptions options, int rounds, bool random, TextWriter output)
        {
            int sent = 0;
            int survived = 0;

            using var session = new Session(options);

            try
            {
                session.Connect();
                session.Enter();
            }
            catch (Exception ex)
            {
                output.WriteLine($"Could not log in, so nothing was fuzzed: {ex.Message}");

                return 3;
            }

            var seed = new Random(random ? Environment.TickCount : 12345);

            for (int i = 0; i < rounds; ++i)
            {
                byte[] payload = MakePayload(seed, random);

                try
                {
                    session.Connection.Send(payload);
                    ++sent;
                }
                catch (Exception ex)
                {
                    output.WriteLine($"send {i}: {ex.GetType().Name}: {ex.Message}");
                    break;
                }

                Thread.Sleep(20);

                try
                {
                    session.Pump();
                    survived++;
                }
                catch (Exception ex)
                {
                    output.WriteLine($"round {i} raised {ex.GetType().Name}: {ex.Message}");
                    break;
                }

                if (session.Connection.Fault != null)
                {
                    output.WriteLine($"round {i}: the read loop ended: {session.Connection.Fault.Message}");
                    break;
                }
            }

            output.WriteLine($"sent {sent}, answered {survived}, alive: {session.Connection.Connected}");

            // A fresh login is the real test: a broken socket proves nothing if the
            // shard died with it.
            using var probe = new Session(options);

            try
            {
                probe.Connect();
                probe.Enter();

                output.WriteLine("the shard still serves a fresh login");

                return 0;
            }
            catch (Exception ex)
            {
                output.WriteLine($"a fresh login failed after fuzzing: {ex.Message}");

                return 4;
            }
        }

        private static byte[] MakePayload(Random random, bool chaos)
        {
            int shape = random.Next(0, 5);

            switch (shape)
            {
                case 0:
                    // a known packet with its length stripped
                    return new byte[] { 0x06 };
                case 1:
                    // a silly length on a variable packet
                    return new byte[] { 0x11, 0xFF, 0xFF, 0x01 };
                case 2:
                {
                    // a long run of one byte
                    var b = new byte[random.Next(8, 64)];
                    b[0] = (byte)random.Next(0, 256);

                    return b;
                }
                case 3:
                {
                    // a real use request with a nonsense serial
                    var b = new byte[5];
                    b[0] = 0x06;
                    b[1] = 0x7F;
                    b[2] = 0xFF;
                    b[3] = 0xFF;
                    b[4] = 0xFF;

                    return b;
                }
                default:
                {
                    var b = new byte[random.Next(2, 128)];
                    random.NextBytes(b);

                    if (chaos)
                    {
                        b[0] = (byte)random.Next(0, 256);
                    }

                    return b;
                }
            }
        }
    }

    /// <summary>
    ///     Many sessions at once, so a change can be measured under a crowd rather
    ///     than one player. It reports what the shard told each client, not what a
    ///     profiler said.
    /// </summary>
    public static class Soak
    {
        public sealed class Result
        {
            public int Started;
            public int LoggedIn;
            public int Failed;
            public int Packets;
            public double Seconds;
            public List<string> Failures = new List<string>();
        }

        public static Result Run(SessionOptions options, int clients, int seconds, int parallel, TextWriter output)
        {
            var result = new Result();
            var sw = Stopwatch.StartNew();
            var threads = new List<Thread>();
            var gate = new object();
            int index = 0;

            int step = Math.Max(1, clients / Math.Max(1, parallel));

            while (index < clients)
            {
                int batch = Math.Min(step, clients - index);

                for (int i = 0; i < batch; ++i)
                {
                    int number = index + i;

                    var thread = new Thread(() =>
                    {
                        var perClient = new SessionOptions
                        {
                            Host = options.Host,
                            Port = options.Port,
                            Account = options.Account,
                            Password = options.Password,
                            Version = options.Version,
                            CharacterName = options.CharacterName,
                            KeepPacketLog = false
                        };

                        using var session = new Session(perClient);

                        lock (gate)
                        {
                            result.Started++;
                        }

                        try
                        {
                            session.Connect();
                            session.Enter();

                            lock (gate)
                            {
                                result.LoggedIn++;
                            }

                            var runUntil = DateTime.UtcNow.AddSeconds(seconds);

                            while (DateTime.UtcNow < runUntil)
                            {
                                session.Pump();
                                Thread.Sleep(50);
                            }
                        }
                        catch (Exception ex)
                        {
                            lock (gate)
                            {
                                result.Failed++;
                                result.Failures.Add($"client {number}: {ex.GetType().Name}: {ex.Message}");
                            }
                        }
                        finally
                        {
                            lock (gate)
                            {
                                result.Packets += session.Connection.PacketsReceived;
                            }
                        }
                    });

                    thread.IsBackground = true;
                    threads.Add(thread);
                    thread.Start();
                }

                index += batch;

                bool anyAlive = threads.Exists(t => t.IsAlive);

                if (anyAlive)
                {
                    threads.FindAll(t => t.IsAlive).ForEach(t => t.Join());
                }
            }

            foreach (Thread t in threads)
            {
                t.Join();
            }

            result.Seconds = sw.Elapsed.TotalSeconds;

            output.WriteLine($"clients {result.Started}, logged in {result.LoggedIn}, failed {result.Failed}, {result.Seconds:0.0} s");

            foreach (string failure in result.Failures.Take(10))
            {
                output.WriteLine("  " + failure);
            }

            return result;
        }
    }

    /// <summary>
    ///     Logs in once per client version. The main account runs with a short
    ///     wait. When a Player account is given, a second pass waits as long as
    ///     the shard's kick delay, so a version below the required one can show
    ///     up as a disconnect. The shard sends the out-of-date warning after
    ///     LoginTimer clears NetState.BlockAllPackets, so either the warning
    ///     gump or chat lines, or the delayed kick, can be reported.
    /// </summary>
    public static class VersionMatrix
    {
        public static readonly string[] Versions = { "7.0.0.0", "7.0.9.0", "7.0.45.65", "7.0.90.4", "5.0.0.0" };

        private static readonly TimeSpan MainWait = TimeSpan.FromMilliseconds(1200);

        public static int Run(SessionOptions options, TextWriter output)
        {
            int entered = RunPass(options, options.Account, options.Password, options.CharacterName, MainWait, "main account", output);

            if (!string.IsNullOrEmpty(options.PlayerAccount))
            {
                output.WriteLine();

                TimeSpan wait = TimeSpan.FromSeconds(options.KickWait > 0 ? options.KickWait : 22);

                entered += RunPass(options, options.PlayerAccount, options.PlayerPassword, options.PlayerCharacter, wait, "player account", output);
            }

            return entered == 0 ? 5 : 0;
        }

        private static int RunPass(
            SessionOptions options,
            string account,
            string password,
            string character,
            TimeSpan wait,
            string label,
            TextWriter output)
        {
            output.WriteLine($"{label} {account}, wait {wait.TotalSeconds:0.#} s per version");

            int entered = 0;
            int disconnected = 0;

            foreach (string version in Versions)
            {
                var perVersion = new SessionOptions
                {
                    Host = options.Host,
                    Port = options.Port,
                    Account = account,
                    Password = password,
                    Version = version,
                    CharacterName = character ?? "",
                    KeepPacketLog = false
                };

                using var session = new Session(perVersion);

                try
                {
                    session.Connect();
                    session.Enter();

                    var clock = Stopwatch.StartNew();

                    bool dropped = false;
                    string warning = null;

                    while (clock.Elapsed < wait)
                    {
                        session.Pump();

                        warning ??= FindWarning(session);

                        if (!session.Connection.Connected)
                        {
                            dropped = true;
                            break;
                        }

                        if (session.Connection.Fault != null)
                        {
                            throw session.Connection.Fault;
                        }

                        Thread.Sleep(10);
                    }

                    if (!dropped && !session.Connection.Connected)
                    {
                        dropped = true;
                    }

                    entered++;

                    string status = dropped
                        ? $"disconnected after {clock.Elapsed.TotalSeconds:0.0} s"
                        : $"stayed connected for {clock.Elapsed.TotalSeconds:0.0} s";

                    if (wait <= TimeSpan.FromSeconds(2) && !dropped && warning == null)
                    {
                        status = "";
                    }

                    string suffix = (status.Length > 0 ? ", " + status : "") + (warning != null ? $"; {warning}" : "");

                    output.WriteLine($"{version,-12} entered the world{suffix}");

                    if (dropped)
                    {
                        disconnected++;
                    }
                }
                catch (Exception ex)
                {
                    output.WriteLine($"{version,-12} failed: {ex.Message}");
                }
            }

            output.WriteLine($"{entered} of {Versions.Length} versions entered the world as {account}; {disconnected} disconnected during the wait.");

            return entered;
        }

        private static string FindWarning(Session session)
        {
            foreach (JournalEntry entry in session.World.Journal)
            {
                if (entry.Text == null)
                {
                    continue;
                }

                if (entry.Text.Contains("client version", StringComparison.OrdinalIgnoreCase) ||
                    entry.Text.Contains("out of date", StringComparison.OrdinalIgnoreCase))
                {
                    return "warning: " + entry.Text;
                }
            }

            GumpState gump = session.World.LatestGump;

            if (gump != null && (gump.HasText("out of date") || gump.HasText("client version")))
            {
                return "out-of-date warning gump";
            }

            return null;
        }
    }
}
