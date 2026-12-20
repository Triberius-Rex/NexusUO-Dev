// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server;
using Server.Commands;

namespace Server.Crucible.Frameworks.Diagnostics
{
    //
    // Console output for the Crucible frameworks.
    //
    // The console was being used as a trace channel: every respawn,
    // every loot roll, every definition build and every template
    // resolution printed a line. With thousands of spawn nodes that
    // buries the shard's own output, so per-entity chatter is off by
    // default and failures are not:
    //
    //   CrucibleLog.Detail - success chatter, suppressed unless Verbose
    //   CrucibleLog.Warn   - anything an operator needs to see
    //
    // [CrucibleVerbose on|off] flips it at run time; it is deliberately
    // not persisted, so a restart returns to quiet.
    //
    public static class CrucibleLog
    {
        public static bool Verbose { get; set; }

        public static void Detail(string message)
        {
            if (Verbose && !string.IsNullOrEmpty(message))
            {
                Console.WriteLine(message);
            }
        }

        public static void Warn(string message)
        {
            if (!string.IsNullOrEmpty(message))
            {
                Console.WriteLine(message);
            }
        }
    }

    public static class CrucibleLogCommands
    {
        public static void Initialize()
        {
            CommandSystem.Register(
                "CrucibleVerbose",
                AccessLevel.GameMaster,
                CrucibleVerbose_OnCommand);
        }

        [Usage("CrucibleVerbose [on|off]")]
        [Description(
            "Turns the frameworks' per-entity console chatter (respawns, " +
            "loot rolls, definition builds) on or off. Warnings always print.")]
        private static void CrucibleVerbose_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null)
            {
                return;
            }

            bool value = e.Length == 0
                ? !CrucibleLog.Verbose
                : e.GetString(0).Trim().ToLowerInvariant() switch
                {
                    "on" or "true" or "1" => true,
                    "off" or "false" or "0" => false,
                    _ => !CrucibleLog.Verbose
                };

            CrucibleLog.Verbose = value;

            from.SendMessage(
                0x35,
                $"Framework console chatter is {(value ? "on" : "off")}.");
        }
    }
}
