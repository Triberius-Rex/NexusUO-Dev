using System;
using Server.Engines.JsonSpawner;

namespace Server.Crucible.Frameworks.Spawn
{
    public sealed class BuildWorldModule : IModule
    {
        public string Id => "buildworld";

        public string Name => "BuildWorld Module";

        public string FrameworkId => "spawn";

        public void Register()
        {
            Console.WriteLine(
                "BuildWorldModule: Registering BuildWorld command");

            BuildWorld.Initialize();
        }
    }
}
