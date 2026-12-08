using System;
using Server.Engines.JsonSpawner;

namespace Server.Crucible.Frameworks.Spawn
{
    public sealed class EngineModule : IModule
    {
        public string Id => "engine";

        public string Name => "Spawn Engine Module";

        public string FrameworkId => "spawn";

        public void Register()
        {
            Console.WriteLine(
                "EngineModule: Registering spawn engine");

            JsonSpawnerEngine.Initialize();
        }
    }
}
