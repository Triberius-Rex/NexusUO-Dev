using Server.Crucible.Frameworks.Kestrel.Pages.Status;
using Server.Network;
using System;

namespace Server.Crucible.Frameworks.Kestrel.Modules.Status
{
    public static class StatusPageDataSource
    {
        private static readonly DateTime _startTime =
            DateTime.UtcNow;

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
                    (DateTime.UtcNow - _startTime)
                        .ToString(@"dd\.hh\:mm\:ss"),

                StartTime =
                    _startTime
                        .ToLocalTime()
                        .ToString("g"),

                Version =
                    "NexusUO Preview"
            };
        }
    }
}
