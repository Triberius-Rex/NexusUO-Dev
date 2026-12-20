// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;

using Server;
using Server.Commands;

namespace Server.Crucible.Frameworks.Wanda
{
    //
    // In-game entry points for stored Wanda scenes.
    //
    // The web page is the authoring surface; these are the operator
    // surface, so a scene can be placed or removed from the client when
    // the browser is not at hand. Both go through WandaPlacements, which
    // reads the shard's copy in Encyclopedia/decorations/ and works on the
    // facet each item records, so no command takes a map.
    //
    public static class WandaCommands
    {
        public static void Initialize()
        {
            CommandSystem.Register(
                "Wanda",
                AccessLevel.Seer,
                Wanda_OnCommand);
        }

        [Usage("Wanda <list|place|remove> [id] [start end]")]
        [Description(
            "Lists the stored Wanda decoration scenes and whether each is " +
            "placed. Place puts a scene from Encyclopedia/decorations/ in the " +
            "world on the facet each item records; Remove takes it out. Optional " +
            "start and end are your local time, for example 2026-12-20T18:00, " +
            "and the items remove themselves when the window ends.")]
        private static void Wanda_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null)
            {
                return;
            }

            string action = e.Length > 0
                ? e.GetString(0).Trim().ToLowerInvariant()
                : "list";

            string id = e.Length > 1
                ? e.GetString(1).Trim().ToLowerInvariant()
                : String.Empty;

            switch (action)
            {
                case "list":
                    List(from);
                    return;

                case "place":
                    Place(from, e, id);
                    return;

                case "remove":
                    Remove(from, id);
                    return;

                default:
                    from.SendMessage(
                        33,
                        "Usage: [Wanda <list|place|remove> [id] [start end]");
                    return;
            }
        }

        private static void List(Mobile from)
        {
            List<WandaScene> scenes = WandaScenes.All();

            if (scenes.Count == 0)
            {
                from.SendMessage(
                    33,
                    "No decoration scenes in Encyclopedia/decorations/.");
                return;
            }

            Dictionary<string, WandaPlacementInfo> placed = WandaPlacements.Overview();

            foreach (WandaScene scene in scenes)
            {
                string facets = WandaScenes.Facets(scene);

                if (placed.TryGetValue(scene.Id, out WandaPlacementInfo info))
                {
                    string window = info.Scheduled
                        ? " " + Local(info.Start) + " to " + Local(info.End)
                        : String.Empty;

                    string state = info.State == "scheduled"
                        ? "scheduled"
                        : info.State == "placed" ? "placed" : "waiting";

                    from.SendMessage(
                        0x40,
                        $"{scene.Id} - {scene.Name} [{state}] {info.Items} item(s) " +
                        $"on facet {facets}{window}");
                }
                else
                {
                    from.SendMessage(
                        0x35,
                        $"{scene.Id} - {scene.Name} [not placed] {scene.Items.Count} " +
                        $"item(s) on facet {facets}");
                }
            }
        }

        private static void Place(Mobile from, CommandEventArgs e, string id)
        {
            if (String.IsNullOrEmpty(id))
            {
                from.SendMessage(33, "A scene id is required. Use [Wanda list.");
                return;
            }

            bool scheduled = false;
            DateTime startUtc = DateTime.MinValue;
            DateTime endUtc = DateTime.MinValue;

            if (e.Length > 2)
            {
                if (e.Length != 4 ||
                    !TryParseLocal(e.GetString(2), out startUtc) ||
                    !TryParseLocal(e.GetString(3), out endUtc))
                {
                    from.SendMessage(
                        33,
                        "Usage: [Wanda place <id> [start end] - start and end are " +
                        "local time, for example 2026-12-20T18:00 2026-12-27T23:59.");
                    return;
                }

                scheduled = true;
            }

            string actor = from.Account != null
                ? from.Account.Username
                : from.Name;

            if (!WandaPlacements.TryPlace(
                    id,
                    actor,
                    scheduled,
                    startUtc,
                    endUtc,
                    out string error,
                    out int placed))
            {
                from.SendMessage(33, error);
                return;
            }

            if (placed > 0)
            {
                from.SendMessage(
                    0x40,
                    $"Placed '{id}': {placed} item(s) in the world.");
            }
            else
            {
                from.SendMessage(
                    0x40,
                    $"Scheduled '{id}' from {Local(WandaPlacements.FormatUtc(startUtc))} " +
                    $"to {Local(WandaPlacements.FormatUtc(endUtc))}. The items go in " +
                    "at the start and remove themselves at the end.");
            }
        }

        private static void Remove(Mobile from, string id)
        {
            if (String.IsNullOrEmpty(id))
            {
                from.SendMessage(33, "A scene id is required. Use [Wanda list.");
                return;
            }

            if (!WandaPlacements.TryRemove(id, out string error, out int removed))
            {
                from.SendMessage(33, error);
                return;
            }

            from.SendMessage(0x40, $"Removed '{id}': {removed} item(s) deleted.");
        }

        //
        // Local time, single token: 2026-12-20T18:00 or just 2026-12-20.
        // Stored as UTC, which is what the watcher compares against.
        //
        private static bool TryParseLocal(string text, out DateTime utc)
        {
            utc = DateTime.MinValue;

            if (String.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            if (!DateTime.TryParse(
                    text.Trim(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateTime local))
            {
                return false;
            }

            utc = DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();

            return true;
        }

        private static string Local(string utcText)
        {
            if (!WandaPlacements.TryParseUtc(utcText, out DateTime utc))
            {
                return "(no window)";
            }

            return utc.ToLocalTime().ToString(
                "yyyy-MM-dd HH:mm",
                CultureInfo.InvariantCulture);
        }
    }
}
