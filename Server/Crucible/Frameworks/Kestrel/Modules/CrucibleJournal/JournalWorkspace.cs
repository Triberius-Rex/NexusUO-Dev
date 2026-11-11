using Server;
using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Kestrel.JournalModule
{
    public sealed class JournalWorkspace : IWorkspace
    {
        public string Id => "journal";

        public string Name => "Journal";

        public string Description =>
            "Live activity journal and event stream.";

        public string FrameworkId => "kestrel";

        public AccessLevel MinimumAccess =>
            AccessLevel.GameMaster;
    }
}