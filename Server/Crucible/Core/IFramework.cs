// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

namespace Server.Crucible
{
    public interface IFramework
    {
        string Id { get; }
        string Name { get; }

        void Register();
    }
}
