// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;

using Server.Crucible.Frameworks.Spawn.Web;

namespace Server.Crucible.Frameworks.MyRunUO
{
    //
    // Draws the paper doll straight from the client files without GDI+ or
    // Ultima.dll, so the same renderer works on Windows and Linux.
    //
    // The file formats (gump UOP/MUL, tiledata.mul and hues.mul) follow
    // the Ultima SDK in polserver/UOFiddler (Beerware, see
    // Documentation/Engineering/licensing.md). Everything here is managed
    // code and the PNG is written with PngWriter.
    //
    internal static class PaperDollArt
    {
        private const int GumpWidth = 260;
        private const int GumpHeight = 237;
        private const int GumpCount = 0xFFFF;
        private const int MaleItemOffset = 50000;
        private const int FemaleItemOffset = 60000;
        private const int MaxGumpCache = 128;

        private static readonly object _sync = new object();

        private static string _loadedDirectory;
        private static ClientArt _art;

        public static byte[] RenderPng(PaperDollSnapshot snapshot, string clientDirectory)
        {
            if (snapshot == null || String.IsNullOrWhiteSpace(clientDirectory))
            {
                return null;
            }

            lock (_sync)
            {
                ClientArt art = GetArt(clientDirectory);

                if (art == null)
                {
                    return null;
                }

                return art.Render(snapshot);
            }
        }

        private static ClientArt GetArt(string directory)
        {
            if (String.Equals(directory, _loadedDirectory, StringComparison.OrdinalIgnoreCase) &&
                _art != null)
            {
                return _art;
            }

            _art = ClientArt.TryLoad(directory);
            _loadedDirectory = _art == null ? null : directory;

            return _art;
        }

        private sealed class ClientArt
        {
            private readonly GumpArchive _gumps;
            private readonly ushort[] _animations;
            private readonly bool[] _partialHue;
            private readonly ushort[][] _hues;
            private readonly Dictionary<int, DecodedGump> _gumpCache =
                new Dictionary<int, DecodedGump>();

            private ClientArt(
                GumpArchive gumps,
                ushort[] animations,
                bool[] partialHue,
                ushort[][] hues)
            {
                _gumps = gumps;
                _animations = animations;
                _partialHue = partialHue;
                _hues = hues;
            }

            public static ClientArt TryLoad(string directory)
            {
                if (String.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
                {
                    return null;
                }

                try
                {
                    GumpArchive gumps = GumpArchive.Open(directory);

                    if (gumps == null)
                    {
                        return null;
                    }

                    string tileDataPath = Path.Combine(directory, "tiledata.mul");
                    string huesPath = Path.Combine(directory, "hues.mul");

                    if (!File.Exists(tileDataPath) || !File.Exists(huesPath))
                    {
                        gumps.Dispose();

                        return null;
                    }

                    ushort[] animations;
                    bool[] partialHue;

                    if (!LoadTileData(tileDataPath, out animations, out partialHue))
                    {
                        gumps.Dispose();

                        return null;
                    }

                    ushort[][] hues = LoadHues(huesPath);

                    if (hues == null)
                    {
                        gumps.Dispose();

                        return null;
                    }

                    return new ClientArt(gumps, animations, partialHue, hues);
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        "[PaperDollRenderer] Client art load failed: " + ex.Message);

                    return null;
                }
            }

