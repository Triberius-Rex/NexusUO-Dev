// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NexusUO.Headless.Protocol
{
    /// <summary>
    ///     Builds the packets a client sends. Every layout here was read out of the
    ///     handler in Scripts/Network/PlayerPackets.cs that reads it, so the client
    ///     and the shard cannot drift.
    /// </summary>
    public static class ClientPackets
    {
        public static byte[] Seed(uint seed)
        {
            var b = new byte[4];
            b[0] = (byte)(seed >> 24);
            b[1] = (byte)(seed >> 16);
            b[2] = (byte)(seed >> 8);
            b[3] = (byte)seed;

            return b;
        }

        /// <summary>0x80, 62 bytes: name(30), password(30), one spare.</summary>
        public static byte[] AccountLogin(string account, string password)
        {
            var b = new byte[62];
            b[0] = 0x80;
            WriteAsciiFixed(b, 1, account, 30);
            WriteAsciiFixed(b, 31, password, 30);

            return b;
        }

        /// <summary>0x91, 65 bytes: auth id, name(30), password(30).</summary>
        public static byte[] GameLogin(int authId, string account, string password)
        {
            var b = new byte[65];
            b[0] = 0x91;
            WriteInt32(b, 1, authId);
            WriteAsciiFixed(b, 5, account, 30);
            WriteAsciiFixed(b, 35, password, 30);

            return b;
        }

        public static byte[] ClientVersion(string version)
        {
            // The shard registers 0xBD with length 0, so it reads the length from
            // the packet. Without it, the two text bytes are read as a length of
            // 14126 and the packet waits in the buffer for ever.
            byte[] text = Encoding.ASCII.GetBytes(version);
            int length = 3 + text.Length + 1;

            var b = new byte[length];
            b[0] = 0xBD;
            b[1] = (byte)(length >> 8);
            b[2] = (byte)length;

            Array.Copy(text, 0, b, 3, text.Length);

            return b;
        }

        /// <summary>
        ///     0x5D, 73 bytes. PlayCharacter skips 36 bytes (magic, name, unknown),
        ///     reads flags, skips 24, reads the slot, skips 4.
        /// </summary>
        public static byte[] PlayCharacter(int slot, string name, int flags = 0)
        {
            var b = new byte[73];
            b[0] = 0x5D;
            WriteInt32(b, 1, unchecked((int)0xEDEDEDED));
            WriteAsciiFixed(b, 5, name, 30);
            WriteInt32(b, 37, flags);
            WriteInt32(b, 65, slot);

            return b;
        }

        /// <summary>
        ///     0xF8, 106 bytes. Defaults: human male, city index 0, profession 0,
        ///     stats 30/30/30, Swords 50 and Tactics 50, hue 0, no hair, shirt
        ///     and pants hue 0. Offsets follow PlayerPackets.CreateCharacter.
        ///     Pass <paramref name="options"/> for gender, race, city, profession,
        ///     stats, skills or appearance.
        /// </summary>
        public static byte[] CreateCharacter(string name, CreateCharacterOptions options = null)
        {
            options ??= new CreateCharacterOptions();

            var b = new byte[106];
            b[0] = 0xF8;
            WriteAsciiFixed(b, 10, name, 30);
            b[54] = (byte)options.Profession;
            b[70] = (byte)options.GenderRace;
            b[71] = (byte)options.Strength;
            b[72] = (byte)options.Dexterity;
            b[73] = (byte)options.Intelligence;

            List<SkillChoice> skills = options.Skills ?? new List<SkillChoice>();

            for (int i = 0; i < 4; ++i)
            {
                SkillChoice skill = i < skills.Count ? skills[i] : null;

                b[74 + (i * 2)] = (byte)(skill?.Id ?? 0);
                b[75 + (i * 2)] = (byte)(skill?.Value ?? 0);
            }

            WriteInt16(b, 82, options.SkinHue);
            WriteInt16(b, 84, options.HairStyle);
            WriteInt16(b, 86, options.HairHue);
            WriteInt16(b, 88, options.BeardStyle);
            WriteInt16(b, 90, options.BeardHue);
            b[93] = (byte)options.CityIndex;
            WriteInt16(b, 102, options.ShirtHue);
            WriteInt16(b, 104, options.PantsHue);

            return b;
        }

        /// <summary>0x02, 7 bytes: direction, sequence, fastwalk key.</summary>
        public static byte[] Move(int direction, byte sequence, uint fastWalkKey = 0)
        {
            var b = new byte[7];
            b[0] = 0x02;
            b[1] = (byte)direction;
            b[2] = sequence;
            WriteInt32(b, 3, unchecked((int)fastWalkKey));

            return b;
        }

        public static byte[] Use(int serial)
        {
            var b = new byte[5];
            b[0] = 0x06;
            WriteInt32(b, 1, serial);

            return b;
        }

        public static byte[] Attack(int serial)
        {
            var b = new byte[5];
            b[0] = 0x05;
            WriteInt32(b, 1, serial);

            return b;
        }

        public static byte[] Lift(int serial, int amount)
        {
            var b = new byte[7];
            b[0] = 0x07;
            WriteInt32(b, 1, serial);
            b[5] = (byte)(amount >> 8);
            b[6] = (byte)amount;

            return b;
        }

        /// <summary>0x08, 15 bytes: item, x, y, z, grid, destination.</summary>
        public static byte[] Drop(int item, int x, int y, int z, byte grid, int destination)
        {
            var b = new byte[15];
            b[0] = 0x08;
            WriteInt32(b, 1, item);
            WriteInt16(b, 5, x);
            WriteInt16(b, 7, y);
            b[9] = (byte)(sbyte)z;
            b[10] = grid;
            WriteInt32(b, 11, destination);

            return b;
        }

        /// <summary>0x13, 10 bytes: item, layer, destination. Sent after a lift.</summary>
        public static byte[] Equip(int item, int layer, int destination)
        {
            var b = new byte[10];
            b[0] = 0x13;
            WriteInt32(b, 1, item);
            b[5] = (byte)layer;
            WriteInt32(b, 6, destination);

            return b;
        }

        /// <summary>
        ///     0xAD, unicode speech. The shard registers it with length 0, so the
        ///     length sits at offset 1 and the fields start at offset 3.
        ///     <para>
        ///         A keyword list is what makes speech act. The shard passes
        ///         <c>_EmptyInts</c> as the keywords of plain speech
        ///         (<c>Scripts/Network/PlayerPackets.cs:1728</c>), so
        ///         <c>SpeechEventArgs.HasKeyword</c> is false for every line typed
        ///         without it and no vendor keyword branch can fire. Real clients
        ///         send the keyword ids their speech table gives them; this writes
        ///         one or two ids the same way, with the high nibble of the first id
        ///         carried in the count word.
        ///     </para>
        /// </summary>
        public static byte[] Speech(string text, int[] keywords = null, int hue = 0x03B2, int font = 3, string lang = "ENU")
        {
            var ms = new MemoryStream();
            ms.WriteByte(0xAD);
            ms.WriteByte(0); // length, patched below
            ms.WriteByte(0);
            ms.WriteByte(keywords is { Length: > 0 } ? (byte)0xC0 : (byte)0); // MessageType.Regular, plus Encoded
            ms.WriteByte((byte)(hue >> 8));
            ms.WriteByte((byte)hue);
            ms.WriteByte((byte)(font >> 8));
            ms.WriteByte((byte)font);

            byte[] langBytes = Encoding.ASCII.GetBytes(lang.PadRight(4).Substring(0, 4));
            ms.Write(langBytes, 0, 4);

            if (keywords is { Length: > 0 })
            {
                int count = Math.Min(keywords.Length, 2);
                int word = (count << 4) | ((keywords[0] >> 8) & 0xF);

                ms.WriteByte((byte)(word >> 8));
                ms.WriteByte((byte)word);
                ms.WriteByte((byte)keywords[0]);

                if (count == 2)
                {
                    int second = (keywords[1] & 0xFFF) << 4;

                    ms.WriteByte((byte)(second >> 8));
                    ms.WriteByte((byte)second);
                }

                byte[] utf8 = Encoding.UTF8.GetBytes(text ?? "");

                ms.Write(utf8, 0, utf8.Length);
                ms.WriteByte(0);

                return WithLength(ms);
            }

            foreach (char c in text ?? "")
            {
                ms.WriteByte((byte)(c >> 8));
                ms.WriteByte((byte)c);
            }

            ms.WriteByte(0);
            ms.WriteByte(0);

            return WithLength(ms);
        }

        /// <summary>
        ///     The keyword ids this shard's speech handlers test, read from
        ///     <c>Scripts/Mobiles/AI/VendorAI.cs</c> and
        ///     <c>Scripts/Mobiles/NPCs/PlayerVendor.cs</c>. The phrase wins over the
        ///     last word, because "vendor buy" answers to 0x3C and not to 0x171.
        /// </summary>
        public static int[] KeywordsFor(string text)
        {
            string line = (text ?? "").Trim().ToLowerInvariant();

            if (line.EndsWith("vendor buy"))
            {
                return new[] { 0x3C };
            }

            if (line.EndsWith("vendor sell"))
            {
                return new[] { 0x14D };
            }

            if (line.EndsWith("vendor browse"))
            {
                return new[] { 0x3D };
            }

            if (line.EndsWith("vendor collect"))
            {
                return new[] { 0x3E };
            }

            int space = line.LastIndexOf(' ');
            string word = space < 0 ? line : line[(space + 1)..];

            return word switch
            {
                "buy" => new[] { 0x171 },
                "sell" => new[] { 0x177 },
                "browse" => new[] { 0x172 },
                "collect" => new[] { 0x173 },
                _ => Array.Empty<int>()
            };
        }

        /// <summary>0x6C, 19 bytes: target reply.</summary>
        public static byte[] TargetReply(int targetId, int type, int serial, int x, int y, int z, int graphic)
        {
            var b = new byte[19];
            b[0] = 0x6C;
            b[1] = (byte)type;
            WriteInt32(b, 2, targetId);
            b[6] = 0;
            WriteInt32(b, 7, serial);
            WriteInt16(b, 11, x);
            WriteInt16(b, 13, y);
            WriteInt16(b, 15, z);
            WriteInt16(b, 17, graphic);

            return b;
        }

        /// <summary>0xB1: gump reply with switches and text entries.</summary>
        public static byte[] GumpReply(
            int serial, int typeId, int buttonId, IReadOnlyList<int> switches = null, IReadOnlyList<(int Id, string Text)> entries = null)
        {
            var ms = new MemoryStream();
            ms.WriteByte(0xB1);
            ms.WriteByte(0); // length, patched by WithLength
            ms.WriteByte(0);
            WriteInt32(ms, serial);
            WriteInt32(ms, typeId);
            WriteInt32(ms, buttonId);

            switches ??= Array.Empty<int>();
            WriteInt32(ms, switches.Count);

            foreach (int sw in switches)
            {
                WriteInt32(ms, sw);
            }

            entries ??= Array.Empty<(int, string)>();
            WriteInt32(ms, entries.Count);

            foreach ((int id, string text) in entries)
            {
                ms.WriteByte((byte)(id >> 8));
                ms.WriteByte((byte)id);

                var chars = text ?? "";
                ms.WriteByte((byte)(chars.Length >> 8));
                ms.WriteByte((byte)chars.Length);

                foreach (char c in chars)
                {
                    ms.WriteByte((byte)(c >> 8));
                    ms.WriteByte((byte)c);
                }
            }

            return WithLength(ms);
        }

        /// <summary>0x9A: ascii prompt answer. The shard reads serial, prompt id, type, then the text.</summary>
        public static byte[] PromptReply(int serial, int promptId, string text)
        {
            var ms = new MemoryStream();
            ms.WriteByte(0x9A);
            ms.WriteByte(0); // length, patched by WithLength
            ms.WriteByte(0);
            WriteInt32(ms, serial);
            WriteInt32(ms, promptId);
            WriteInt32(ms, 1);

            byte[] bytes = Encoding.ASCII.GetBytes(text ?? "");
            ms.Write(bytes, 0, bytes.Length);
            ms.WriteByte(0);

            return WithLength(ms);
        }

        /// <summary>0xC2: unicode prompt answer.</summary>
        public static byte[] PromptReplyUnicode(int serial, int promptId, string text, string lang = "ENU")
        {
            var ms = new MemoryStream();
            ms.WriteByte(0xC2);
            ms.WriteByte(0); // length, patched by WithLength
            ms.WriteByte(0);
            WriteInt32(ms, serial);
            WriteInt32(ms, promptId);
            WriteInt32(ms, 1);

            byte[] langBytes = Encoding.ASCII.GetBytes(lang.PadRight(4).Substring(0, 4));
            ms.Write(langBytes, 0, 4);

            foreach (char c in text ?? "")
            {
                ms.WriteByte((byte)c);
                ms.WriteByte((byte)(c >> 8));
            }

            ms.WriteByte(0);
            ms.WriteByte(0);

            return WithLength(ms);
        }

        public static byte[] WarMode(bool war)
        {
            var b = new byte[5];
            b[0] = 0x72;
            b[1] = (byte)(war ? 1 : 0);

            return b;
        }

        public static byte[] Ping(byte sequence)
        {
            var b = new byte[2];
            b[0] = 0x73;
            b[1] = sequence;

            return b;
        }

        /// <summary>0xBF 0x1C: cast a spell by id.</summary>
        public static byte[] CastSpell(int spellId)
        {
            var b = new byte[10];
            b[0] = 0xBF;
            WriteInt16(b, 1, 10);
            WriteInt16(b, 3, 0x1C);
            WriteInt16(b, 5, spellId);

            return b;
        }

        /// <summary>0xBF 0x13, 9 bytes: ask for the context menu of one entity.</summary>
        public static byte[] ContextMenuRequest(int serial)
        {
            var b = new byte[9];
            b[0] = 0xBF;
            WriteInt16(b, 1, 9);
            WriteInt16(b, 3, 0x13);
            WriteInt32(b, 5, serial);

            return b;
        }

        /// <summary>0xBF 0x10, 9 bytes: ask for one entity's tooltip (0xD6).</summary>
        public static byte[] ObjectPropertyListRequest(int serial)
        {
            var b = new byte[9];
            b[0] = 0xBF;
            WriteInt16(b, 1, 9);
            WriteInt16(b, 3, 0x10);
            WriteInt32(b, 5, serial);

            return b;
        }

        /// <summary>0xBF 0x15, 11 bytes: choose one line of the last context menu.</summary>
        public static byte[] ContextMenuResponse(int serial, int index)
        {
            var b = new byte[11];
            b[0] = 0xBF;
            WriteInt16(b, 1, 11);
            WriteInt16(b, 3, 0x15);
            WriteInt32(b, 5, serial);
            WriteInt16(b, 9, index);

            return b;
        }

        /// <summary>0xBF 0x09: disarm.</summary>
        public static byte[] Disarm()
        {
            var b = new byte[5];
            b[0] = 0xBF;
            WriteInt16(b, 1, 5);
            WriteInt16(b, 3, 0x09);

            return b;
        }

        /// <summary>
        ///     0x9F: vendor sell reply. The shard reads the vendor serial, then a
        ///     count, then a serial and an amount per item.
        /// </summary>
        public static byte[] VendorSell(int vendorSerial, IReadOnlyList<(int Serial, int Amount)> items)
        {
            var ms = new MemoryStream();
            ms.WriteByte(0x9F);
            ms.WriteByte(0); // length, patched by WithLength
            ms.WriteByte(0);
            WriteInt32(ms, vendorSerial);
            WriteInt16(ms, items.Count);

            foreach ((int serial, int amount) in items)
            {
                WriteInt32(ms, serial);
                WriteInt16(ms, amount);
            }

            return WithLength(ms);
        }

        /// <summary>
        ///     0x3B: vendor buy reply. The shard reads the length, vendor serial
        ///     and flag; when the flag is 2 it reads 7-byte records of a layer
        ///     byte, serial and amount until the packet ends.
        /// </summary>
        public static byte[] VendorBuy(int vendorSerial, IReadOnlyList<(int Serial, int Amount)> items)
        {
            var ms = new MemoryStream();
            ms.WriteByte(0x3B);
            ms.WriteByte(0); // length, patched by WithLength
            ms.WriteByte(0);
            WriteInt32(ms, vendorSerial);
            ms.WriteByte(2); // buy

            int layer = 0;

            foreach ((int serial, int amount) in items)
            {
                ms.WriteByte((byte)layer++);
                WriteInt32(ms, serial);
                WriteInt16(ms, amount);
            }

            return WithLength(ms);
        }

        /// <summary>Writes the total length at offset 1 for a packet that carries one.</summary>
        private static byte[] WithLength(MemoryStream ms)
        {
            byte[] bytes = ms.ToArray();

            bytes[1] = (byte)(bytes.Length >> 8);
            bytes[2] = (byte)bytes.Length;

            return bytes;
        }

        public static void WriteAsciiFixed(byte[] b, int offset, string text, int length)
        {
            text ??= "";

            for (int i = 0; i < length && i < text.Length; ++i)
            {
                b[offset + i] = (byte)text[i];
            }
        }

        public static void WriteInt32(byte[] b, int offset, int value)
        {
            b[offset] = (byte)(value >> 24);
            b[offset + 1] = (byte)(value >> 16);
            b[offset + 2] = (byte)(value >> 8);
            b[offset + 3] = (byte)value;
        }

        public static void WriteInt16(byte[] b, int offset, int value)
        {
            b[offset] = (byte)(value >> 8);
            b[offset + 1] = (byte)value;
        }

        private static void WriteInt32(Stream s, int value)
        {
            s.WriteByte((byte)(value >> 24));
            s.WriteByte((byte)(value >> 16));
            s.WriteByte((byte)(value >> 8));
            s.WriteByte((byte)value);
        }

        private static void WriteInt16(Stream s, int value)
        {
            s.WriteByte((byte)(value >> 8));
            s.WriteByte((byte)value);
        }
    }
}
