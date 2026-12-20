// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

namespace Server.Crucible.Frameworks.Kestrel.JournalModule
{
    public sealed class JournalModule : IModule
    {
        public string Id => "journal";

        public string Name => "Journal Module";

        public string FrameworkId => "kestrel";

        public void Register()
        {
            Console.WriteLine(
                "JournalModule: Registering journal services");
        }
    }
}