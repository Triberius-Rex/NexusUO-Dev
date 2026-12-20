// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;

using NexusUO.Headless.World;

using Server.Network;

namespace NexusUO.Headless.Transport
{
    /// <summary>
    ///     A socket that turns the shard's byte stream into whole packets. Before
    ///     game login the stream is plain; after it, every byte is Huffman
    ///     compressed, in regions that end with a terminal code, so the decoder
    ///     resets between regions and can be fed a partial region safely.
    /// </summary>
    public sealed class Connection : IDisposable
    {
        private readonly TcpClient _client = new TcpClient();
        private readonly HuffmanDecoder _decoder = new HuffmanDecoder();
        private readonly List<byte> _plain = new List<byte>();
        private readonly Queue<PacketRecord> _incoming = new Queue<PacketRecord>();
        private readonly object _sync = new object();
        private readonly List<byte> _decoded = new List<byte>();

        private Thread _reader;
        private volatile bool _running;
        private Exception _fault;

        public string Host { get; private set; }

        public int Port { get; private set; }

        /// <summary>Set right before the game login is sent: the reply is compressed.</summary>
        public bool Compressed { get; set; }

        /// <summary>Every packet id framed so far, in order. For a failure message.</summary>
        public List<int> ReceivedIds { get; } = new List<int>();

        /// <summary>Every framed packet's id and length, in order.</summary>
        public List<(int Id, int Length)> ReceivedFrames { get; } = new List<(int, int)>();

        public int PacketsReceived { get; private set; }

        public int RawBytesReceived { get; private set; }

        public bool Connected => _running && _client.Connected;

        public Exception Fault => _fault;

        /// <summary>Every packet as it arrives, for a census.</summary>
        public Action<PacketRecord> Observer { get; set; }

        public void Connect(string host, int port, int timeoutMs = 10000)
        {
            Host = host;
            Port = port;

            IAsyncResult pending = _client.BeginConnect(host, port, null, null);

            if (!pending.AsyncWaitHandle.WaitOne(timeoutMs))
            {
                throw new TimeoutException($"No answer from {host}:{port} in {timeoutMs} ms.");
            }

            _client.EndConnect(pending);
            _client.NoDelay = true;

            _running = true;
            _reader = new Thread(ReadLoop) { IsBackground = true, Name = "headless-reader" };
            _reader.Start();
        }

        private void ReadLoop()
        {
            var buffer = new byte[16384];

            try
            {
                NetworkStream stream = _client.GetStream();

                while (_running)
                {
                    int read;

                    try
                    {
                        read = stream.Read(buffer, 0, buffer.Length);
                    }
                    catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
                    {
                        break;
                    }

                    if (read <= 0)
                    {
                        break;
                    }

                    RawBytesReceived += read;

                    lock (_sync)
                    {
                        if (Compressed)
                        {
                            _decoded.Clear();
                            _decoder.Feed(buffer, 0, read, _decoded);
                            _plain.AddRange(_decoded);
                        }
                        else
                        {
                            for (int i = 0; i < read; ++i)
                            {
                                _plain.Add(buffer[i]);
                            }
                        }

                        DrainFrames();
                    }
                }
            }
            catch (Exception ex)
            {
                _fault = ex;
            }
            finally
            {
                _running = false;
            }
        }

        private void DrainFrames()
        {
            int offset = 0;
            int available = _plain.Count;

            while (offset < available)
            {
                byte[] view = _plain.ToArray();
                int count = available - offset;

                bool complete;
                int length = 0;

                try
                {
                    complete = Framer.TryFrame(view, offset, count, out length);
                }
                catch (Exception ex)
                {
                    var tail = new List<string>();

                    for (int i = Math.Max(0, ReceivedFrames.Count - 12); i < ReceivedFrames.Count; ++i)
                    {
                        tail.Add($"0x{ReceivedFrames[i].Id:X2}/{ReceivedFrames[i].Length}");
                    }

                    throw new InvalidOperationException($"{ex.Message} Previous frames: {string.Join(" ", tail)}", ex);
                }

                if (!complete)
                {
                    break;
                }

                var packet = new byte[length];
                Array.Copy(view, offset, packet, 0, length);

                offset += length;
                PacketsReceived++;

                var record = new PacketRecord { Id = length > 0 ? packet[0] : -1, Data = packet };

                ReceivedIds.Add(record.Id);
                ReceivedFrames.Add((record.Id, length));
                _incoming.Enqueue(record);
                Observer?.Invoke(record);
            }

            if (offset > 0)
            {
                _plain.RemoveRange(0, offset);
            }
        }

        public void Send(byte[] bytes)
        {
            if (!_running)
            {
                throw new InvalidOperationException("The connection is closed.");
            }

            // Outbound stays plain. This shard compresses only what it sends:
            // its game-login handler sets CompressionEnabled, which Packet.Compile
            // reads, but nothing ever installs an inbound decoder, so a compressed
            // client packet reaches CheckEncrypted undecoded and is thrown away.
            _client.GetStream().Write(bytes, 0, bytes.Length);
        }

        /// <summary>Takes the next buffered packet, if one is waiting.</summary>
        public bool TryTake(out PacketRecord packet)
        {
            lock (_sync)
            {
                if (_incoming.Count > 0)
                {
                    packet = _incoming.Dequeue();

                    return true;
                }
            }

            packet = null;

            return false;
        }

        /// <summary>The decoded bytes of a packet that has not finished arriving.</summary>
        public byte[] PlainSnapshot()
        {
            lock (_sync)
            {
                return _plain.ToArray();
            }
        }

        public void Dispose()
        {
            _running = false;

            try
            {
                _client.Close();
            }
            catch
            {
                // closing twice is not an error worth reporting
            }

            _reader?.Join(1000);
            _client.Dispose();
        }
    }
}
