using System;
using System.Collections.Generic;
using Server.Crucible.Frameworks.Kestrel.Modules.Status;

namespace Server.Crucible.Frameworks.Kestrel
{
    public static class GlobalTokens
    {
        public static Dictionary<string, string> Get()
        {
            var status =
                StatusPageDataSource.Build();

            return new Dictionary<string, string>
            {
                ["ShardName"] =
                    status.ShardName,

                ["OnlinePlayers"] =
                    status.OnlinePlayers.ToString(),

                ["StartTime"] =
                    status.StartTime,

                ["Uptime"] =
                    status.Uptime,

                ["Version"] =
                    status.Version,

                ["CurrentYear"] =
                    DateTime.UtcNow.Year.ToString()
            };
        }
    }
}
