using System;

namespace Server.Crucible.Frameworks.Kestrel.NodeModule
{
    public sealed class NodeModule : IModule
    {
        public string Id => "nodes";

        public string Name => "Node Module";

        public string FrameworkId => "kestrel";

        public void Register()
        {
            Console.WriteLine(
                "NodeModule: Registering node services");
        }
    }
}
