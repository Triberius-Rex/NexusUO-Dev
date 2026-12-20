// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Text;

using NexusUO.Headless.Transport;
using NexusUO.Headless.World;

using Server.Network;

namespace NexusUO.Headless.Protocol
{
    /// <summary>
    ///     Turns the packets the shard sends into world state. The offset rule is the
    ///     shard's own: a packet built with only an id carries a two-byte length at
    ///     offset 1, so its content starts at offset 3. A packet built with a fixed
    ///     length starts at offset 1.
    /// </summary>
    public static class ServerPackets
    {
        private const int VariableStart = 3;

        public sealed class LoginAnswer
        {
            public List<(int Index, string Name, int Address)> Servers { get; } = new List<(int, string, int)>();

            public List<(string Name, int Slot)> Characters { get; } = new List<(string, int)>();

            public bool CharacterListReceived { get; set; }
        }

        public static void Apply(WorldState world, PacketRecord record, LoginAnswer login)
        {
            byte[] b = record.Data;

            world.Packets.Add(record);

            switch (record.Id)
            {
                case 0x1B:
                    WorldEntry(world, b);
                    break;
                case 0xA8:
                    ServerList(login, b);
                    break;
                case 0xA9:
                    CharacterList(login, b);
                    break;
                case 0x82:
                    throw new InvalidOperationException($"The shard rejected the login (reason 0x{b[1]:X2}).");
                case 0x11:
                    Status(world, b);
                    break;
                case 0x2D:
                    Attributes(world, b);
                    break;
                case 0xA2:
                    ManaUpdate(world, b);
                    break;
                case 0xA3:
                    StamUpdate(world, b);
                    break;
                case 0x16:
                case 0x17:
                    Healthbar(world, b);
                    break;
                case 0x1C:
                    AsciiMessage(world, b);
                    break;
                case 0xAE:
                    UnicodeMessage(world, b);
                    break;
                case 0xC1:
                    LocalizedMessage(world, b);
                    break;
                case 0x20:
                    MobileUpdate(world, b);
                    break;
                case 0x77:
                    MobileMoving(world, b);
                    break;
                case 0x78:
                    MobileIncoming(world, b);
                    break;
                case 0x1D:
                    world.Mobiles.Remove(Bin.U32(b, 1));
                    break;
                case 0xF3:
                    WorldItem(world, b);
                    break;
                case 0x25:
                    ContainerItem(world, b, 1);
                    break;
                case 0x3C:
                    ContainerContent(world, b);
                    break;
                case 0x3B:
                    ++world.VendorEndCount;
                    break;
                case 0xBF:
                    Extended(world, b);
                    break;
                case 0xD6:
                    PropertyList(world, b);
                    break;
                case 0x24:
                    world.OpenVendorSerial = Bin.U32(b, 1);
                    break;
                case 0x74:
                    VendorBuyList(world, b);
                    break;
                case 0x9E:
                    VendorSellList(world, b);
                    break;
                case 0xA1:
                    Hits(world, b);
                    break;
                case 0x54:
                    Sound(world, b);
                    break;
                case 0x70:
                    Effect(world, b, false);
                    break;
                case 0xC0:
                    Effect(world, b, true);
                    break;
                case 0xC7:
                    ParticleEffect(world, b);
                    break;
                case 0xDD:
                    PackedGump(world, b);
                    break;
                case 0xB0:
                    PlainGump(world, b);
                    break;
                case 0x6C:
                    world.TargetCursor.Add((0, 0, 0));
                    break;
                case 0xAB:
                    world.PromptSerial = Bin.U32(b, 3);
                    world.PromptId = Bin.U32(b, 7);
                    break;
                case 0x55:
                    world.InWorld = true;
                    break;
                case 0x28:
                    world.Dead = true;
                    break;
                case 0x65:
                    world.Season = $"weather {b[1]}";
                    break;
            }
        }

