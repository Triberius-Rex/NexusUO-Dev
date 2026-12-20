// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server;
using Server.Commands;
using Server.Engines.JsonSpawner;
using Server.Mobiles;

namespace Server.Crucible.Diagnostics
{
    //
    // Creatures that exist only for the length of a measurement run.
    //
    // The loop's cost is measured against how many creatures are thinking, and
    // a shard cannot borrow a second shard's population for ten minutes. This
    // spawns a known number of ordinary creatures around the caller, holds
    // them in one list, and deletes exactly that list again, so the world is
    // left as it was found.
    //
    // They are creatures like any other while they live: they are saved with
    // the world if the shard saves mid-run, and they keep their AI timers.
    // Clear them before the run ends.
    //
    public static class CoreLoadCommands
    {
        // One call should not be able to bury a facet.
        private const int MaxPerCall = 5000;

        // How far from the caller they are spread, in tiles.
        private const int Spread = 40;

        private static readonly List<Mobile> Spawned = new List<Mobile>();

        public static void Initialize()
        {
            CommandSystem.Register(
                "CoreLoad",
                AccessLevel.Administrator,
                CoreLoad_OnCommand);

            CommandSystem.Register(
                "CoreLoadClear",
                AccessLevel.Administrator,
                CoreLoadClear_OnCommand);
        }

        [Usage("CoreLoad <count>")]
        [Description(
            "Spawns <count> orcs around the caller for a load measurement. The " +
            "probe keeps the list, so [CoreLoadClear removes exactly those and " +
            "nothing else.")]
        private static void CoreLoad_OnCommand(CommandEventArgs e)
        {
            if (e.Length < 1 ||
                !int.TryParse(e.GetString(0), out int count) ||
                count <= 0)
            {
                Message(e.Mobile, "Usage: [CoreLoad <count>");

                return;
            }

            Mobile from = e.Mobile;
            Map map = from?.Map;

            if (map == null || map == Map.Internal)
            {
                Message(e.Mobile, "[CoreLoad needs a character on a real map.");

                return;
            }

            count = Math.Min(count, MaxPerCall);

            for (int i = 0; i < count; i++)
            {
                int x = Math.Max(
                    0,
                    Math.Min(
                        map.Width - 1,
                        from.X + Utility.RandomMinMax(-Spread, Spread)));

                int y = Math.Max(
                    0,
                    Math.Min(
                        map.Height - 1,
                        from.Y + Utility.RandomMinMax(-Spread, Spread)));

                int z = TileValidator.ResolveSurfaceHeight(map, x, y, from.Z);

                var orc = new Orc();

                orc.MoveToWorld(new Point3D(x, y, z), map);

                Spawned.Add(orc);
            }

            Message(
                e.Mobile,
                $"CoreLoad: spawned {count} creature(s) on {map.Name} around " +
                $"{from.Location}; {Spawned.Count} held by the probe. " +
                "[CoreLoadClear removes them, and they are saved if the shard " +
                "saves first.");
        }

        [Usage("CoreLoadClear")]
        [Description("Deletes every creature this probe spawned, and only those.")]
        private static void CoreLoadClear_OnCommand(CommandEventArgs e)
        {
            int removed = 0;

            for (int i = 0; i < Spawned.Count; i++)
            {
                Mobile mobile = Spawned[i];

                if (mobile != null && !mobile.Deleted)
                {
                    mobile.Delete();
                    removed++;
                }
            }

            Spawned.Clear();

            Message(e.Mobile, $"CoreLoad: deleted {removed} creature(s).");
        }

        private static void Message(Mobile mobile, string text)
        {
            Console.WriteLine($"[CoreLoad] {text}");

            mobile?.SendMessage(1152, text);
        }
    }
}
