using Server.Accounting;
using System.Collections.Generic;

namespace Server.Crucible.Kestrel
{
    public interface IKestrelContributor
    {
        IEnumerable<IWorkspace> GetWorkspaces();

        IEnumerable<IPage> GetPages();

        IEnumerable<INodeDefinition> GetNodes();
    }
}