        private static void WorldEntry(WorldState world, byte[] b)
        {
            world.PlayerSerial = Bin.U32(b, 1);
            world.X = Bin.U16(b, 11);
            world.Y = Bin.U16(b, 13);
            world.Z = Bin.I16(b, 15);
            world.Direction = Bin.U8(b, 17);

            MobileState me = GetMobile(world, world.PlayerSerial);
            me.Body = Bin.U16(b, 9);
            me.X = world.X;
            me.Y = world.Y;
            me.Z = world.Z;
            me.Direction = world.Direction;
            me.IsPlayer = true;
        }

        private static void ServerList(LoginAnswer login, byte[] b)
        {
            login.Servers.Clear();

            int count = Bin.U16(b, 4);
            int pos = 6;

            for (int i = 0; i < count && pos + 40 <= b.Length; ++i)
            {
                pos += 2; // index
                string name = Bin.Ascii(b, pos, 32);
                pos += 32;
                pos += 1; // full percent
                pos += 1; // time zone

                int address = Bin.U32(b, pos);
                pos += 4;

                login.Servers.Add((i, name, address));
            }
        }

        private static void CharacterList(LoginAnswer login, byte[] b)
        {
            login.Characters.Clear();
            login.CharacterListReceived = true;

            int slots = Bin.U8(b, VariableStart);
            int pos = VariableStart + 1;

            for (int i = 0; i < slots && pos + 60 <= b.Length; ++i)
            {
                string name = Bin.Ascii(b, pos, 30);
                pos += 60;

                if (name.Length > 0)
                {
                    login.Characters.Add((name, i));
                }
            }
        }

        private static void Status(WorldState world, byte[] b)
        {
            int serial = Bin.U32(b, VariableStart);
            MobileState m = GetMobile(world, serial);

            m.Name = Bin.Ascii(b, VariableStart + 4, 30);

            // serial 4, name 30, then hits, hitsMax. Hits sit at 37, not 39: an
            // earlier read had them swapped, which showed as 4865 of 32550.
            if (b.Length >= VariableStart + 38)
            {
                m.Hits = Bin.U16(b, VariableStart + 34);
                m.HitsMax = Bin.U16(b, VariableStart + 36);
            }

            if (serial == world.PlayerSerial)
            {
                world.Hits = m.Hits;
                world.HitsMax = m.HitsMax;

                if (world.PlayerName.Length == 0)
                {
                    world.PlayerName = m.Name;
                }
            }
        }

        /// <summary>0x2D, 17 bytes: serial, then hitsMax, hits, manaMax, mana, stamMax, stam.</summary>
        private static void Attributes(WorldState world, byte[] b)
        {
            int serial = Bin.U32(b, 1);
            MobileState m = GetMobile(world, serial);

            m.HitsMax = Bin.U16(b, 5);
            m.Hits = Bin.U16(b, 7);
            m.ManaMax = Bin.U16(b, 9);
            m.Mana = Bin.U16(b, 11);
            m.StamMax = Bin.U16(b, 13);
            m.Stam = Bin.U16(b, 15);

            if (serial == world.PlayerSerial)
            {
                world.Hits = m.Hits;
                world.HitsMax = m.HitsMax;
            }
        }

        /// <summary>0xA2, 9 bytes: serial, manaMax, mana.</summary>
        private static void ManaUpdate(WorldState world, byte[] b)
        {
            MobileState m = GetMobile(world, Bin.U32(b, 1));

            m.ManaMax = Bin.U16(b, 5);
            m.Mana = Bin.U16(b, 7);
        }

        /// <summary>0xA3, 9 bytes: serial, stamMax, stam.</summary>
        private static void StamUpdate(WorldState world, byte[] b)
        {
            MobileState m = GetMobile(world, Bin.U32(b, 1));

            m.StamMax = Bin.U16(b, 5);
            m.Stam = Bin.U16(b, 7);
        }

