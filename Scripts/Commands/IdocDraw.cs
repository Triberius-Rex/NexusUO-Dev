using System;
using Server.Multis;
using Server.Targeting;

namespace Server.Commands
{
    public class IdocDraw
    {
        public static void Initialize()
        {
            CommandSystem.Register("IdocDraw", AccessLevel.Administrator, IdocDraw_OnCommand);
        }

        [Usage("IdocDraw")]
        [Description("Ends the targeted plot raffle at the next one-minute clock tick, so the draw and the claim can be seen without waiting out the 24 to 48 hours the config asks for.")]
        private static void IdocDraw_OnCommand(CommandEventArgs e)
        {
            e.Mobile.Target = new IdocDrawTarget();
            e.Mobile.SendMessage("Target the Plot Broker's Ledger whose raffle should draw now.");
        }

        private class IdocDrawTarget : Target
        {
            public IdocDrawTarget()
                : base(15, false, TargetFlags.None)
            {
            }

            protected override void OnTarget(Mobile from, object targeted)
            {
                IdocPlotLedger ledger = targeted as IdocPlotLedger;

                if (ledger == null || ledger.Deleted)
                {
                    from.SendMessage("That is not a Plot Broker's Ledger.");
                    return;
                }

                if (ledger.Claimed || ledger.Winner != null)
                {
                    from.SendMessage("This raffle has already drawn its winner.");
                    return;
                }

                // A draw with no ticket calls Release, which deletes the ledger and
                // blocks the plot, so the test must never get there by accident.
                if (ledger.TotalTickets == 0)
                {
                    from.SendMessage("Nobody holds a ticket, so a draw would release the plot. Buy a ticket first.");
                    return;
                }

                ledger.EndsAt = DateTime.UtcNow;

                from.SendMessage($"Plot #{ledger.Number}: {ledger.TotalTickets} ticket(s) held. The draw runs at the next clock tick, within a minute.");
            }
        }
    }
}
