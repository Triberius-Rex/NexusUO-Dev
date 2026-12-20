// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server;
using Server.Commands;
using Server.Mobiles;
using Server.Targeting;

namespace Server.Crucible.Frameworks.Tribes
{
    //
    // Entry points for the opposition groupings. [TribeList prints what
    // Data/Tribes.json currently says (re-reading the file, so an edit
    // shows up without a restart) and [TribeSet moves one creature into
    // a group to try a pairing out before it is authored anywhere.
    //
    public static class TribeCommands
    {
        public static void Initialize()
        {
            CommandSystem.Register(
                "TribeList",
                AccessLevel.GameMaster,
                TribeList_OnCommand);

            CommandSystem.Register(
                "TribeSet",
                AccessLevel.GameMaster,
                TribeSet_OnCommand);
        }

        [Usage("TribeList")]
        [Description(
            "Lists the opposition groupings in Data/Tribes.json and who each " +
            "one fights.")]
        private static void TribeList_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null)
            {
                return;
            }

            TribeRegistry.Reload();

            from.SendMessage(
                0x35,
                $"Opposition groupings ({TribeRegistry.Count}) from " +
                $"Data/{TribeRegistry.FileName}:");

            foreach (TribeGroup group in TribeRegistry.Groups)
            {
                string enemies = group.Enemies.Count == 0
                    ? "nobody"
                    : string.Join(", ", group.Enemies);

                from.SendMessage(
                    0x3B2,
                    $"{group.Name} fights: {enemies}");

                if (!string.IsNullOrWhiteSpace(group.Notes))
                {
                    from.SendMessage(0x37, $"    {group.Notes}");
                }
            }

            from.SendMessage(
                0x35,
                "Add a group by giving it an entry with an enemies array; " +
                "hostility is always mutual.");
        }

        [Usage("TribeSet <group|clear>")]
        [Description(
            "Targets a creature and places it in a grouping from " +
            "Data/Tribes.json, or clears the override so it returns to its " +
            "compiled tribe.")]
        private static void TribeSet_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null)
            {
                return;
            }

            if (e.Length < 1 || string.IsNullOrWhiteSpace(e.GetString(0)))
            {
                from.SendMessage(33, "Usage: TribeSet <group|clear>");
                return;
            }

            string group = e.GetString(0).Trim();
            bool clear = string.Equals(group, "clear", StringComparison.OrdinalIgnoreCase) ||
                         group == "-";

            if (!clear && !TribeRegistry.IsKnown(group))
            {
                from.SendMessage(
                    33,
                    $"'{group}' is not in Data/{TribeRegistry.FileName}. " +
                    "[TribeList shows the groups, or name a new one there first.");
                return;
            }

            from.SendMessage(
                clear
                    ? "Target the creature whose tribe override to clear."
                    : $"Target the creature to place in '{group}'.");

            from.Target = new TribeTarget(clear ? null : group);
        }

        private sealed class TribeTarget : Target
        {
            private readonly string _group;

            public TribeTarget(string group)
                : base(12, false, TargetFlags.None)
            {
                _group = group;
            }

            protected override void OnTarget(Mobile from, object targeted)
            {
                if (targeted is not BaseCreature creature)
                {
                    from.SendMessage(33, "That is not a creature.");
                    return;
                }

                creature.TribeOverride = _group;

                from.SendMessage(
                    0x35,
                    $"{creature.Name}: tribe {creature.TribeName ?? "none"}.");

                if (_group == null)
                {
                    return;
                }

                TribeGroup group = TribeRegistry.Find(_group);

                if (group != null)
                {
                    from.SendMessage(
                        0x3B2,
                        group.Enemies.Count == 0
                            ? "That group fights nobody."
                            : $"{group.Name} fights: {string.Join(", ", group.Enemies)}");
                }
            }
        }
    }
}
