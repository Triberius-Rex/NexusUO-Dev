namespace Server.Crucible
{
    public interface IModule
    {
        string Id { get; }

        string Name { get; }

        string FrameworkId { get; }

        void Register();
    }
}