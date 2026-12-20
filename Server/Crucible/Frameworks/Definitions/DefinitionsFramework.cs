// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

namespace Server.Crucible
{
    //
    // Owns the content registry's lifecycle.
    //
    // Crucible discovers frameworks by reflection, and this one lets the
    // registry load through the same module pass as the spawn engine and
    // the web host instead of a bespoke static call.
    //
    public sealed class DefinitionsFramework : FrameworkBase
    {
        public override string Id
        {
            get { return "definitions"; }
        }

        public override string Name
        {
            get { return "Definitions Framework"; }
        }
    }
}
