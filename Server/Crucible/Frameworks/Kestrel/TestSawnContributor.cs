using System.Collections.Generic;

namespace Server.Crucible.Kestrel
{
    public class TestSpawnContributor : IKestrelContributor
    {
        public IEnumerable<IWorkspace> GetWorkspaces()
        {
            return new List<IWorkspace>();
        }

        public IEnumerable<IPage> GetPages()
        {
            return new List<IPage>();
        }

        public IEnumerable<INodeDefinition> GetNodes()
        {
            return new List<INodeDefinition>();
        }
    }
}
