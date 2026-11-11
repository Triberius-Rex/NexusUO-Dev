namespace Server.Crucible.Kestrel
{
    public interface IAccessValidator
    {
        bool CanAccess(
            IKestrelSession session,
            IWorkspace workspace);

        bool CanAccess(
            IKestrelSession session,
            IPage page);
    }
}
