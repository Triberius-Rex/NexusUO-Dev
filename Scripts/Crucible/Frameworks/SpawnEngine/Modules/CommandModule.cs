// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using Server.Engines.JsonSpawner;

namespace Server.Crucible.Frameworks.Spawn
{
    public sealed class CommandModule : IModule
    {
        public string Id => "commands";

        public string Name => "Spawn Command Module";

        public string FrameworkId => "spawn";

        public void Register()
        {
            Console.WriteLine(
                "CommandModule: Registering spawn commands");

            JsonSpawnerCommands.Initialize();

            JsonSpawnerAdmin.Initialize();

            JsonSpawnerDebug.Initialize();

            JsonSpawnerGMTools.Initialize();

            InvasionCommands.Initialize();
        }
    }
}
