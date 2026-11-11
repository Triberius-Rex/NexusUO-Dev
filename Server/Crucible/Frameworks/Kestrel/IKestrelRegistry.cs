using Server.Accounting;

using System.Collections.Generic;

namespace Server.Crucible.Kestrel
{
    public interface IKestrelRegistry
    {
        void RegisterWorkspace(
            IWorkspace workspace);

        void RegisterPage(
            IPage page);

        void RegisterNode(
            INodeDefinition node);

        IEnumerable<IWorkspace> Workspaces { get; }

        IEnumerable<IPage> Pages { get; }

        IEnumerable<INodeDefinition> Nodes { get; }
    }
}
