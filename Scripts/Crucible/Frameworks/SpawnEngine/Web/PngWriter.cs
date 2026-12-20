// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

#region References
using System;
using System.IO;
using System.IO.Compression;
#endregion

namespace Server.Crucible.Frameworks.Spawn.Web
{
    //
    // A very small PNG encoder (8 bit truecolour, no interlacing).
    //
    // The shard used to get its map images from GDI+, which the runtime
    // only provides on Windows. A PNG is a handful of chunks around a
    // zlib stream, so the maps can be written on any platform with no
    // extra dependency.
    //
    public sealed class PngWriter : IDisposable
    {
        private const byte FilterNone = 0;

        private static readonly byte[] s_Signature =
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A
        };

        private static readonly uint[] s_CrcTable = BuildCrcTable();

        private readonly Stream m_Output;
        private readonly MemoryStream m_Compressed = new MemoryStream();
        private readonly ZLibStream m_Zlib;
        private readonly byte[] m_Row;
        private readonly byte[] m_Filtered;
        private readonly int m_Height;

        private int m_RowsWritten;
        private bool m_Disposed;

        public PngWriter(Stream output, int width, int height)
            : this(output, width, height, false)
        {
        }

        public PngWriter(Stream output, int width, int height, bool alpha)
        {
            if (output == null)
            {
                throw new ArgumentNullException(nameof(output));
            }

            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height));
            }

            m_Output = output;
            m_Height = height;

            int bytesPerPixel = alpha ? 4 : 3;

            m_Row = new byte[width * bytesPerPixel];
            m_Filtered = new byte[m_Row.Length + 1];

            var header = new byte[13];

            WriteInt32(header, 0, width);
            WriteInt32(header, 4, height);
            header[8] = 8;  // bit depth
            header[9] = (byte)(alpha ? 6 : 2); // colour type: RGBA or RGB
            header[10] = 0; // compression: deflate
            header[11] = 0; // filter method
            header[12] = 0; // interlace: none

            m_Output.Write(s_Signature, 0, s_Signature.Length);
            WriteChunk("IHDR", header);

            m_Zlib = new ZLibStream(m_Compressed, CompressionLevel.Fastest, true);
        }

        //
        // Fill with RGB triples (red, green, blue per pixel), or RGBA quads
        // when created with alpha, then call CommitRow once per image row.
        //
        public byte[] Row => m_Row;

        public int RowsWritten => m_RowsWritten;

        public void CommitRow()
        {
            if (m_Disposed)
            {
                throw new ObjectDisposedException(nameof(PngWriter));
            }

            if (m_RowsWritten >= m_Height)
            {
                throw new InvalidOperationException(
                    "More rows were written than the image is tall.");
            }

            m_Filtered[0] = FilterNone;
            Buffer.BlockCopy(m_Row, 0, m_Filtered, 1, m_Row.Length);

            m_Zlib.Write(m_Filtered, 0, m_Filtered.Length);

            m_RowsWritten++;
        }

        public void Dispose()
        {
            if (m_Disposed)
            {
                return;
            }

            m_Disposed = true;

            m_Zlib.Dispose();

            WriteChunk("IDAT", m_Compressed.ToArray());
            WriteChunk("IEND", Array.Empty<byte>());

            m_Output.Flush();
        }

        private void WriteChunk(string type, byte[] data)
        {
            var length = new byte[4];
            WriteInt32(length, 0, data.Length);
            m_Output.Write(length, 0, length.Length);

            var name = new byte[4];

            for (int i = 0; i < 4; i++)
            {
                name[i] = (byte)type[i];
            }

            m_Output.Write(name, 0, name.Length);
            m_Output.Write(data, 0, data.Length);

            uint crc = 0xFFFFFFFFu;

            crc = Crc32(crc, name, name.Length);
            crc = Crc32(crc, data, data.Length);
            crc ^= 0xFFFFFFFFu;

            var checksum = new byte[4];
            WriteInt32(checksum, 0, (int)crc);
            m_Output.Write(checksum, 0, checksum.Length);
        }

        private static uint Crc32(uint crc, byte[] buffer, int length)
        {
            for (int i = 0; i < length; i++)
            {
                crc = s_CrcTable[(crc ^ buffer[i]) & 0xFF] ^ (crc >> 8);
            }

            return crc;
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];

            for (uint i = 0; i < 256; i++)
            {
                uint value = i;

                for (int bit = 0; bit < 8; bit++)
                {
                    value = (value & 1) != 0
                        ? 0xEDB88320u ^ (value >> 1)
                        : value >> 1;
                }

                table[i] = value;
            }

            return table;
        }

        private static void WriteInt32(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }
    }
}
