// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

namespace Server.Crucible.Frameworks
{
    using System;

    namespace Server.Crucible
    {
        public class TestFramework : IFramework
        {
            public string Id => "test";

            public string Name => "Test Framework";

            public TestFramework()
            {
                Console.WriteLine("TestFramework: Constructed");
            }

            public void Register()
            {
                Console.WriteLine("TestFramework: Register()");
            }
        }
    }
}