            public byte[] Render(PaperDollSnapshot snapshot)
            {
                byte[] canvas = new byte[GumpWidth * GumpHeight * 4];

                if (!DrawGump(canvas, snapshot.BodyGump, snapshot.Hue, true))
                {
                    return null;
                }

                if (snapshot.Pieces != null)
                {
                    for (int index = 0; index < snapshot.Pieces.Count; index++)
                    {
                        PaperDollPiece piece = snapshot.Pieces[index];

                        if (piece == null ||
                            piece.Graphic < 0 ||
                            piece.Graphic >= _animations.Length)
                        {
                            continue;
                        }

                        int animation = _animations[piece.Graphic];

                        if (animation <= 0)
                        {
                            continue;
                        }

                        int gumpIndex =
                            (snapshot.Female ? FemaleItemOffset : MaleItemOffset) +
                            animation;
                        bool partialHue = _partialHue[piece.Graphic];

                        if (!DrawGump(canvas, gumpIndex, piece.Hue, partialHue) &&
                            snapshot.Female)
                        {
                            DrawGump(
                                canvas,
                                MaleItemOffset + animation,
                                piece.Hue,
                                partialHue);
                        }
                    }
                }

                using (var output = new MemoryStream())
                {
                    using (var png = new PngWriter(output, GumpWidth, GumpHeight, true))
                    {
                        int rowBytes = GumpWidth * 4;

                        for (int y = 0; y < GumpHeight; y++)
                        {
                            Buffer.BlockCopy(
                                canvas,
                                y * rowBytes,
                                png.Row,
                                0,
                                rowBytes);
                            png.CommitRow();
                        }
                    }

                    return output.ToArray();
                }
            }

            private bool DrawGump(
                byte[] canvas,
                int gumpIndex,
                int hue,
                bool partialHue)
            {
                DecodedGump gump = LoadGump(gumpIndex);

                if (gump == null)
                {
                    return false;
                }

                ushort[] hueColors = hue > 0 ? GetHueColors(hue - 1) : null;

                int maxX = Math.Min(gump.Width, GumpWidth);
                int maxY = Math.Min(gump.Height, GumpHeight);

                for (int y = 0; y < maxY; y++)
                {
                    int sourceRow = y * gump.Width;
                    int targetRow = y * GumpWidth * 4;

                    for (int x = 0; x < maxX; x++)
                    {
                        ushort color = gump.Pixels[sourceRow + x];

                        if ((color & 0x8000) == 0)
                        {
                            continue;
                        }

                        if (hueColors != null)
                        {
                            if (!partialHue)
                            {
                                color = (ushort)(
                                    hueColors[(color >> 10) & 0x1F] | 0x8000);
                            }
                            else
                            {
                                int red = (color >> 10) & 0x1F;
                                int green = (color >> 5) & 0x1F;
                                int blue = color & 0x1F;

                                if (red == green && red == blue)
                                {
                                    color = (ushort)(
                                        hueColors[(color >> 10) & 0x1F] | 0x8000);
                                }
                            }
                        }

                        int target = targetRow + (x * 4);

                        canvas[target] = Expand5((color >> 10) & 0x1F);
                        canvas[target + 1] = Expand5((color >> 5) & 0x1F);
                        canvas[target + 2] = Expand5(color & 0x1F);
                        canvas[target + 3] = 255;
                    }
                }

                return true;
            }

            private ushort[] GetHueColors(int index)
            {
                index &= 0x3FFF;

                if (index < 0 || index >= _hues.Length)
                {
                    index = 0;
                }

                return _hues[index];
            }

            private DecodedGump LoadGump(int index)
            {
                if (_gumpCache.TryGetValue(index, out DecodedGump cached))
                {
                    return cached;
                }

                DecodedGump gump = _gumps.Decode(index);

                if (gump != null)
                {
                    if (_gumpCache.Count >= MaxGumpCache)
                    {
                        _gumpCache.Clear();
                    }

                    _gumpCache[index] = gump;
                }

                return gump;
            }

            private static byte Expand5(int value)
            {
                return (byte)((value << 3) | (value >> 2));
            }

