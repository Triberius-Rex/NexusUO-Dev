// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

namespace Server.Crucible
{
    public interface IModule
    {
        string Id { get; }

        string Name { get; }

        string FrameworkId { get; }

        void Register();
    }
}