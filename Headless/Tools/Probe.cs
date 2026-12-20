// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

using NexusUO.Headless.Transport;
using NexusUO.Headless.World;

namespace NexusUO.Headless.Tools
{
    /// <summary>
    ///     Logs in, reads for a few seconds, and prints what the shard's stream says
    ///     about the character and its surroundings. This is the answer to "what does
    ///     a client actually see here", written from packet fields and not from the
    ///     shard's own state, so it can disagree with the server and that is the point.
    /// </summary>
    public static class Probe
    {
        public static int Run(SessionOptions options, int seconds, int useSerial, string say, string walk, int menuSerial, int tooltipSerial, bool war, bool pack, bool allItems, bool sell, TextWriter output)
        {
            using var session = new Session(options);

            session.Connect();
            session.Enter();

            WorldState world = session.World;

            if (!string.IsNullOrEmpty(walk))
            {
                int[] steps = walk.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(part => int.Parse(part.Trim()))
                    .ToArray();

                int walked = session.Walk(steps);
                string stopped = session.LastWalkStoppedStep > 0
                    ? $" (stopped at step {session.LastWalkStoppedStep}: {session.LastWalkStopReason})"
                    : "";

                output.WriteLine($"walked {walked} of {steps.Length} steps to {world.X},{world.Y}{stopped}");
            }

            if (!string.IsNullOrEmpty(say))
            {
                output.WriteLine($"saying \"{say}\"");
                session.Say(say);

                var spoken = Stopwatch.StartNew();

                while (spoken.Elapsed < TimeSpan.FromSeconds(3) &&
                       world.OpenVendorSerial == 0 &&
                       world.VendorBuy.Count == 0 &&
                       world.VendorSell.Count == 0 &&
                       world.LatestGump == null)
                {
                    session.Pump();
                    Thread.Sleep(20);
                }
            }

            if (menuSerial != 0)
            {
                output.WriteLine($"menu 0x{menuSerial:X8}");
                ContextMenuState menu = session.RequestMenu(menuSerial);

                if (menu == null)
                {
                    output.WriteLine("  no menu arrived");
                }
                else
                {
                    foreach (ContextMenuEntry entry in menu.Entries)
                    {
                        output.WriteLine($"  {entry}");
                    }

                    if (sell)
                    {
                        if (menu.SellIndex >= 0)
                        {
                            output.WriteLine($"  clicking Sell, entry {menu.SellIndex}");
                            session.ClickMenu(menuSerial, menu.SellIndex);
                        }
                        else
                        {
                            output.WriteLine("  no Sell line in the menu");
                        }
                    }
                    else if (menu.BuyIndex >= 0)
                    {
                        output.WriteLine($"  clicking Buy, entry {menu.BuyIndex}");
                        session.ClickMenu(menuSerial, menu.BuyIndex);
                    }
                }
            }

            if (tooltipSerial != 0)
            {
                output.WriteLine($"tooltip 0x{tooltipSerial:X8}");
                List<string> lines = session.RequestTooltip(tooltipSerial);

                if (lines.Count == 0)
                {
                    output.WriteLine("  no tooltip arrived");
                }

                foreach (string entry in lines)
                {
                    output.WriteLine($"  {entry}");
                }
            }

            if (war)
            {
                output.WriteLine("war mode on");
                session.WarMode(true);
            }

            if (pack)
            {
                MobileState owner = world.Mobiles.TryGetValue(world.PlayerSerial, out MobileState packOwner) ? packOwner : null;
                int backpack = owner == null ? 0 : owner.BackpackSerial;

                if (backpack == 0)
                {
                    output.WriteLine("no backpack serial: the shard sent no item on layer 21");
                }
                else
                {
                    output.WriteLine($"using backpack 0x{backpack:X8}");
                    session.Use(backpack);

                    // The contents arrive as 0x3C, one entry per item, parented
                    // to the pack.
                    var opened = Stopwatch.StartNew();

                    while (opened.Elapsed < TimeSpan.FromSeconds(4) &&
                           !world.Items.Values.Any(i => i.Parent == backpack))
                    {
                        session.Pump();
                        Thread.Sleep(20);
                    }
                }
            }

            if (useSerial != 0)
            {
                output.WriteLine($"using 0x{useSerial:X8}");
                session.Use(useSerial);

                var opened = Stopwatch.StartNew();

                while (opened.Elapsed < TimeSpan.FromSeconds(4) &&
                       world.OpenVendorSerial == 0 &&
                       world.LatestGump == null &&
                       world.VendorBuy.Count == 0)
                {
                    session.Pump();
                    Thread.Sleep(20);
                }
            }

            var clock = Stopwatch.StartNew();

            while (clock.Elapsed < TimeSpan.FromSeconds(seconds) && session.Connection.Connected)
            {
                session.Pump();
                Thread.Sleep(20);
            }

            output.WriteLine($"read {session.Connection.PacketsReceived} packets in {clock.Elapsed.TotalSeconds:F1} s");

            output.WriteLine();
            output.WriteLine("me");
            output.WriteLine($"  name      {world.PlayerName}");
            output.WriteLine($"  serial    0x{world.PlayerSerial:X8}");
            output.WriteLine($"  map       {world.MapId}");
            output.WriteLine($"  position  {world.X},{world.Y},{world.Z} facing {world.Direction}");
            MobileState me = world.Mobiles.TryGetValue(world.PlayerSerial, out MobileState self) ? self : null;

            output.WriteLine($"  hits      {world.Hits}/{world.HitsMax}{(world.Dead ? " (dead)" : "")}");

            if (me != null)
            {
                output.WriteLine($"  mana      {me.Mana}/{me.ManaMax}");
                output.WriteLine($"  stam      {me.Stam}/{me.StamMax}");
                output.WriteLine($"  body     0x{me.Body:X} hue {me.Hue} notoriety {me.Notoriety} equipment {me.Equipment.Count}");

                foreach (KeyValuePair<int, (int ItemId, int Hue)> layer in me.Equipment.OrderBy(p => p.Key))
                {
                    int worn = me.EquipmentSerial.TryGetValue(layer.Key, out int wornSerial) ? wornSerial : 0;

                    output.WriteLine($"    layer {layer.Key,2} 0x{worn:X8} graphic 0x{layer.Value.ItemId & 0x3FFF:X4} hue {layer.Value.Hue}");
                }
            }

            foreach (int interesting in new[] { 0x11, 0x2D, 0xA1, 0xA2, 0xA3 })
            {
                var last = world.Packets.LastOrDefault(p => p.Id == interesting);

                if (last != null)
                {
                    output.WriteLine($"  raw 0x{interesting:X2}: {UnknownPacketException.HexPreview(last.Data, 0, last.Data.Length)}");
                }
            }

            output.WriteLine();
            output.WriteLine($"mobiles in the update range ({world.Mobiles.Count})");

            foreach (MobileState m in world.Mobiles.Values
                         .OrderBy(m => Distance(world, m.X, m.Y))
                         .Take(15))
            {
                int range = Distance(world, m.X, m.Y);
                string kind = m.IsPlayer ? "player" : "mobile";

                output.WriteLine(
                    $"  {range,3} 0x{m.Serial:X8} {(string.IsNullOrEmpty(m.Name) ? "(unnamed)" : m.Name),-24} body 0x{m.Body:X} {kind} at {m.X},{m.Y},{m.Z}");
            }

            output.WriteLine();
            output.WriteLine($"items in the update range ({world.Items.Count})");

            // The nearest twelve, or every item with --all: a barrel stands on an
            // unknown tile, and a list cut at twelve can hide the one that matters.
            int listed = allItems ? world.Items.Count : 12;

            foreach (ItemState item in world.Items.Values
                         .OrderBy(i => Distance(world, i.X, i.Y))
                         .Take(listed))
            {
                output.WriteLine(
                    $"  {Distance(world, item.X, item.Y),3} 0x{item.Serial:X8} graphic 0x{item.ItemId & 0x3FFF:X} hue {item.Hue} amount {item.Amount} at {item.X},{item.Y} parent 0x{item.Parent:X8}");
            }

            var carried = world.Items.Values.Where(i => i.Parent != 0).ToList();

            if (carried.Count > 0)
            {
                output.WriteLine();
                output.WriteLine($"items inside containers ({carried.Count})");

                foreach (ItemState item in carried.Take(allItems ? carried.Count : 12))
                {
                    output.WriteLine($"  0x{item.Serial:X8} graphic 0x{item.ItemId & 0x3FFF:X} hue {item.Hue} amount {item.Amount} in 0x{item.Parent:X8}");
                }
            }

            if (world.Properties.Count > 0)
            {
                output.WriteLine();
                output.WriteLine("tooltips");

                foreach (KeyValuePair<int, List<string>> pair in world.Properties.Take(6))
                {
                    output.WriteLine($"  0x{pair.Key:X8}: {(pair.Value.Count == 0 ? "(empty)" : string.Join(" | ", pair.Value))}");
                }
            }

            output.WriteLine();
            output.WriteLine("journal");

            if (world.Journal.Count == 0)
            {
                output.WriteLine("  (nothing)");
            }

            foreach (JournalEntry entry in world.Journal.TakeLast(10))
            {
                output.WriteLine($"  {entry}");
            }

            if (world.ContextMenu != null)
            {
                output.WriteLine();
                output.WriteLine($"context menu 0x{world.ContextMenu.Serial:X8}: {world.ContextMenu.Entries.Count} entries, buy at {world.ContextMenu.BuyIndex}, sell at {world.ContextMenu.SellIndex}");

                foreach (ContextMenuEntry entry in world.ContextMenu.Entries.Take(10))
                {
                    output.WriteLine($"  {entry}");
                }
            }

            if (world.OpenVendorSerial != 0)
            {
                output.WriteLine();
                output.WriteLine($"vendor window 0x{world.OpenVendorSerial:X8}: {world.VendorBuy.Count} for sale, {world.VendorSell.Count} wanted");

                foreach (VendorLine offer in world.VendorBuy.Take(10))
                {
                    output.WriteLine($"  buy  {offer}");
                }

                foreach (VendorLine wanted in world.VendorSell.Take(10))
                {
                    output.WriteLine($"  sell {wanted}");
                }
            }

            GumpState gump = world.LatestGump;

            if (gump != null)
            {
                output.WriteLine();
                output.WriteLine($"window 0x{gump.TypeId:X} (0x{gump.Serial:X8}) at {gump.X},{gump.Y}, {gump.Buttons.Count} buttons, {gump.Strings.Count} strings");
                output.WriteLine($"  text: {Excerpt(gump.Layout, 160)}");

                foreach (string entry in gump.Strings.Take(40))
                {
                    output.WriteLine($"  string: {entry}");
                }

                foreach (GumpButton button in gump.Buttons.Take(12))
                {
                    output.WriteLine($"  button {button.ButtonId} at {button.X},{button.Y}{(button.IsSwitch ? " (switch)" : "")}");
                }
            }

            if (world.LastEffect != null)
            {
                output.WriteLine($"last effect: {world.LastEffect}");
            }

            if (world.LastSound != null)
            {
                output.WriteLine($"last sound:  {world.LastSound}");
            }

            output.WriteLine();
            output.WriteLine("packet ids read");

            var counts = new SortedDictionary<int, int>();

            foreach ((int id, int _) in session.Connection.ReceivedFrames)
            {
                counts[id] = counts.TryGetValue(id, out int count) ? count + 1 : 1;
            }

            var line = new List<string>();

            foreach (KeyValuePair<int, int> pair in counts.OrderByDescending(p => p.Value))
            {
                line.Add($"0x{pair.Key:X2} x{pair.Value}");
            }

            output.WriteLine("  " + string.Join(", ", line));

            return session.Connection.Connected ? 0 : 1;
        }

        /// <summary>UO range: the larger of the two axis distances.</summary>
        private static int Distance(WorldState world, int x, int y) =>
            Math.Max(Math.Abs(x - world.X), Math.Abs(y - world.Y));

        private static string Excerpt(string text, int length)
        {
            text = (text ?? "").Replace('\n', ' ').Replace('\t', ' ').Trim();

            return text.Length <= length ? text : text[..length] + "...";
        }
    }
}