            private static bool LoadTileData(
                string path,
                out ushort[] animations,
                out bool[] partialHue)
            {
                animations = new ushort[0];
                partialHue = new bool[0];

                byte[] data = File.ReadAllBytes(path);
                bool flags64Bit;
                int itemLength;

                if (data.Length >= 3188736)
                {
                    flags64Bit = true;
                    itemLength = 0x10000;
                }
                else if (data.Length >= 1644544)
                {
                    flags64Bit = false;
                    itemLength = 0x8000;
                }
                else
                {
                    flags64Bit = false;
                    itemLength = 0x4000;
                }

                animations = new ushort[itemLength];
                partialHue = new bool[itemLength];

                int position = 0;

                // Land table: 0x4000 entries, grouped in 32-entry blocks.
                for (int i = 0; i < 0x4000; i++)
                {
                    if ((i & 0x1F) == 0)
                    {
                        position += 4;
                    }

                    position += flags64Bit ? 8 : 4;
                    position += 2;
                    position += 20;

                    if (position > data.Length)
                    {
                        return false;
                    }
                }

                // Item table: flags, weight, quality, miscData, unk2,
                // quantity, animation, unk3, hue, stackingOffset, value,
                // height and the 20-byte name.
                for (int i = 0; i < itemLength; i++)
                {
                    if ((i & 0x1F) == 0)
                    {
                        position += 4;
                    }

                    if (position + (flags64Bit ? 8 : 4) + 33 > data.Length)
                    {
                        break;
                    }

                    uint lowFlags = ReadUInt32(data, position);
                    bool isPartial = (lowFlags & 0x00040000u) != 0;

                    position += flags64Bit ? 8 : 4;
                    position += 1; // weight
                    position += 1; // quality
                    position += 2; // miscData
                    position += 1; // unk2
                    position += 1; // quantity

                    ushort animation = ReadUInt16(data, position);

                    position += 2; // animation
                    position += 1; // unk3
                    position += 1; // hue
                    position += 1; // stackingOffset
                    position += 1; // value
                    position += 1; // height
                    position += 20; // name

                    partialHue[i] = isPartial;
                    animations[i] = animation;
                }

                return true;
            }

            private static ushort[][] LoadHues(string path)
            {
                ushort[][] hues = new ushort[3000][];

                for (int i = 0; i < hues.Length; i++)
                {
                    hues[i] = new ushort[32];
                }

                byte[] data = File.ReadAllBytes(path);
                int blockCount = Math.Min(data.Length / 708, 375);
                int position = 0;
                int index = 0;

                for (int block = 0; block < blockCount; block++)
                {
                    position += 4; // block header

                    for (int entry = 0; entry < 8; entry++)
                    {
                        for (int color = 0; color < 32; color++)
                        {
                            hues[index][color] =
                                ReadUInt16(data, position + (color * 2));
                        }

                        position += 88;
                        index++;
                    }
                }

                return hues;
            }
        }

        private sealed class DecodedGump
        {
            public DecodedGump(int width, int height, ushort[] pixels)
            {
                Width = width;
                Height = height;
                Pixels = pixels;
            }

            public int Width { get; }

            public int Height { get; }

            public ushort[] Pixels { get; }
        }

        private sealed class GumpArchive : IDisposable
        {
            private struct GumpEntry
            {
                public long Offset;
                public int Length;
                public int Width;
                public int Height;
                public short Flag;
                public bool Valid;
            }

            private readonly FileStream _stream;
            private readonly GumpEntry[] _entries;
            private readonly bool _uop;

            private GumpArchive(
                FileStream stream,
                GumpEntry[] entries,
                bool uop)
            {
                _stream = stream;
                _entries = entries;
                _uop = uop;
            }

            public static GumpArchive Open(string directory)
            {
                string uopPath = Path.Combine(directory, "gumpartLegacyMUL.uop");

                if (File.Exists(uopPath))
                {
                    return OpenUop(uopPath);
                }

                string idxPath = Path.Combine(directory, "gumpidx.mul");
                string mulPath = Path.Combine(directory, "gumpart.mul");

                if (File.Exists(idxPath) && File.Exists(mulPath))
                {
                    return OpenMul(idxPath, mulPath);
                }

                return null;
            }

