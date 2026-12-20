// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

namespace Server.Crucible.Frameworks.Tribes
{
    //
    // Startup work for the tribe framework.
    //
    // Loading here means the "[Tribes] N groups, M hostile pairs" line
    // appears with the other frameworks' lines instead of whenever a
    // creature first asks whether something is an enemy. The commands
    // register themselves through ScriptCompiler; calling
    // TribeCommands.Initialize from here as well would register them
    // twice, which CommandSystem refuses.
    //
    public sealed class TribeToolsModule : IModule
    {
        public string Id => "tools";

        public string Name => "Tribe Tools Module";

        public string FrameworkId => "tribes";

        public void Register()
        {
            Console.WriteLine(
                "TribeToolsModule: Loading Data/Tribes.json");

            TribeRegistry.Reload();
        }
    }
}
