// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Text;

namespace NexusUO.Headless.World
{
    public sealed class PacketRecord
    {
        public DateTime At { get; init; } = DateTime.UtcNow;

        public int Id { get; init; }

        public byte[] Data { get; init; }

        public override string ToString() => $"0x{Id:X2} ({Data.Length} bytes)";
    }

    public sealed class MobileState
    {
        public int Serial { get; set; }

        public int Body { get; set; }

        public int Hue { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public int Z { get; set; }

        public int Direction { get; set; }

        public int Notoriety { get; set; }

        public int Flags { get; set; }

        public bool YellowHealthbar { get; set; }

        public int Poison { get; set; }

        public string Name { get; set; } = "";

        public bool IsPlayer { get; set; }

        public int Hits { get; set; }

                public int HitsMax { get; set; }

        public int Mana { get; set; }

        public int ManaMax { get; set; }

        public int Stam { get; set; }

        public int StamMax { get; set; }

        public Dictionary<int, (int ItemId, int Hue)> Equipment { get; } = new Dictionary<int, (int, int)>();

        /// <summary>The item worn on each layer, with its serial, so the client can use it.</summary>
        public Dictionary<int, int> EquipmentSerial { get; } = new Dictionary<int, int>();

        /// <summary>The backpack is layer 21. Zero when the shard put no item there.</summary>
        public int BackpackSerial => EquipmentSerial.TryGetValue(21, out int serial) ? serial : 0;

        public override string ToString() =>
            $"{(string.IsNullOrEmpty(Name) ? "mobile" : Name)} 0x{Serial:X8} body 0x{Body:X} at {X},{Y},{Z}";
    }

    public sealed class ItemState
    {
        public int Serial { get; set; }

        public int ItemId { get; set; }

        public int Hue { get; set; }

        public int Amount { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public int Z { get; set; }

        public int Parent { get; set; }

        public int Grid { get; set; }

        public bool OnGround => Parent == 0;

        public override string ToString() =>
            $"item 0x{ItemId:X} 0x{Serial:X8} amount {Amount} at {X},{Y} parent 0x{Parent:X8}";
    }

    public sealed class JournalEntry
    {
        public DateTime At { get; init; } = DateTime.UtcNow;

        public int Serial { get; init; }

        public string Name { get; init; } = "";

        public string Text { get; init; } = "";

        public int Cliloc { get; init; }

        public int Hue { get; init; }

        public int MessageType { get; init; }

        public override string ToString() =>
            string.IsNullOrEmpty(Name) ? Text : $"{Name}: {Text}";
    }

    public sealed class GumpButton
    {
        public int Id { get; set; }

        public int ButtonId { get; set; }

        public bool IsSwitch { get; set; }

        public int X { get; set; }

        public int Y { get; set; }
    }

    public sealed class GumpTextEntry
    {
        public int Id { get; set; }

        public string Entry { get; set; } = "";

        public string InitialText { get; set; } = "";
    }

    public sealed class GumpState
    {
        public int Serial { get; set; }