            private static GumpArchive OpenMul(string idxPath, string mulPath)
            {
                byte[] index = File.ReadAllBytes(idxPath);
                int count = Math.Min(index.Length / 12, GumpCount);
                GumpEntry[] entries = new GumpEntry[GumpCount];

                for (int i = 0; i < count; i++)
                {
                    int lookup = ReadInt32(index, i * 12);
                    int length = ReadInt32(index, i * 12 + 4) & 0x7FFFFFFF;
                    int extra = ReadInt32(index, i * 12 + 8);

                    if (lookup < 0 || length <= 0 || extra == -1)
                    {
                        continue;
                    }

                    int width = (extra >> 16) & 0xFFFF;
                    int height = extra & 0xFFFF;

                    if (width <= 0 || height <= 0)
                    {
                        continue;
                    }

                    entries[i] = new GumpEntry
                    {
                        Offset = lookup,
                        Length = length,
                        Width = width,
                        Height = height,
                        Flag = 0,
                        Valid = true
                    };
                }

                var stream = new FileStream(
                    mulPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read);

                return new GumpArchive(stream, entries, false);
            }

            private static GumpArchive OpenUop(string path)
            {
                var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read);

                try
                {
                    byte[] header = ReadBytes(stream, 0, 28);

                    if (header == null || ReadUInt32(header, 0) != 0x0050594Du)
                    {
                        stream.Dispose();

                        return null;
                    }

                    long nextBlock = ReadInt64(header, 12);
                    string pattern = Path.GetFileNameWithoutExtension(path)
                        .ToLowerInvariant();
                    var hashes = new Dictionary<ulong, int>(GumpCount);

                    for (int i = 0; i < GumpCount; i++)
                    {
                        string name = String.Format(
                            CultureInfo.InvariantCulture,
                            "build/{0}/{1:D8}.tga",
                            pattern,
                            i);
                        ulong hash = HashFileName(name);

                        if (!hashes.ContainsKey(hash))
                        {
                            hashes.Add(hash, i);
                        }
                    }

                    GumpEntry[] entries = new GumpEntry[GumpCount];

                    while (nextBlock > 0 && nextBlock < stream.Length)
                    {
                        byte[] blockHeader = ReadBytes(stream, nextBlock, 12);

                        if (blockHeader == null)
                        {
                            break;
                        }

                        int filesCount = ReadInt32(blockHeader, 0);
                        long followingBlock = ReadInt64(blockHeader, 4);

                        if (filesCount < 0 || filesCount > 1000000)
                        {
                            break;
                        }

                        long position = nextBlock + 12;

                        for (int i = 0; i < filesCount; i++)
                        {
                            byte[] record = ReadBytes(stream, position, 34);

                            if (record == null)
                            {
                                break;
                            }

                            position += 34;

                            long offset = ReadInt64(record, 0);
                            int headerLength = ReadInt32(record, 8);
                            int compressedLength = ReadInt32(record, 12);
                            ulong hash = ReadUInt64(record, 20);
                            short flag = ReadInt16(record, 32);

                            if (offset == 0 || compressedLength < 0)
                            {
                                continue;
                            }

                            if (!hashes.TryGetValue(hash, out int index))
                            {
                                continue;
                            }

                            offset += headerLength;

                            if (offset < 0 || offset > stream.Length)
                            {
                                continue;
                            }

                            if (flag == 3)
                            {
                                if (offset + compressedLength > stream.Length)
                                {
                                    continue;
                                }

                                entries[index] = new GumpEntry
                                {
                                    Offset = offset,
                                    Length = compressedLength,
                                    Flag = flag,
                                    Valid = true
                                };
                            }
                            else
                            {
                                int dataLength = compressedLength - 8;

                                if (dataLength <= 0 ||
                                    offset + compressedLength > stream.Length)
                                {
                                    continue;
                                }

                                byte[] extra = ReadBytes(stream, offset, 8);

                                if (extra == null)
                                {
                                    continue;
                                }

                                int width = ReadInt32(extra, 0);
                                int height = ReadInt32(extra, 4);

                                if (width <= 0 || height <= 0)
                                {
                                    continue;
                                }

                                entries[index] = new GumpEntry
                                {
                                    Offset = offset + 8,
                                    Length = dataLength,
                                    Width = width,
                                    Height = height,
                                    Flag = flag,
                                    Valid = true
                                };
                            }
                        }

                        nextBlock = followingBlock;
                    }

                    return new GumpArchive(stream, entries, true);
                }
                catch
                {
                    stream.Dispose();

                    throw;
                }
            }

