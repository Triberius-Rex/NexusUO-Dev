// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Diagnostics;

namespace Server.Commands
{
    public static class KestrelCommand
    {
        public static void Initialize()
        {
            CommandSystem.Register(
                "Kestrel",
                AccessLevel.GameMaster,
                Execute);
        }

        private static void Execute(CommandEventArgs e)
        {
            Process.Start(
                new ProcessStartInfo
                {
                    FileName = "http://localhost:5000/",
                    UseShellExecute = true
                });
        }
    }
}
