// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

namespace Server.Crucible.Frameworks.Tribes
{
    //
    // Owns the opposition groupings' authoring lifecycle.
    //
    // The registry in this folder was a bare static class registered by
    // ScriptCompiler, with no framework to hang its tooling on: the
    // tribe editor, its API and the command handlers had no place in
    // the module pass that every other Crucible system has. This
    // framework gives them one, and its module logs the loaded file at
    // startup the way the spawn engine logs its nodes.
    //
    public sealed class TribesFramework : FrameworkBase
    {
        public override string Id => "tribes";

        public override string Name => "Tribe Framework";
    }
}