        /// <summary>
        ///     0x16 and 0x17, 12 bytes: id, length (2), serial (4), two shorts,
        ///     then one byte. The first short is 1; the second is 1 for poison and
        ///     2 for the yellow bar. As <c>HealthbarPoisonEC</c> and
        ///     <c>HealthbarYellowEC</c> write them in
        ///     <c>Server/Network/Packets.cs</c>.
        /// </summary>
        private static void Healthbar(WorldState world, byte[] b)
        {
            MobileState m = GetMobile(world, Bin.U32(b, VariableStart));
            int kind = Bin.U16(b, VariableStart + 6);
            int value = Bin.U8(b, VariableStart + 8);

            if (kind == 2)
            {
                m.YellowHealthbar = value != 0;
            }
            else if (kind == 1)
            {
                m.Poison = value;
            }
        }

        private static void AsciiMessage(WorldState world, byte[] b)
        {
            int pos = VariableStart + 11;

            world.Journal.Add(new JournalEntry
            {
                Serial = Bin.U32(b, VariableStart),
                MessageType = Bin.U8(b, VariableStart + 6),
                Name = Bin.Ascii(b, VariableStart + 11, 30),
                Text = Bin.AsciiNull(b, ref pos)
            });
        }

        private static void UnicodeMessage(WorldState world, byte[] b)
        {
            int pos = VariableStart + 45;

            world.Journal.Add(new JournalEntry
            {
                Serial = Bin.U32(b, VariableStart),
                MessageType = Bin.U8(b, VariableStart + 6),
                Name = Bin.Ascii(b, VariableStart + 15, 30),
                Text = Bin.BigUniNull(b, ref pos)
            });
        }

        private static void LocalizedMessage(WorldState world, byte[] b)
        {
            int pos = VariableStart + 45;

            world.Journal.Add(new JournalEntry
            {
                Serial = Bin.U32(b, VariableStart),
                MessageType = Bin.U8(b, VariableStart + 6),
                Cliloc = Bin.U32(b, VariableStart + 11),
                Name = Bin.Ascii(b, VariableStart + 15, 30),
                Text = Bin.LittleUniNull(b, ref pos)
            });
        }

        private static void MobileUpdate(WorldState world, byte[] b)
        {
            int serial = Bin.U32(b, 1);
            MobileState m = GetMobile(world, serial);

            m.Body = Bin.U16(b, 5);
            m.Hue = Bin.U16(b, 8);
            m.Flags = Bin.U8(b, 10);
            m.X = Bin.U16(b, 11);
            m.Y = Bin.U16(b, 13);
            m.Direction = Bin.U8(b, 17);
            m.Z = Bin.I8(b, 18);

            if (serial == world.PlayerSerial)
            {
                world.X = m.X;
                world.Y = m.Y;
                world.Z = m.Z;
                world.Direction = m.Direction;
            }
        }

        private static void MobileMoving(WorldState world, byte[] b)
        {
            int serial = Bin.U32(b, 1);
            MobileState m = GetMobile(world, serial);

            m.Body = Bin.U16(b, 5);
            m.X = Bin.U16(b, 7);
            m.Y = Bin.U16(b, 9);
            m.Z = Bin.I8(b, 11);
            m.Direction = Bin.U8(b, 12);
            m.Hue = Bin.U16(b, 13);
            m.Flags = Bin.U8(b, 15);
            m.Notoriety = Bin.U8(b, 16);

            if (serial == world.PlayerSerial)
            {
                world.X = m.X;
                world.Y = m.Y;
                world.Z = m.Z;
                world.Direction = m.Direction;
            }
        }

        private static void MobileIncoming(WorldState world, byte[] b)
        {
            int serial = Bin.U32(b, VariableStart);
            MobileState m = GetMobile(world, serial);

            m.Body = Bin.U16(b, VariableStart + 4);
            m.X = Bin.U16(b, VariableStart + 6);
            m.Y = Bin.U16(b, VariableStart + 8);
            m.Z = Bin.I8(b, VariableStart + 10);
            m.Direction = Bin.U8(b, VariableStart + 11);
            m.Hue = Bin.U16(b, VariableStart + 12);
            m.Flags = Bin.U8(b, VariableStart + 14);
            m.Notoriety = Bin.U8(b, VariableStart + 15);

            m.Equipment.Clear();
            m.EquipmentSerial.Clear();

            // Notoriety is the last byte of the 16 before the worn items:
            // serial at 3, body 7, x 9, y 11, z 13, direction 14, hue 15,
            // flags 17, notoriety 18, so the first item starts at 19.
            int pos = VariableStart + 16;

            while (pos + 9 <= b.Length)
            {
                int itemSerial = Bin.U32(b, pos);
                int itemId = Bin.U16(b, pos + 4);
                int layer = Bin.U8(b, pos + 6);
                int hue = Bin.U16(b, pos + 7);

                m.Equipment[layer] = (itemId, hue);
                m.EquipmentSerial[layer] = itemSerial;
                pos += 9;
            }
        }

