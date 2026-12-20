// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server.Crucible.Definitions;

namespace Server.Crucible
{
    public sealed class ContentRegistryModule : IModule
    {
        public string Id
        {
            get { return "registry"; }
        }

        public string Name
        {
            get { return "Content Registry"; }
        }

        public string FrameworkId
        {
            get { return "definitions"; }
        }

        public void Register()
        {
            ContentRegistry.Rebuild();

            ContentRegistryCommands.Register();
        }
    }
}
