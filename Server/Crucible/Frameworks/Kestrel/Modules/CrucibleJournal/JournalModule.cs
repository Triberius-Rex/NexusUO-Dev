using System;

namespace Server.Crucible.Frameworks.Kestrel.JournalModule
{
    public sealed class JournalModule : IModule
    {
        public string Id => "journal";

        public string Name => "Journal Module";

        public string FrameworkId => "kestrel";

        public void Register()
        {
            Console.WriteLine(
                "JournalModule: Registering journal services");
        }
    }
}