            public DecodedGump Decode(int index)
            {
                if (index < 0 || index >= _entries.Length)
                {
                    return null;
                }

                GumpEntry entry = _entries[index];

                if (!entry.Valid)
                {
                    return null;
                }

                int width;
                int height;
                int rleOffset;
                byte[] data;

                if (!_uop || entry.Flag == 0)
                {
                    width = entry.Width;
                    height = entry.Height;
                    rleOffset = 0;
                    data = ReadBytes(_stream, entry.Offset, entry.Length);
                }
                else
                {
                    byte[] compressed = ReadBytes(_stream, entry.Offset, entry.Length);

                    if (compressed == null)
                    {
                        return null;
                    }

                    byte[] inflated = ZlibDecompress(compressed);

                    if (inflated == null)
                    {
                        return null;
                    }

                    if (entry.Flag == 3)
                    {
                        inflated = MythicDecompress(inflated);
                    }

                    if (inflated == null || inflated.Length < 8)
                    {
                        return null;
                    }

                    width = ReadInt32(inflated, 0);
                    height = ReadInt32(inflated, 4);
                    rleOffset = 8;
                    data = inflated;
                }

                if (data == null ||
                    width <= 0 ||
                    height <= 0 ||
                    width > 4096 ||
                    height > 4096 ||
                    (long)width * height > 4 * 1024 * 1024)
                {
                    return null;
                }

                ushort[] pixels = new ushort[width * height];
                int lookupBase = rleOffset;

                for (int y = 0; y < height; y++)
                {
                    if (lookupBase + (y * 4) + 4 > data.Length)
                    {
                        return null;
                    }

                    int rowPosition =
                        rleOffset + (ReadInt32(data, lookupBase + (y * 4)) * 4);

                    if (rowPosition < rleOffset || rowPosition > data.Length)
                    {
                        return null;
                    }

                    int x = 0;

                    while (x < width)
                    {
                        if (rowPosition + 4 > data.Length)
                        {
                            break;
                        }

                        ushort color = ReadUInt16(data, rowPosition);
                        ushort run = ReadUInt16(data, rowPosition + 2);

                        rowPosition += 4;

                        if (run == 0)
                        {
                            break;
                        }

                        int next = Math.Min(x + run, width);

                        if (color != 0)
                        {
                            ushort pixel = (ushort)(color ^ 0x8000);
                            int rowStart = y * width;

                            for (int px = x; px < next; px++)
                            {
                                pixels[rowStart + px] = pixel;
                            }
                        }

                        x = next;
                    }
                }

                return new DecodedGump(width, height, pixels);
            }

            public void Dispose()
            {
                _stream.Dispose();
            }
        }

