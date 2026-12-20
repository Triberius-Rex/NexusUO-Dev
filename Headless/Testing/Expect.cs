// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Text;

using NexusUO.Headless.World;

namespace NexusUO.Headless.Testing
{
    public sealed class AssertionFailure : Exception
    {
        public AssertionFailure(string message)
            : base(message)
        {
        }
    }

    /// <summary>
    ///     The facts a scenario states. Each one is a sentence a person could
    ///     repeat, and a failure prints it, so a red run reads like a bug report.
    /// </summary>
    public static class Expect
    {
        public static void True(bool condition, string statement)
        {
            if (!condition)
            {
                throw new AssertionFailure(statement);
            }
        }

        public static void False(bool condition, string statement) => True(!condition, statement);

        public static void Equal<T>(T expected, T actual, string statement)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new AssertionFailure($"{statement} (expected {expected}, got {actual})");
            }
        }

        public static void JournalContains(Session session, string fragment, TimeSpan? timeout = null)
        {
            if (!session.WaitForJournal(fragment, timeout))
            {
                throw new AssertionFailure(
                    $"Expected a message containing \"{fragment}\". Journal was:\n{session.World.JournalText(6)}");
            }
        }

        public static void JournalMissing(Session session, string fragment)
        {
            if (session.World.Journal.Exists(e => e.ToString().IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0))
            {
                throw new AssertionFailure($"Unexpected message containing \"{fragment}\". Journal was:\n{session.World.JournalText(6)}");
            }
        }

        public static void Effect(Session session, int effectId, TimeSpan? timeout = null)
        {
            if (!session.WaitForEffect(effectId, timeout))
            {
                throw new AssertionFailure(
                    $"Expected effect 0x{effectId:X}. Saw {session.World.Effects.Count} effects; last was {session.World.LastEffect}");
            }
        }

        public static void EffectNear(Session session, int effectId, int x, int y, int range)
        {
            EffectState match = session.World.Effects.Find(
                e => e.EffectId == effectId && Math.Abs(e.X - x) <= range && Math.Abs(e.Y - y) <= range);

            True(
                match != null,
                $"Expected effect 0x{eEffect(effectId)} within {range} tiles of {x},{y}. Saw: {DescribeEffects(session.World)}");
        }

        private static string eEffect(int id) => id.ToString("X");

        private static string DescribeEffects(WorldState world)
        {
            var sb = new StringBuilder();

            foreach (EffectState e in world.Effects)
            {
                sb.Append(e).Append("; ");
            }

            return sb.Length == 0 ? "none" : sb.ToString();
        }

        public static void Gump(Session session, TimeSpan? timeout = null)
        {
            if (!session.WaitForGump(timeout))
            {
                throw new AssertionFailure($"Expected a gump. Journal was:\n{session.World.JournalText(4)}");
            }
        }

        public static void GumpText(Session session, string fragment, TimeSpan? timeout = null)
        {
            Gump(session, timeout);

            GumpState gump = session.World.LatestGump;

            True(
                gump.HasText(fragment),
                $"Expected the gump to contain \"{fragment}\". Its text was:\n{gump.FullText(out _)}");
        }

        public static void GumpButton(Session session, int buttonId)
        {
            Gump(session);

            GumpState gump = session.World.LatestGump;

            True(gump.HasButton(buttonId), $"Expected a button with id {buttonId} on {gump}. Ids: {ButtonIds(gump)}");
        }

        private static string ButtonIds(GumpState gump)
        {
            var sb = new StringBuilder();

            foreach (GumpButton b in gump.Buttons)
            {
                sb.Append(b.ButtonId).Append(' ');
            }

            return sb.ToString();
        }

        public static void MobileNear(Session session, string name, int range = 20, TimeSpan? timeout = null)
        {
            if (!session.WaitUntil(
                    w => new List<MobileState>(w.Mobiles.Values).Exists(
                        m => m.Name != null && m.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0
                                                  && Math.Abs(m.X - w.X) <= range && Math.Abs(m.Y - w.Y) <= range),
                    timeout ?? TimeSpan.FromSeconds(10),
                    $"a mobile named {name}"))
            {
                throw new AssertionFailure($"Expected a mobile named \"{name}\" within {range} tiles. Journal was:\n{session.World.JournalText(4)}");
            }
        }

        public static void MobileCount(Session session, int minimum, int range)
        {
            int count = 0;

            foreach (MobileState m in session.World.Mobiles.Values)
            {
                if (Math.Abs(m.X - session.World.X) <= range && Math.Abs(m.Y - session.World.Y) <= range)
                {
                    ++count;
                }
            }

            True(count >= minimum, $"Expected at least {minimum} mobiles within {range} tiles; saw {count}.");
        }

        public static void VendorStock(Session session, int minimum)
        {
            True(session.World.OpenVendorSerial != 0, "Expected an open vendor window before reading its stock.");
            True(
                session.World.VendorBuy.Count >= minimum,
                $"Expected at least {minimum} goods for sale; the buy list has {session.World.VendorBuy.Count} line(s).");
        }

        public static void VendorWanted(Session session, int minimum)
        {
            True(session.World.OpenVendorSerial != 0, "Expected an open vendor window before reading what it wants.");
            True(
                session.World.VendorSell.Count >= minimum,
                $"Expected at least {minimum} wanted item(s); the sell list has {session.World.VendorSell.Count} line(s).");
        }

        public static void NoUnknownPackets(Session session)
        {
            True(session.Connection.Fault == null, $"The read loop faulted: {session.Connection.Fault}");
        }
    }
}
