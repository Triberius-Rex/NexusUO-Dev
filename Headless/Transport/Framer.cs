// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Text;

namespace NexusUO.Headless.Transport
{
    /// <summary>
    ///     Big-endian readers over a packet's bytes. UO writes everything in
    ///     network order, and a client that reads little-endian decodes garbage
    ///     that still looks like a packet.
    /// </summary>
    public static class Bin
    {
        public static int U8(byte[] b, int i) => b[i];

        public static int I8(byte[] b, int i) => (sbyte)b[i];

        public static int U16(byte[] b, int i) => (b[i] << 8) | b[i + 1];

        public static int I16(byte[] b, int i) => (short)U16(b, i);

        public static int U32(byte[] b, int i) => (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];

        public static uint U32u(byte[] b, int i) => (uint)U32(b, i);

        public static string Ascii(byte[] b, int i, int length)
        {
            int end = i + length;

            for (int j = i; j < end; ++j)
            {
                if (b[j] == 0)
                {
                    end = j;
                    break;
                }
            }

            return Encoding.ASCII.GetString(b, i, Math.Max(0, end - i)).TrimEnd();
        }

        /// <summary>ASCII, null terminated, from <paramref name="i" />; moves the cursor past the null.</summary>
        public static string AsciiNull(byte[] b, ref int i)
        {
            int start = i;

            while (i < b.Length && b[i] != 0)
            {
                ++i;
            }

            string text = Encoding.ASCII.GetString(b, start, i - start);
            i = Math.Min(b.Length, i + 1);

            return text;
        }

        /// <summary>UTF-16 big-endian, null terminated; moves the cursor past the null.</summary>
        public static string BigUniNull(byte[] b, ref int i)
        {
            var sb = new StringBuilder();

            while (i + 1 < b.Length)
            {
                int c = (b[i] << 8) | b[i + 1];
                i += 2;

                if (c == 0)
                {
                    break;
                }

                sb.Append((char)c);
            }

            return sb.ToString();
        }

        public static string BigUniFixed(byte[] b, ref int i, int chars)
        {
            var sb = new StringBuilder(chars);

            for (int n = 0; n < chars && i + 1 < b.Length; ++n, i += 2)
            {
                int c = (b[i] << 8) | b[i + 1];

                if (c == 0)
                {
                    break;
                }

                sb.Append((char)c);
            }

            return sb.ToString();
        }

        /// <summary>UTF-16 little-endian, null terminated; moves the cursor past the null.</summary>
        public static string LittleUniNull(byte[] b, ref int i)
        {
            var sb = new StringBuilder();

            while (i + 1 < b.Length)
            {
                int c = b[i] | (b[i + 1] << 8);
                i += 2;

                if (c == 0)
                {
                    break;
                }

                sb.Append((char)c);
            }

            return sb.ToString();
        }
    }

    public sealed class UnknownPacketException : Exception
    {
        public UnknownPacketException(int id, byte[] data, int offset, int count)
            : base($"Unknown server packet 0x{id:X2} ({count} bytes buffered). First bytes: {HexPreview(data, offset, count)}")
        {
            PacketId = id;
        }

        public int PacketId { get; }

        public static string HexPreview(byte[] data, int offset, int count)
        {
            var sb = new StringBuilder();
            int take = Math.Min(count, Math.Min(48, data.Length - offset));

            for (int i = 0; i < take; ++i)
            {
                sb.Append(data[offset + i].ToString("X2")).Append(' ');
            }

            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>
    ///     Splits the decoded stream into packets. A packet built with a fixed
    ///     length carries it in the table; one built with only an id carries the
    ///     length at offset 1 and its content starts at offset 3. The one exception
    ///     is the plain gump, whose length sits after its four header fields.
    /// </summary>
    public static class Framer
    {
        /// <summary>
        ///     True when a whole packet is buffered. <paramref name="length" /> is the
        ///     packet length including the id byte.
        /// </summary>
        public static bool TryFrame(byte[] data, int offset, int count, out int length)
        {
            length = 0;

            if (count < 1)
            {
                return false;
            }

            int id = data[offset];

            if (id == PacketLengths.GumpDialog)
            {
                return TryGumpDialog(data, offset, count, out length);
            }

            if (!PacketLengths.TryGet(id, out int known))
            {
                throw new UnknownPacketException(id, data, offset, count);
            }

            if (known > 0)
            {
                length = known;
            }
            else
            {
                if (count < 3)
                {
                    return false;
                }

                length = Bin.U16(data, offset + 1);
            }

            // One-byte packets exist (0x55 LoginComplete), so the floor is 1.
            if (length < 1 || length > 0x10000)
            {
                int back = Math.Max(0, offset - 40);
                string before = UnknownPacketException.HexPreview(data, back, offset - back);

                throw new InvalidOperationException(
                    $"Packet 0x{data[offset]:X2} declares an impossible length of {length}. Bytes before it: {before} | {UnknownPacketException.HexPreview(data, offset, Math.Min(count - offset, 24))}");
            }

            return count >= length;
        }

        /// <summary>
        ///     0xB0: id, serial, gump id, x, y, layout length, layout, line count,
        ///     then a length and a big-unicode string per line. The header is 19
        ///     bytes; a layout or line that cannot fit in a 0x10000-byte packet is
        ///     refused instead of waiting for bytes that can never arrive.
        /// </summary>
        private const int PlainGumpHeaderLength = 19;
        private const int MaxPacketLength = 0x10000;

        private static bool TryGumpDialog(byte[] data, int offset, int count, out int length)
        {
            length = 0;

            if (count < PlainGumpHeaderLength)
            {
                return false;
            }

            int layout = Bin.U16(data, offset + 17);

            if (PlainGumpHeaderLength + layout + 2 > MaxPacketLength)
            {
                throw new InvalidOperationException(
                    $"Plain gump 0xB0 declares a {layout}-byte layout, which cannot fit in a UO packet.");
            }

            int pos = PlainGumpHeaderLength + layout;

            if (count < pos + 2)
            {
                return false;
            }

            int lines = Bin.U16(data, offset + pos);
            pos += 2;

            for (int i = 0; i < lines; ++i)
            {
                if (count < pos + 2)
                {
                    return false;
                }

                int chars = Bin.U16(data, offset + pos);
                long lineBytes = 2L + ((long)chars * 2);

                if (pos + lineBytes > MaxPacketLength)
                {
                    throw new InvalidOperationException(
                        $"Plain gump 0xB0 line {i + 1} declares {chars} characters, which cannot fit in a UO packet.");
                }

                pos += (int)lineBytes;

                if (count < pos)
                {
                    return false;
                }
            }

            length = pos;

            return count >= length;
        }
    }
}