        public int TypeId { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public string Layout { get; set; } = "";

        public List<string> Strings { get; } = new List<string>();

        public List<GumpButton> Buttons { get; } = new List<GumpButton>();

        public List<GumpTextEntry> TextEntries { get; } = new List<GumpTextEntry>();

        public DateTime At { get; init; } = DateTime.UtcNow;

        /// <summary>Every text the gump would show: layout strings and labels.</summary>
        public string FullText(out string labels)
        {
            var all = new StringBuilder();
            var onlyLabels = new StringBuilder();

            all.Append(Layout);

            foreach (string s in Strings)
            {
                all.Append('\n').Append(s);
                onlyLabels.Append('\n').Append(s);
            }

            foreach (string s in ParseLabels(Layout))
            {
                onlyLabels.Append('\n').Append(s);
            }

            labels = onlyLabels.ToString();

            return all.ToString();
        }

        /// <summary>
        ///     Pulls the human text out of a gump layout: { text } blocks and the
        ///     text after a cropped/label command, which is where button captions and
        ///     prices live.
        /// </summary>
        public static List<string> ParseLabels(string layout)
        {
            var found = new List<string>();
            int i = 0;

            while (i < layout.Length)
            {
                char open = layout[i];

                if (open == '{')
                {
                    int close = layout.IndexOf('}', i + 1);

                    if (close < 0)
                    {
                        break;
                    }

                    string inner = layout.Substring(i + 1, close - i - 1).Trim();

                    if (inner.Length > 0 && !IsNumeric(inner))
                    {
                        found.Add(inner);
                    }

                    i = close + 1;

                    continue;
                }

                ++i;
            }

            return found;
        }

        private static bool IsNumeric(string text)
        {
            foreach (char c in text)
            {
                if (!char.IsDigit(c) && c != ' ' && c != '-')
                {
                    return false;
                }
            }

            return text.Trim().Length > 0;
        }

        public bool HasText(string fragment) =>
            FullText(out _).IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;

        public bool HasButton(int buttonId) => Buttons.Exists(b => b.ButtonId == buttonId);

        public override string ToString() => $"gump {TypeId} (0x{Serial:X8}) {X},{Y}, {Buttons.Count} buttons, {Strings.Count} strings";
    }

    public sealed class EffectState
    {
        public int PacketId { get; init; }

        public int EffectId { get; init; }

        public int Hue { get; init; }

        public int RenderMode { get; init; }

        public int FromSerial { get; init; }

        public int ToSerial { get; init; }

        public int X { get; init; }

        public int Y { get; init; }

        public int Z { get; init; }

        public int ToX { get; init; }

        public int ToY { get; init; }

        public int ToZ { get; init; }

        public int Speed { get; init; }

        public int Duration { get; init; }

        public int Type { get; init; }

        public override string ToString() =>
            $"effect 0x{EffectId:X} at {X},{Y},{Z} hue {Hue} render {RenderMode} duration {Duration} (0x{PacketId:X2})";
    }

    public sealed class SoundState
    {
        public int SoundId { get; init; }

        public int X { get; init; }

        public int Y { get; init; }

        public int Z { get; init; }

        public override string ToString() => $"sound 0x{SoundId:X} at {X},{Y},{Z}";
    }

    public sealed class VendorLine
    {
        public int Serial { get; init; }

        public string Name { get; init; } = "";

        public int Price { get; init; }

        public int Amount { get; init; }

        public int ItemId { get; init; }

        public int Hue { get; init; }

        public override string ToString() => $"{Name} {Price} gp x{Amount} (0x{Serial:X8})";
    }

    /// <summary>One line of a context menu: the cliloc the client shows, the index it
    ///     answers with, and the shard's flags (0x01 means disabled).</summary>
    public sealed class ContextMenuEntry
    {
        public int Index { get; init; }

        public int Cliloc { get; init; }

        public int Flags { get; init; }

        public bool Enabled => (Flags & 0x01) == 0;

        public override string ToString() => $"entry {Index} cliloc {Cliloc} flags 0x{Flags:X}{(Enabled ? "" : " (disabled)")}";
    }

    /// <summary>
    ///     The last context menu the shard sent (0xBF 0x14). A vendor answers to the
    ///     words, and also to the `VendorBuyEntry` this menu carries: cliloc 6103 is
    ///     Buy and 6104 is Sell (`Scripts/Mobiles/NPCs/BaseVendor.cs:2695`).
    /// </summary>
    public sealed class ContextMenuState
    {
        public int Serial { get; init; }

        public List<ContextMenuEntry> Entries { get; } = new List<ContextMenuEntry>();

        /// <summary>
        ///     The index of the Buy line, or -1 when this menu has none. This shard
        ///     sends UI clilocs with 3000000 added, so 6103 arrives as 3006103; both
        ///     forms are accepted.
        /// </summary>
        public int BuyIndex => IndexOf(6103);

        /// <summary>The index of the Sell line, or -1 when this menu has none.</summary>
        public int SellIndex => IndexOf(6104);