        private static void WorldItem(WorldState world, byte[] b)
        {
            int pos = 3; // id, ushort 0x0001
            int kind = Bin.U8(b, pos);
            pos += 1;

            int serial = Bin.U32(b, pos);
            pos += 4;

            int itemId = Bin.U16(b, pos);
            pos += 2 + 1;

            int amount = Bin.U16(b, pos);
            pos += 4;

            var item = new ItemState
            {
                Serial = serial,
                ItemId = itemId,
                Amount = amount,
                X = Bin.U16(b, pos),
                Y = Bin.U16(b, pos + 2),
                Z = Bin.I8(b, pos + 4)
            };

            pos += 5;
            pos += 1; // light
            item.Hue = Bin.U16(b, pos);
            pos += 2;
            pos += 1; // flags
            pos += 2;

            item.Parent = 0;

            if (kind == 2)
            {
                item.ItemId &= 0x3FFF;
            }

            world.Items[serial] = item;
        }

        /// <summary>
        ///     0x3C: id, length (2), container serial (4), item count (2), then one
        ///     20-byte entry per item. The entries are serial (4), graphic (2), one
        ///     signed byte, amount (2), x (2), y (2), grid (1), container serial (4),
        ///     hue (2), as `ContainerContent` writes them in
        ///     `Server/Network/Packets.cs:970`.
        /// </summary>
        /// <summary>
        ///     0xD6: id, length (2), version (2), serial (4), two bytes, hash (4), then
        ///     one entry per line: cliloc (4), byte count (2), UTF-16 text, ended by a
        ///     zero cliloc, as `ObjectPropertyListPacket` writes it
        ///     (`Server/ObjectPropertyList.cs:26`).
        /// </summary>
        private static void PropertyList(WorldState world, byte[] b)
        {
            if (b.Length < 15)
            {
                return;
            }

            int serial = Bin.U32(b, 5);
            var lines = new List<string>();
            int pos = 15;

            while (pos + 6 <= b.Length)
            {
                int cliloc = Bin.U32(b, pos);

                if (cliloc == 0)
                {
                    break;
                }

                int bytes = Bin.U16(b, pos + 4);

                if (pos + 6 + bytes > b.Length)
                {
                    break;
                }

                string text = System.Text.Encoding.Unicode.GetString(b, pos + 6, bytes);

                lines.Add(string.IsNullOrEmpty(text) ? $"cliloc {cliloc}" : $"{text} (cliloc {cliloc})");

                pos += 6 + bytes;
            }

            world.Properties[serial] = lines;
            world.LastPropertySerial = serial;
            ++world.PropertyListCount;
        }

        /// <summary>
        ///     0xBF: id, length (2), subcommand (2). Subcommand 0x08 is the map
        ///     change, with one map id byte at offset 5, as `MapChange` writes it
        ///     (`Server/Network/Packets.cs:1539`). Subcommand 0x14 is the context
        ///     menu: a second short, the target serial, then a byte count and one
        ///     8-byte line per entry: cliloc (4), index (2), flags (2), as
        ///     `DisplayContextMenu` writes it (`Server/Network/Packets.cs:340`).
        ///     Other subcommands are left alone.
        /// </summary>
        private static void Extended(WorldState world, byte[] b)
        {
            if (b.Length < 5)
            {
                return;
            }

            int subcommand = Bin.U16(b, 3);

            if (subcommand == 0x08)
            {
                if (b.Length >= 6)
                {
                    world.MapId = Bin.U8(b, 5);
                }

                return;
            }

            if (subcommand != 0x14 || b.Length < 12)
            {
                return;
            }

            var menu = new ContextMenuState { Serial = Bin.U32(b, 7) };
            int count = Bin.U8(b, 11);
            int pos = 12;

            for (int i = 0; i < count && pos + 8 <= b.Length; ++i)
            {
                menu.Entries.Add(new ContextMenuEntry
                {
                    Cliloc = Bin.U32(b, pos),
                    Index = Bin.U16(b, pos + 4),
                    Flags = Bin.U16(b, pos + 6)
                });

                pos += 8;
            }

            world.ContextMenu = menu;
        }

