using Server.Accounting;
namespace Server.Crucible.Kestrel
{
    public interface INodeDefinition
    {
        string Id { get; }

        string Name { get; }

        string Category { get; }

        string FrameworkId { get; }

        string Description { get; }
    }
}
