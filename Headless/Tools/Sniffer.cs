// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.IO;
using System.Threading;

using NexusUO.Headless.Protocol;
using NexusUO.Headless.Transport;

namespace NexusUO.Headless.Tools
{
    /// <summary>
    ///     Connects, sends the account login and prints every packet for a few
    ///     seconds without expecting anything. This is the drill for the one question
    ///     a census cannot answer: what does the shard send before a character
    ///     exists?
    /// </summary>
    public static class Sniffer
    {
        public static int Run(SessionOptions options, int seconds, TextWriter output)
        {
            using var connection = new Connection();

            connection.Connect(options.Host, options.Port);

            var seed = (uint)Environment.TickCount ^ 0x5EED5EEDu;

            if (seed == 0)
            {
                seed = 0x5EED5EED;
            }

            connection.Send(ClientPackets.Seed(seed));
            connection.Send(ClientPackets.AccountLogin(options.Account, options.Password));

            var started = DateTime.UtcNow;

            while ((DateTime.UtcNow - started).TotalSeconds < seconds)
            {
                while (connection.TryTake(out var packet))
                {
                    output.WriteLine($"{packet.Id:X2}  {packet.Data.Length,5}  {UnknownPacketException.HexPreview(packet.Data, 0, packet.Data.Length)}");
                }

                if (connection.Fault != null)
                {
                    output.WriteLine($"read loop ended: {connection.Fault.Message}");
                    break;
                }

                Thread.Sleep(25);
            }

            byte[] pending = connection.PlainSnapshot();

            if (pending.Length > 0)
            {
                output.WriteLine($"unframed: {UnknownPacketException.HexPreview(pending, 0, pending.Length)}");
            }

            output.WriteLine($"received {connection.PacketsReceived} packets, {connection.RawBytesReceived} bytes");

            return 0;
        }
    }
}
