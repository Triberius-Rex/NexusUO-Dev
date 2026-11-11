using Server;
using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Spawn.Kestrel
{
    public sealed class SpawnWorkspace : IWorkspace
    {
        public string Id => "spawn";

        public string Name => "Spawn Management";

        public string Description =>
            "Spawn framework tools and editors.";

        public string FrameworkId => "spawn";

        public AccessLevel MinimumAccess =>
            AccessLevel.GameMaster;
    }
}