        private int IndexOf(int cliloc)
        {
            foreach (ContextMenuEntry entry in Entries)
            {
                if (entry.Cliloc == cliloc || entry.Cliloc == cliloc + 3000000)
                {
                    return entry.Index;
                }
            }

            return -1;
        }
    }

    public sealed class WorldState
    {
        /// <summary>The last context menu the shard sent.</summary>
        public ContextMenuState ContextMenu { get; set; }

        /// <summary>
        ///     The tooltip lines (0xD6) of each serial, newest per serial. This is the
        ///     only place a house sign's `Collapse in: ...` line appears.
        /// </summary>
        public readonly Dictionary<int, List<string>> Properties = new Dictionary<int, List<string>>();

        /// <summary>How many tooltips have arrived, so a watcher can print the new ones.</summary>
        public int PropertyListCount { get; set; }

        /// <summary>The serial of the tooltip that arrived last.</summary>
        public int LastPropertySerial { get; set; }

        /// <summary>The lines of the last vendor window the shard sent.</summary>
        public List<VendorLine> VendorBuy { get; } = new List<VendorLine>();

        public List<VendorLine> VendorSell { get; } = new List<VendorLine>();

        /// <summary>How many vendor buy lists (0x74) have arrived, so a check can wait for a new one.</summary>
        public int VendorBuyListCount { get; set; }

        /// <summary>How many vendor sell lists (0x9E) have arrived, so a check can wait for a new one.</summary>
        public int VendorSellListCount { get; set; }

        /// <summary>How many vendor end packets (0x3B) have arrived, so a trade can wait for the shard to finish.</summary>
        public int VendorEndCount { get; set; }

        /// <summary>The buy pack serial named by the last buy list (0x74); its display items arrive in 0x3C.</summary>
        public int VendorBuyPackSerial { get; set; }

        public int OpenVendorSerial { get; set; }

        /// <summary>The sender and id of the last prompt (0xAB), so a reply matches it.</summary>
        public int PromptSerial { get; set; }

        public int PromptId { get; set; }

        public readonly Dictionary<int, MobileState> Mobiles = new Dictionary<int, MobileState>();

        public readonly Dictionary<int, ItemState> Items = new Dictionary<int, ItemState>();

        public readonly List<JournalEntry> Journal = new List<JournalEntry>();

        public readonly List<PacketRecord> Packets = new List<PacketRecord>();

        public GumpState LatestGump { get; set; }

        public EffectState LastEffect { get; set; }

        public SoundState LastSound { get; set; }

        public int PlayerSerial { get; set; }

        public string PlayerName { get; set; } = "";

        public int X { get; set; }

        public int Y { get; set; }

        public int Z { get; set; }

        public int Direction { get; set; }

        public int MapId { get; set; }

        public int Hits { get; set; }

        public int HitsMax { get; set; }

        public int Gold { get; set; }

        public bool InWorld { get; set; }

        public bool Dead { get; set; }

        public int Light { get; set; }

        public string Season { get; set; } = "";

        public List<(int X, int Y, int Z)> TargetCursor { get; } = new List<(int, int, int)>();

        /// <summary>Recent effects, newest last, for tests that check a burst.</summary>
        public List<EffectState> Effects { get; } = new List<EffectState>();

        public List<SoundState> Sounds { get; } = new List<SoundState>();

        public MobileState Player => Mobiles.TryGetValue(PlayerSerial, out MobileState m) ? m : null;

        public string JournalText(int last = 10)
        {
            var sb = new StringBuilder();
            int start = Math.Max(0, Journal.Count - last);

            for (int i = start; i < Journal.Count; ++i)
            {
                sb.AppendLine(Journal[i].ToString());
            }

            return sb.ToString();
        }

        public IEnumerable<ItemState> GroundItems()
        {
            foreach (ItemState item in Items.Values)
            {
                if (item.OnGround)
                {
                    yield return item;
                }
            }
        }

        public IEnumerable<MobileState> MobilesNear(int x, int y, int range)
        {
            foreach (MobileState m in Mobiles.Values)
            {
                if (Math.Abs(m.X - x) <= range && Math.Abs(m.Y - y) <= range)
                {
                    yield return m;
                }
            }
        }
    }
}
