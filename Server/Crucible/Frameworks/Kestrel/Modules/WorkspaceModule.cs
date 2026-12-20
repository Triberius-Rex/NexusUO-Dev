// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

namespace Server.Crucible.Frameworks.Kestrel.WorkspaceModule
{
    public sealed class WorkspaceModule : IModule
    {
        public string Id => "workspace";

        public string Name => "Workspace Module";

        public string FrameworkId => "kestrel";

        public void Register()
        {
            Console.WriteLine(
                "WorkspaceModule: Registering workspace services");
        }
    }
}
