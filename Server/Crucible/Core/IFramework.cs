namespace Server.Crucible
{
    public interface IFramework
    {
        string Id { get; }
        string Name { get; }

        void Register();
    }
}