        /// <summary>
        /// 0x3C is a 2-byte length, then a 2-byte count, then 20-byte entries:
        /// 5 + 20 * count is the packet length (Packets.cs ContainerContent).
        /// </summary>
        private static void ContainerContent(WorldState world, byte[] b)
        {
            int count = Bin.U16(b, 3);

            for (int i = 0; i < count; ++i)
            {
                ContainerItem(world, b, 5 + (i * 20));
            }
        }

        private static void ContainerItem(WorldState world, byte[] b, int pos)
        {
            if (pos + 20 > b.Length)
            {
                return;
            }

            int serial = Bin.U32(b, pos);

            world.Items[serial] = new ItemState
            {
                Serial = serial,
                ItemId = Bin.U16(b, pos + 4),
                Amount = Bin.U16(b, pos + 7),
                X = Bin.U16(b, pos + 9),
                Y = Bin.U16(b, pos + 11),
                Grid = Bin.U8(b, pos + 13),
                Parent = Bin.U32(b, pos + 14),
                Hue = Bin.U16(b, pos + 18)
            };
        }

        private static void VendorBuyList(WorldState world, byte[] b)
        {
            ++world.VendorBuyListCount;
            world.VendorBuyPackSerial = Bin.U32(b, VariableStart);
            world.VendorBuy.Clear();

            int lines = Bin.U8(b, VariableStart + 4);
            int pos = VariableStart + 5;

            for (int i = 0; i < lines && pos + 5 <= b.Length; ++i)
            {
                int price = Bin.U32(b, pos);
                int chars = Bin.U8(b, pos + 4);
                pos += 5;

                string name = Bin.Ascii(b, pos, chars);
                pos += chars;

                world.VendorBuy.Add(new VendorLine { Price = price, Name = name });
            }
        }

        private static void VendorSellList(WorldState world, byte[] b)
        {
            ++world.VendorSellListCount;
            world.OpenVendorSerial = Bin.U32(b, VariableStart);
            world.VendorSell.Clear();

            int lines = Bin.U16(b, VariableStart + 4);
            int pos = VariableStart + 6;

            for (int i = 0; i < lines && pos + 14 <= b.Length; ++i)
            {
                int serial = Bin.U32(b, pos);
                int itemId = Bin.U16(b, pos + 4);
                int hue = Bin.U16(b, pos + 6);
                int amount = Bin.U16(b, pos + 8);
                int price = Bin.U16(b, pos + 10);
                int chars = Bin.U16(b, pos + 12);
                pos += 14;

                string name = Bin.Ascii(b, pos, chars);
                pos += chars;

                world.VendorSell.Add(new VendorLine
                {
                    Serial = serial,
                    ItemId = itemId,
                    Hue = hue,
                    Amount = amount,
                    Price = price,
                    Name = name
                });
            }
        }

        private static void Hits(WorldState world, byte[] b)
        {
            int serial = Bin.U32(b, 1);
            MobileState m = GetMobile(world, serial);

            m.HitsMax = Bin.U16(b, 5);
            m.Hits = Bin.U16(b, 7);

            if (serial == world.PlayerSerial)
            {
                world.Hits = m.Hits;
                world.HitsMax = m.HitsMax;
            }
        }

        private static void Sound(WorldState world, byte[] b)
        {
            var sound = new SoundState
            {
                SoundId = Bin.U16(b, 2),
                X = Bin.I16(b, 6),
                Y = Bin.I16(b, 8),
                Z = Bin.I16(b, 10)
            };

            world.LastSound = sound;
            world.Sounds.Add(sound);
        }