        private static byte[] ZlibDecompress(byte[] compressed)
        {
            try
            {
                using (var input = new MemoryStream(compressed))
                using (var zlib = new ZLibStream(input, CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    zlib.CopyTo(output);

                    return output.ToArray();
                }
            }
            catch
            {
                return null;
            }
        }

        //
        // The compressed gump entries in gumpartLegacyMUL.uop use the
        // UOFiddler "Mythic" pipeline: a 4-byte XOR length header, then
        // move-to-front coding and a frequency table decoder.
        //
        private static byte[] MythicDecompress(byte[] buffer)
        {
            if (buffer == null || buffer.Length < 4)
            {
                return null;
            }

            byte[] list = new byte[buffer.Length - 4];
            Buffer.BlockCopy(buffer, 4, list, 0, list.Length);

            byte[] decoded = MoveToFrontDecode(list);

            return MythicInternalDecompress(decoded);
        }

        private static byte[] MoveToFrontDecode(byte[] input)
        {
            byte[] symbols = new byte[256];
            byte[] output = new byte[input.Length];

            for (int i = 0; i < 256; i++)
            {
                symbols[i] = (byte)i;
            }

            for (int i = 0; i < input.Length; i++)
            {
                int index = input[i];

                output[i] = symbols[index];

                for (int j = index; j > 0; j--)
                {
                    symbols[j] = symbols[j - 1];
                }

                symbols[0] = output[i];
            }

            return output;
        }

        private static byte[] MythicInternalDecompress(byte[] input)
        {
            if (input == null || input.Length < 1024)
            {
                return null;
            }

            byte[] symbolTable = new byte[256];
            byte[] frequency = new byte[256];
            int[] partialInput = new int[768];

            for (int i = 0; i < 256; i++)
            {
                symbolTable[i] = (byte)i;
                partialInput[i] = ReadInt32(input, i * 4);
            }

            int sum = 0;

            for (int i = 0; i < 256; i++)
            {
                sum += partialInput[i];
            }

            if (sum <= 0 || sum > 64 * 1024 * 1024)
            {
                return sum == 0 ? Array.Empty<byte>() : null;
            }

            byte[] output = new byte[sum];
            int nonZeroCount = 0;

            for (int i = 0; i < 256; i++)
            {
                if (partialInput[i] != 0)
                {
                    nonZeroCount++;
                }
            }

            MythicFrequency(partialInput, frequency);

            int m = 0;

            for (int i = 0; i < nonZeroCount; i++)
            {
                byte freq = frequency[i];

                if (m + 1024 >= input.Length)
                {
                    return null;
                }

                symbolTable[input[m + 1024]] = freq;
                partialInput[freq + 256] = m + 1;
                m += partialInput[freq];
                partialInput[freq + 512] = m;
            }

            int val = symbolTable[0];
            int remaining = nonZeroCount;

            for (int count = 0; count < sum; count++)
            {
                int reference = partialInput[val + 256];

                output[count] = (byte)val;

                if (reference < partialInput[val + 512])
                {
                    int idx = reference + 1024 < input.Length
                        ? input[reference + 1024]
                        : 0;

                    partialInput[val + 256] = reference + 1;

                    if (idx != 0)
                    {
                        ShiftLeft(symbolTable, idx);
                        symbolTable[idx] = (byte)val;
                        val = symbolTable[0];
                    }
                }
                else if (remaining-- > 0)
                {
                    ShiftLeft(symbolTable, remaining);
                    val = symbolTable[0];
                }
            }

            return output;
        }

        private static void MythicFrequency(int[] input, byte[] output)
        {
            int[] temp = new int[256];

            Array.Copy(input, temp, 256);

            for (int i = 0; i < 256; i++)
            {
                int value = 0;
                byte index = 0;

                for (int j = 0; j < 256; j++)
                {
                    if (temp[j] > value)
                    {
                        index = (byte)j;
                        value = temp[j];
                    }
                }

                if (value == 0)
                {
                    break;
                }

                output[i] = index;
                temp[index] = 0;
            }
        }

        private static void ShiftLeft(byte[] input, int element)
        {
            for (int i = 0; i < element; i++)
            {
                input[i] = input[i + 1];
            }
        }

        //
        // HashFileName and the UOP directory layout come from the Ultima
        // SDK UopUtils in polserver/UOFiddler (Beerware).
        //
        private static ulong HashFileName(string s)
        {
            uint eax, ecx, edx, ebx, esi, edi;

            unchecked
            {
                eax = ecx = edx = ebx = esi = edi = 0;
                ebx = edi = esi = (uint)s.Length + 0xDEADBEEFu;

                int i;

                for (i = 0; i + 12 < s.Length; i += 12)
                {
                    edi = (uint)(
                        (s[i + 7] << 24) |
                        (s[i + 6] << 16) |
                        (s[i + 5] << 8) |
                        s[i + 4]) + edi;
                    esi = (uint)(
                        (s[i + 11] << 24) |
                        (s[i + 10] << 16) |
                        (s[i + 9] << 8) |
                        s[i + 8]) + esi;
                    edx = (uint)(
                        (s[i + 3] << 24) |
                        (s[i + 2] << 16) |
                        (s[i + 1] << 8) |
                        s[i]) - esi;
                    edx = (edx + ebx) ^ (esi >> 28) ^ (esi << 4);
                    esi += edi;
                    edi = (edi - edx) ^ (edx >> 26) ^ (edx << 6);
                    edx += esi;
                    esi = (esi - edi) ^ (edi >> 24) ^ (edi << 8);
                    edi += edx;
                    ebx = (edx - esi) ^ (esi >> 16) ^ (esi << 16);
                    esi += edi;
                    edi = (edi - ebx) ^ (ebx >> 13) ^ (ebx << 19);
                    ebx += esi;
                    esi = (esi - edi) ^ (edi >> 28) ^ (edi << 4);
                    edi += ebx;
                }

                if (s.Length - i > 0)
                {
                    switch (s.Length - i)
                    {
                        case 12:
                            esi += (uint)s[i + 11] << 24;
                            goto case 11;
                        case 11:
                            esi += (uint)s[i + 10] << 16;
                            goto case 10;
                        case 10:
                            esi += (uint)s[i + 9] << 8;
                            goto case 9;
                        case 9:
                            esi += s[i + 8];
                            goto case 8;
                        case 8:
                            edi += (uint)s[i + 7] << 24;
                            goto case 7;
                        case 7:
                            edi += (uint)s[i + 6] << 16;
                            goto case 6;
                        case 6:
                            edi += (uint)s[i + 5] << 8;
                            goto case 5;
                        case 5:
                            edi += s[i + 4];
                            goto case 4;
                        case 4:
                            ebx += (uint)s[i + 3] << 24;
                            goto case 3;
                        case 3:
                            ebx += (uint)s[i + 2] << 16;
                            goto case 2;
                        case 2:
                            ebx += (uint)s[i + 1] << 8;
                            goto case 1;
                        case 1:
                            ebx += s[i];
                            break;
                    }

                    esi = (esi ^ edi) - ((edi >> 18) ^ (edi << 14));
                    ecx = (esi ^ ebx) - ((esi >> 21) ^ (esi << 11));
                    edi = (edi ^ ecx) - ((ecx >> 7) ^ (ecx << 25));
                    esi = (esi ^ edi) - ((edi >> 16) ^ (edi << 16));
                    edx = (esi ^ ecx) - ((esi >> 28) ^ (esi << 4));
                    edi = (edi ^ edx) - ((edx >> 18) ^ (edx << 14));
                    eax = (esi ^ edi) - ((edi >> 8) ^ (edi << 24));

                    return ((ulong)edi << 32) | eax;
                }

                return ((ulong)esi << 32) | eax;
            }
        }

        private static byte[] ReadBytes(Stream stream, long offset, int count)
        {
            if (offset < 0 || count < 0 || offset + count > stream.Length)
            {
                return null;
            }

            byte[] buffer = new byte[count];

            stream.Position = offset;

            int total = 0;

            while (total < count)
            {
                int read = stream.Read(buffer, total, count - total);

                if (read <= 0)
                {
                    return null;
                }

                total += read;
            }

            return buffer;
        }

        private static ushort ReadUInt16(byte[] data, int offset)
        {
            return (ushort)(data[offset] | (data[offset + 1] << 8));
        }

        private static short ReadInt16(byte[] data, int offset)
        {
            return (short)ReadUInt16(data, offset);
        }

        private static uint ReadUInt32(byte[] data, int offset)
        {
            return (uint)(
                data[offset] |
                (data[offset + 1] << 8) |
                (data[offset + 2] << 16) |
                (data[offset + 3] << 24));
        }

        private static int ReadInt32(byte[] data, int offset)
        {
            return (int)ReadUInt32(data, offset);
        }

        private static ulong ReadUInt64(byte[] data, int offset)
        {
            return ReadUInt32(data, offset) |
                   ((ulong)ReadUInt32(data, offset + 4) << 32);
        }

        private static long ReadInt64(byte[] data, int offset)
        {
            return (long)ReadUInt64(data, offset);
        }
    }
}
