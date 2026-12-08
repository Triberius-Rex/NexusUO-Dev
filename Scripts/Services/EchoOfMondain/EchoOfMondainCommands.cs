using Server.Commands;
using Server.Targeting;

namespace Server.Engines.EchoOfMondain
{
    public static class EchoOfMondainCommands
    {
        public static void Initialize()
        {
            CommandSystem.Register("EchoOfMondain", AccessLevel.GameMaster, EchoOfMondain_OnCommand);
        }

        [Usage("EchoOfMondain [arena|start|stop|status]")]
        [Description("Places the Echo of Mondain statue, or runs and inspects a solo encounter.")]
        private static void EchoOfMondain_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null)
            {
                return;
            }

            string mode = e.Length > 0 ? e.GetString(0).Trim().ToLowerInvariant() : "status";

            switch (mode)
            {
                case "arena":
                    from.SendMessage(0x35, "Target the spot where the statue should stand.");
                    from.BeginTarget(-1, false, TargetFlags.None, OnArenaTarget);
                    break;

                case "start":
                    if (MondainEncounter.TryBegin(from, out string error))
                    {
                        from.SendMessage(0x35, "The echo begins. Double-click the horn when ready.");
                    }
                    else
                    {
                        from.SendMessage(0x22, error);
                    }

                    break;

                case "stop":
                    MondainEncounter active = MondainEncounter.Active;

                    if (active == null)
                    {
                        from.SendMessage(0x22, "No echo is being fought.");
                        break;
                    }

                    active.Forfeit();
                    from.SendMessage(0x35, "Encounter dismissed.");
                    break;

                default:
                    MondainEncounter current = MondainEncounter.Active;

                    from.SendMessage(0x35, current == null
                        ? "No echo is being fought. Use [EchoOfMondain arena, start or stop."
                        : $"Echo state: {current.StateLabel}, Mondain at {current.BossHealthPercent}%.");
                    break;
            }
        }

        private static void OnArenaTarget(Mobile from, object targeted)
        {
            if (from == null || from.Deleted || !(targeted is IPoint3D p))
            {
                return;
            }

            MondainEchoStatue statue = new MondainEchoStatue();
            statue.MoveToWorld(new Point3D(p.X, p.Y, p.Z), from.Map);

            from.SendMessage(0x35, "The likeness of Mondain now stands here. Double-click it to enter.");
        }
    }
}