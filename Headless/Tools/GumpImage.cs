// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

using NexusUO.Headless.World;

namespace NexusUO.Headless.Tools
{
    /// <summary>
    ///     Draws a gump's text into a PNG so a moved button or a lost label can be
    ///     seen, and compared by hash when nobody wants to look. It draws text, not
    ///     art: the shard sends no gump art, and guessing at it would make a golden
    ///     image that fails for the wrong reason.
    /// </summary>
    public static class GumpImage
    {
        private const int CharWidth = 6;
        private const int CharHeight = 8;
        private const int Margin = 8;

        public static string Render(GumpState gump, string path)
        {
            gump.FullText(out string labels);

            List<string> lines = new List<string>();

            foreach (string line in labels.Split('\n'))
            {
                if (line.Length > 0 && lines.Count < 200)
                {
                    lines.Add(line.Trim());
                }
            }

            if (lines.Count == 0)
            {
                lines.Add("(no text)");
            }

            int widest = 40;

            foreach (string line in lines)
            {
                widest = Math.Max(widest, Math.Min(line.Length, 120));
            }

            int width = (widest * CharWidth) + (Margin * 2);
            int height = (lines.Count * CharHeight) + (Margin * 2) + CharHeight;

            var pixels = new byte[width * height * 3];

            for (int i = 0; i < pixels.Length; i += 3)
            {
                pixels[i] = 0x1E;
                pixels[i + 1] = 0x1E;
                pixels[i + 2] = 0x28;
            }

            int y = Margin;

            DrawText(pixels, width, height, Margin, y, $"gump {gump.TypeId}  {gump.X},{gump.Y}", 0xF0, 0xD0, 0x60);
            y += CharHeight;

            foreach (string line in lines)
            {
                DrawText(pixels, width, height, Margin, y, line, 0xE0, 0xE0, 0xE0);
                y += CharHeight;
            }

            string hash = Hash(pixels);

            WritePng(path, width, height, pixels);

            return hash;
        }

        public static string Hash(byte[] pixels)
        {
            using var sha = SHA256.Create();

            return Convert.ToHexString(sha.ComputeHash(pixels));
        }

        /// <summary>
        ///     Compares the picture with a stored one. Returns true when they match,
        ///     and writes the new picture beside the golden when they do not, so the
        ///     difference can be looked at.
        /// </summary>
        public static bool Compare(string goldenPath, string currentPath, out string detail)
        {
            if (!File.Exists(goldenPath))
            {
                detail = $"No golden at {goldenPath}; the current picture is at {currentPath}.";

                return false;
            }

            byte[] golden = File.ReadAllBytes(goldenPath);
            byte[] current = File.ReadAllBytes(currentPath);

            bool same = golden.AsSpan().SequenceEqual(current);

            detail = same
                ? $"matches {goldenPath}"
                : $"differs from {goldenPath}; current picture at {currentPath}";

            return same;
        }

        private static void DrawText(byte[] pixels, int width, int height, int x, int y, string text, byte r, byte g, byte b)
        {
            foreach (char c in text)
            {
                DrawChar(pixels, width, height, x, y, c, r, g, b);
                x += CharWidth;
            }
        }

        private static void DrawChar(byte[] pixels, int width, int height, int x, int y, char c, byte r, byte g, byte b)
        {
            string glyph = Glyph(c);

            for (int row = 0; row < 7; ++row)
            {
                for (int col = 0; col < 5; ++col)
                {
                    int index = (row * 5) + col;

                    if (index >= glyph.Length || glyph[index] != '1')
                    {
                        continue;
                    }

                    int px = x + col;
                    int py = y + row;

                    if (px < 0 || py < 0 || px >= width || py >= height)
                    {
                        continue;
                    }

                    int offset = ((py * width) + px) * 3;
                    pixels[offset] = r;
                    pixels[offset + 1] = g;
                    pixels[offset + 2] = b;
                }
            }
        }

