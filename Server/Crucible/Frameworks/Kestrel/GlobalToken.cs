using System;
using System.Collections.Generic;

namespace Server.Crucible.Frameworks.Kestrel
{
    public static class GlobalTokens
    {
        public static Dictionary<string, string> Get()
        {
            return new Dictionary<string, string>
            {
                ["ServerName"] = "NexusUO",

                ["CurrentYear"] =
                    DateTime.UtcNow.Year.ToString(),

                ["Version"] =
                    "Preview"
            };
        }
    }
}
