// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

namespace Server.Crucible.Kestrel
{
    //
    // HTTP surface contributed by a Crucible framework.
    //
    // Frameworks live in the script assembly, so they cannot be
    // referenced directly by the host. KestrelHost discovers
    // implementations across the loaded script assemblies instead.
    //
    public interface IKestrelApi
    {
        string Name { get; }

        bool CanHandle(string path);

        Task HandleAsync(HttpContext context, string path);
    }
}
