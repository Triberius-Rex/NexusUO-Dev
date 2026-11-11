using Server.Accounting;

namespace Server.Crucible.Kestrel
{
    public interface IPage
    {
        string Id { get; }

        string WorkspaceId { get; }

        string Name { get; }

        string Description { get; }

        AccessLevel MinimumAccess { get; }
    }
}
