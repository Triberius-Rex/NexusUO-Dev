using System;

namespace Server.Crucible.Frameworks.Kestrel.PageModule
{
    public sealed class PageModule : IModule
    {
        public string Id => "pages";

        public string Name => "Page Module";

        public string FrameworkId => "kestrel";

        public void Register()
        {
            Console.WriteLine(
                "PageModule: Registering page services");
        }
    }
}
