using Server.Multis;
using Server.Targeting;

namespace Server.Commands
{
    public class Condemn
    {
        public static void Initialize()
        {
            CommandSystem.Register("Condemn", AccessLevel.Administrator, Condemn_OnCommand);
        }

        [Usage("Condemn")]
        [Description("Condemns the targeted house sign and collapses the house now, so the IDOC barrels and the plot raffle can be tested.")]
        private static void Condemn_OnCommand(CommandEventArgs e)
        {
            e.Mobile.Target = new CondemnTarget();
            e.Mobile.SendMessage("Target the house sign to condemn and collapse its house.");
        }

        private class CondemnTarget : Target
        {
            public CondemnTarget()
                : base(15, false, TargetFlags.None)
            {
            }

            protected override void OnTarget(Mobile from, object targeted)
            {
                BaseHouse house = null;

                if (targeted is HouseSign sign)
                    house = sign.Owner;
                else if (targeted is BaseHouse target)
                    house = target;

                if (house == null || house.Deleted)
                {
                    from.SendMessage("That is not a house sign.");
                    return;
                }

                string name = house.Sign != null ? house.Sign.GetName() : "the house";
                int x = house.X;
                int y = house.Y;

                // Condemn first: private house, no friends, no co-owners.
                house.OnCondemned();

                // Then collapse through the same path as the decay tick.
                house.ForceCollapse();

                from.SendMessage($"{name} at {x}, {y} was condemned and collapsed.");
            }
        }
    }
}