        private static void Effect(WorldState world, byte[] b, bool hued)
        {
            var effect = new EffectState
            {
                PacketId = b[0],
                Type = Bin.U8(b, 1),
                FromSerial = Bin.U32(b, 2),
                ToSerial = Bin.U32(b, 6),
                EffectId = Bin.U16(b, 10),
                X = Bin.I16(b, 12),
                Y = Bin.I16(b, 14),
                Z = Bin.I8(b, 16),
                ToX = Bin.I16(b, 17),
                ToY = Bin.I16(b, 19),
                ToZ = Bin.I8(b, 21),
                Speed = Bin.U8(b, 22),
                Duration = Bin.U8(b, 23),
                Hue = hued ? Bin.U32(b, 28) : 0,
                RenderMode = hued ? Bin.U32(b, 32) : 0
            };

            world.LastEffect = effect;
            world.Effects.Add(effect);
        }

        private static void ParticleEffect(WorldState world, byte[] b)
        {
            var effect = new EffectState
            {
                PacketId = b[0],
                Type = Bin.U8(b, 1),
                FromSerial = Bin.U32(b, 2),
                ToSerial = Bin.U32(b, 6),
                EffectId = Bin.U16(b, 10),
                X = Bin.I16(b, 12),
                Y = Bin.I16(b, 14),
                Z = Bin.I8(b, 16),
                ToX = Bin.I16(b, 17),
                ToY = Bin.I16(b, 19),
                ToZ = Bin.I8(b, 21),
                Speed = Bin.U8(b, 22),
                Duration = Bin.U8(b, 23),
                Hue = Bin.U32(b, 28),
                RenderMode = Bin.U32(b, 32)
            };

            world.LastEffect = effect;
            world.Effects.Add(effect);
        }

        /// <summary>
        ///     0xB0 plain gump: 19-byte header, then the layout, then the line
        ///     table. Every read is bounded so a truncated or malformed packet
        ///     yields what fits instead of reading past the buffer. This shard
        ///     sends the packed 0xDD gump; this path is kept for compatibility.
        /// </summary>
        private static void PlainGump(WorldState world, byte[] b)
        {
            if (b.Length < 19)
            {
                return;
            }

            int layoutLength = Bin.U16(b, 17);
            int layoutBytes = Math.Max(0, Math.Min(layoutLength, b.Length - 19));
            string layout = Encoding.ASCII.GetString(b, 19, layoutBytes);
            int end = layout.IndexOf('\0');

            if (end >= 0)
            {
                layout = layout.Substring(0, end);
            }

            var gump = new GumpState
            {
                Serial = Bin.U32(b, 1),
                TypeId = Bin.U32(b, 5),
                X = Bin.U32(b, 9),
                Y = Bin.U32(b, 13),
                Layout = layout
            };

            long pos = 19L + layoutLength;

            if (pos + 2 <= b.Length)
            {
                int lines = Bin.U16(b, (int)pos);
                pos += 2;

                for (int i = 0; i < lines && pos + 2 <= b.Length; ++i)
                {
                    int chars = Bin.U16(b, (int)pos);
                    pos += 2;

                    int cursor = (int)pos;

                    if (pos + ((long)chars * 2) > b.Length)
                    {
                        // Truncated line: keep what fits and stop.
                        gump.Strings.Add(Bin.BigUniFixed(b, ref cursor, chars));

                        break;
                    }

                    gump.Strings.Add(Bin.BigUniFixed(b, ref cursor, chars));
                    pos += (long)chars * 2;
                }
            }

            Finish(world, gump);
        }