        private static string Glyph(char c)
        {
            switch (char.ToUpperInvariant(c))
            {
                case 'A': return "011101000110001111111000110001";
                case 'B': return "111101000111110100011000111110";
                case 'C': return "011101000110000100001000101110";
                case 'D': return "111101000110001100011000111110";
                case 'E': return "111111000011110100001000011111";
                case 'F': return "111111000011110100001000010000";
                case 'G': return "011101000110000101111000101110";
                case 'H': return "100011000111111100011000110001";
                case 'I': return "111110010000100001000010011111";
                case 'J': return "00111000100001000011000110010";
                case 'K': return "100011001010100110001010010001";
                case 'L': return "100001000010000100001000111111";
                case 'M': return "100011101110101101011000110001";
                case 'N': return "100011100110101100111000110001";
                case 'O': return "011101000110001100011000101110";
                case 'P': return "111101000110001111101000010000";
                case 'Q': return "011101000110001100011010001101";
                case 'R': return "111101000110001111101010010001";
                case 'S': return "011111000010000011100000111110";
                case 'T': return "111110010000100001000010000100";
                case 'U': return "100011000110001100011000101110";
                case 'V': return "100011000110001100010101000100";
                case 'W': return "100011000110101101011101110001";
                case 'X': return "100011000101010001000101010001";
                case 'Y': return "100011000101010001000010000100";
                case 'Z': return "111110000100010001000100001111";
                case '0': return "011101000110011101011001101110";
                case '1': return "001000110000100001000010011111";
                case '2': return "011101000100001001100100001111";
                case '3': return "111110001000100000100001111110";
                case '4': return "000100011001010100101111100010";
                case '5': return "111111000011110000010000111110";
                case '6': return "001100100010000111101000101110";
                case '7': return "111110000100010001000100001000";
                case '8': return "011101000101110100011000101110";
                case '9': return "011101000101111000100010011100";
                case '.': return "000000000000000000000001100011";
                case ',': return "000000000000000000000110000100";
                case ':': return "000000110001100000000110001100";
                case '-': return "000000000000000111110000000000";
                case '/': return "000010001000010001000100001000";
                case '(': return "000100010001000010000100000100";
                case ')': return "010000010000010000100010001000";
                case '%': return "110001100100010001000100110001";
                case '#': return "010100101011111010101111101010";
                case '$': return "001000111110100011100010111110";
                case '!': return "001000010000100001000000001000";
                case '?': return "011101000100001001100000001000";
                case '+': return "000000010000100111110010000100";
                case '=': return "000000000011111000001111100000";
                case '>': return "100000100000100000101001000100";
                case '<': return "000100100101000010000100000010";
                case '*': return "000001010011111001001111101010";
                default: return "000000000000000000000000000000";
            }
        }

        private static void WritePng(string path, int width, int height, byte[] rgb)
        {
            using var file = File.Create(path);

            file.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);

            var ihdr = new byte[13];
            WriteInt32(ihdr, 0, width);
            WriteInt32(ihdr, 4, height);
            ihdr[8] = 8;  // bit depth
            ihdr[9] = 2;  // truecolour
            ihdr[10] = 0;
            ihdr[11] = 0;
            ihdr[12] = 0;

            WriteChunk(file, "IHDR", ihdr);

            var raw = new byte[(width * 3 + 1) * height];
            int cursor = 0;

            for (int y = 0; y < height; ++y)
            {
                raw[cursor++] = 0; // filter: none
                Array.Copy(rgb, y * width * 3, raw, cursor, width * 3);
                cursor += width * 3;
            }

            using var compressed = new MemoryStream();

            using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, true))
            {
                z.Write(raw, 0, raw.Length);
            }

            WriteChunk(file, "IDAT", compressed.ToArray());
            WriteChunk(file, "IEND", Array.Empty<byte>());
        }

        private static void WriteChunk(Stream stream, string type, byte[] data)
        {
            var header = new byte[4];
            WriteInt32(header, 0, data.Length);
            stream.Write(header, 0, 4);

            byte[] typeBytes = Encoding.ASCII.GetBytes(type);
            stream.Write(typeBytes, 0, 4);
            stream.Write(data, 0, data.Length);

            uint crc = Crc32(typeBytes, data);
            var crcBytes = new byte[4];
            WriteInt32(crcBytes, 0, unchecked((int)crc));
            stream.Write(crcBytes, 0, 4);
        }

        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];

            for (uint i = 0; i < 256; ++i)
            {
                uint c = i;

                for (int k = 0; k < 8; ++k)
                {
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                }

                table[i] = c;
            }

            return table;
        }

        private static uint Crc32(byte[] first, byte[] second)
        {
            uint crc = 0xFFFFFFFFu;

            crc = Update(crc, first);
            crc = Update(crc, second);

            return crc ^ 0xFFFFFFFFu;
        }

        private static uint Update(uint crc, byte[] data)
        {
            foreach (byte b in data)
            {
                crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }

            return crc;
        }

        private static void WriteInt32(byte[] b, int offset, int value)
        {
            b[offset] = (byte)(value >> 24);
            b[offset + 1] = (byte)(value >> 16);
            b[offset + 2] = (byte)(value >> 8);
            b[offset + 3] = (byte)value;
        }
    }
}
