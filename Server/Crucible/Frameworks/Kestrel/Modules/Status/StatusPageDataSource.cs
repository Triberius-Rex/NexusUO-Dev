using Server.Crucible.Frameworks.Kestrel.Pages.Status;
using Server.Network;
using System;

namespace Server.Crucible.Frameworks.Kestrel.Modules.Status
{
    public static class StatusPageDataSource
    {
        private static readonly DateTime _startTime = DateTime.UtcNow;

        public static StatusViewModel Build()
        {
            return new StatusViewModel
            {
                OnlinePlayers = NetState.Instances.Count,

                AccountsOnline = NetState.Instances.Count,

                Uptime =
                    (DateTime.UtcNow - _startTime)
                        .ToString(@"dd\.hh\:mm\:ss"),

                StartTime =
                    _startTime
                        .ToLocalTime()
                        .ToString("g"),

                Mobiles =
                    World.Mobiles.Count,

                Items =
                    World.Items.Count,

                // Temporarily hardcoded until you
                // decide how versioning is handled.
                Version =
                    "NexusUO Preview",

                // Re-enable later once the Spawn
                // service exposes a formal count.
                SpawnDefinitions =
                    0
            };
        }
    }
}
