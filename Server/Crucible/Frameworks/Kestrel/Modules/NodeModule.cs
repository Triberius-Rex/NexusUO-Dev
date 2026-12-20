// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

namespace Server.Crucible.Frameworks.Kestrel.NodeModule
{
    public sealed class NodeModule : IModule
    {
        public string Id => "nodes";

        public string Name => "Node Module";

        public string FrameworkId => "kestrel";

        public void Register()
        {
            Console.WriteLine(
                "NodeModule: Registering node services");
        }
    }
}
