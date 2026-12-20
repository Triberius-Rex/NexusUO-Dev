// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

namespace Server.Crucible.Frameworks.Kestrel.WebHostModule
{
    public sealed class WebHostModule : IModule
    {
        public string Id => "webhost";

        public string Name => "Web Host Module";

        public string FrameworkId => "kestrel";

        public void Register()
        {
            Console.WriteLine(
                "WebHostModule: Registered");
        }
    }
}
