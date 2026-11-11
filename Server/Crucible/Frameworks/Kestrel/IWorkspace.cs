using Server.Accounting;
namespace Server.Crucible.Kestrel
{
    public interface IWorkspace
    {
        string Id { get; }

        string Name { get; }

        string Description { get; }

        string FrameworkId { get; }

        AccessLevel MinimumAccess { get; }
    }
}
