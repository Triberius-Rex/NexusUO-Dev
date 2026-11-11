using System;

namespace Server.Crucible.Frameworks.Kestrel.WebHostModule
{
    public sealed class WebHostModule : IModule
    {
        public string Id => "webhost";

        public string Name => "Web Host Module";

        public string FrameworkId => "kestrel";

        public void Register()
        {
            Console.WriteLine(
                "WebHostModule: Registered");
        }
    }
}