        private static void PackedGump(WorldState world, byte[] b)
        {
            var gump = new GumpState
            {
                Serial = Bin.U32(b, VariableStart),
                TypeId = Bin.U32(b, VariableStart + 4),
                X = Bin.U32(b, VariableStart + 8),
                Y = Bin.U32(b, VariableStart + 12)
            };

            int pos = VariableStart + 16;

            byte[] layout = Unpack(b, ref pos);

            if (layout != null)
            {
                int end = Array.IndexOf(layout, (byte)0);
                gump.Layout = Encoding.UTF8.GetString(layout, 0, end < 0 ? layout.Length : end);
            }

            if (pos + 4 <= b.Length)
            {
                int strings = Bin.U32(b, pos);
                pos += 4;

                byte[] table = Unpack(b, ref pos);

                if (table != null)
                {
                    int cursor = 0;

                    for (int i = 0; i < strings && cursor + 2 <= table.Length; ++i)
                    {
                        int chars = Bin.U16(table, cursor);
                        cursor += 2;
                        gump.Strings.Add(Bin.BigUniFixed(table, ref cursor, chars));
                    }
                }
            }

            Finish(world, gump);
        }

        private static byte[] Unpack(byte[] b, ref int pos)
        {
            if (pos + 8 > b.Length)
            {
                return null;
            }

            int blockSize = Bin.U32(b, pos) & 0x00FFFFFF;
            int inflated = Bin.U32(b, pos + 4);
            int packed = blockSize - 4;

            if (packed < 0 || pos + 4 + blockSize > b.Length || inflated <= 0 || inflated > 0x100000)
            {
                return null;
            }

            var source = new byte[packed];
            Array.Copy(b, pos + 8, source, 0, packed);

            var dest = new byte[inflated];
            int length = inflated;

            Compression.Unpack(dest, ref length, source, source.Length);

            pos += 4 + blockSize;

            if (length <= 0)
            {
                return null;
            }

            if (length != dest.Length)
            {
                Array.Resize(ref dest, length);
            }

            return dest;
        }

        private static void Finish(WorldState world, GumpState gump)
        {
            ParseEntries(gump);
            world.LatestGump = gump;
        }

        /// <summary>
        ///     Reads button, switch and text-entry ids out of the layout text. A
        ///     <c>button</c> or <c>buttontileart</c> block carries its button id at
        ///     token 7, after x, y, normal id, pressed id, type and param. A switch
        ///     uses its last token, and a text entry uses token 6.
        /// </summary>
        public static void ParseEntries(GumpState gump)
        {
            string layout = gump.Layout ?? "";
            int i = 0;

            while (i < layout.Length)
            {
                int open = layout.IndexOf('{', i);

                if (open < 0)
                {
                    break;
                }

                int close = layout.IndexOf('}', open + 1);

                if (close < 0)
                {
                    break;
                }

                string[] tokens = layout.Substring(open + 1, close - open - 1)
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries);

                i = close + 1;

                if (tokens.Length < 2)
                {
                    continue;
                }

                switch (tokens[0])
                {
                    case "button":
                    case "buttontileart":
                        // A buttontileart block carries item, hue, width and height
                        // after the button id, so its last token is not the id.
                        if (tokens.Length > 7 && int.TryParse(tokens[7], out int buttonId))
                        {
                            gump.Buttons.Add(new GumpButton { ButtonId = buttonId, X = ToInt(tokens, 1), Y = ToInt(tokens, 2) });
                        }

                        break;
                    case "switch":
                        gump.Buttons.Add(new GumpButton
                        {
                            IsSwitch = true,
                            ButtonId = ToInt(tokens, tokens.Length - 1),
                            X = ToInt(tokens, 1),
                            Y = ToInt(tokens, 2)
                        });

                        break;
                    case "textentry":
                    case "textentrylimited":
                        gump.TextEntries.Add(new GumpTextEntry
                        {
                            Id = ToInt(tokens, 6),
                            InitialText = tokens.Length > 7 ? tokens[7] : ""
                        });

                        break;
                }
            }
        }

        private static int ToInt(string[] tokens, int index) =>
            index >= 0 && index < tokens.Length && int.TryParse(tokens[index], out int value) ? value : 0;

        private static MobileState GetMobile(WorldState world, int serial)
        {
            if (!world.Mobiles.TryGetValue(serial, out MobileState m))
            {
                m = new MobileState { Serial = serial };
                world.Mobiles[serial] = m;
            }

            return m;
        }
    }
}
