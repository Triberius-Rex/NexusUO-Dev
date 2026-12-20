// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server.Crucible.Frameworks.Kestrel.Pages.Status;
using Server.Network;
using System;

namespace Server.Crucible.Frameworks.Kestrel.Modules.Status
{
    public static class StatusPageDataSource
    {
       
        public static StatusViewModel Build()
        {
            return new StatusViewModel
            {
                ShardName =
                    Config.Get(
                        "Server.Name",
                        "NexusUO"),

                OnlinePlayers =
                    NetState.Instances.Count,

                Uptime =
    (DateTime.UtcNow - Core.StartTime)
        .ToString(@"dd\.hh\:mm\:ss"),

                StartTime =
    Core.StartTime
        .ToLocalTime()
        .ToString("g"),

                Version =
                    "Hello World Preview"
            };
        }
    }
}
