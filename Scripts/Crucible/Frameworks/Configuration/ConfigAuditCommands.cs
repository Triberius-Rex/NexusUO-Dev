// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Commands;

namespace Server.Crucible.Frameworks.Configuration
{
    //
    // [ConfigAudit - a read-only report of config keys that are not acting.
    //
    // Two lists:
    // - keys written with '@' (UseDefault): Config.Get returns the built-in
    //   default and the value in the file is ignored without a warning;
    // - keys with a real value that no Config.Get call has asked for since the
    //   shard started. A system that loads lazily shows there until its type is
    //   reached, so the line says "not read yet", not "unused".
    //
    public static class ConfigAudit
    {
        public static void Initialize()
        {
            CommandSystem.Register("ConfigAudit", AccessLevel.Administrator, ConfigAudit_OnCommand);
        }

        [Usage("ConfigAudit")]
        [Description(
            "Lists config keys set to their default (@) and keys no code has read since startup.")]
        private static void ConfigAudit_OnCommand(CommandEventArgs e)
        {
            foreach (string line in Report())
            {
                e.Mobile.SendMessage(line);
            }
        }

        public static List<string> Report()
        {
            var lines = new List<string>();
            var ignored = new List<Config.Entry>();
            int active = 0;

            foreach (Config.Entry entry in Config.Entries)
            {
                if (entry.UseDefault)
                {
                    ignored.Add(entry);
                }
                else
                {
                    active++;
                }
            }

            List<Config.Entry> unread = Config.UnreadEntries();

            lines.Add(
                "Config audit: " + active + " active key(s), " +
                ignored.Count + " ignored (@) key(s), " +
                unread.Count + " active key(s) not read yet.");
            lines.Add(
                "An @ key uses the built-in default. A key that stays unread after its system starts has no reader.");

            ignored.Sort((a, b) => String.Compare(
                a.Scope + "." + a.Key,
                b.Scope + "." + b.Key,
                StringComparison.OrdinalIgnoreCase));

            foreach (Config.Entry entry in ignored)
            {
                lines.Add("[ignored] " + entry.Scope + "." + entry.Key + " is set to @ and ignored.");
            }

            foreach (Config.Entry entry in unread)
            {
                lines.Add("[not read yet] " + entry.Scope + "." + entry.Key);
            }

            if (ignored.Count == 0 && unread.Count == 0)
            {
                lines.Add("Every config key is active and was read.");
            }

            return lines;
        }
    }
}
