// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

namespace Server.Crucible.Definitions
{
    //
    // A contributor of content descriptors.
    //
    // Sources live wherever the content lives: definitions in the
    // prototyping framework, spawn nodes in the spawn engine, nodes and
    // capabilities beside the systems that own them. Crucible discovers
    // implementations across the loaded assemblies, so adding a new
    // content kind is a source in its owning assembly, not a change to
    // the registry.
    //
    public interface IContentSource
    {
        string Name { get; }

        void Contribute(ContentRegistry registry, NodeRegistry nodes);
    }
}
