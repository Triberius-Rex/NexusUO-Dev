using System;
using Server.Gumps;
using Server.Network;

namespace Server.Multis
{
    /// <summary>
    /// The Plot Broker's Ledger window, laid out as on the live shard: status,
    /// plot, account balance, raffle statistics, and a quantity field with a
    /// Buy button that opens a confirmation.
    /// </summary>
    public class PlotBrokerGump : Gump
    {
        private const int Width = 400;
        private const int Height = 570;

        private const int Hue = 0x35;
        private const int HeaderHue = 0x2E;

        private const int LabelX = 60;
        private const int ValueX = 215;

        private const int InfoButton = 1;
        private const int BuyButton = 2;

        private readonly IdocPlotLedger m_Ledger;

        public PlotBrokerGump(IdocPlotLedger ledger, Mobile from)
            : base(150, 50)
        {
            m_Ledger = ledger;

            Closable = true;
            Disposable = true;
            Dragable = true;
            Resizable = false;

            AddPage(0);
            AddBackground(0, 0, Width, Height, 0x13BE);

            AddLabel(Centered("Plot Broker's Ledger"), 18, Hue, "Plot Broker's Ledger");

            AddButton(160, 58, 0xFA5, 0xFA7, InfoButton, GumpButtonType.Reply, 0);
            AddLabel(185, 58, Hue, "Information");

            int y = 90;

            Row(y, "Status:", ledger.StatusText);
            y += 20;

            Row(y, "This Plot:", ledger.Number > 0 ? $"Plot #{ledger.Number}" : "This plot");
            y += 20;

            Row(y, "Size:", $"{ledger.Plot.Width} x {ledger.Plot.Height}");
            y += 20;

            // Before the draw the row counts to the draw; after it, to the end
            // of the claim, which is the time the winner has left.
            Row(
                y,
                "Time Remaining:",
                ledger.Winner != null ? $"Claim: {Describe(ledger.ClaimUntil)}" : $"Lifespan: {Describe(ledger.SignupCloses)}");
            y += 30;

            Header(y, "-- Your Account --");
            y += 20;

            int gold = 0, plat = 0;

            if (from.Account != null)
                from.Account.GetBalance(out gold, out _, out plat, out _);

            Row(y, "Total Gold:", $"{gold:#,0}");
            y += 20;

            Row(y, "Total Platinum:", $"{plat:#,0}");
            y += 30;

            Header(y, "-- Raffle Statistics --");
            y += 20;

            string account = from.Account == null ? null : from.Account.Username;

            Row(y, "Your Tickets:", $"{ledger.TicketsFor(account)}");
            y += 20;

            Row(y, "Total Tickets Sold:", $"{ledger.TotalTickets}");
            y += 20;

            Row(y, "Total Participants:", $"{ledger.TotalParticipants}");
            y += 20;

            Row(y, "Plot Ticket Spend:", Spend(ledger.TotalSpend));
            y += 30;

            Header(y, "-- Purchase Tickets --");
            y += 20;

            AddLabel(Centered("Price increases per ticket"), y, HeaderHue, "Price increases per ticket");
            y += 25;

            int price = ledger.PriceFor(from);

            Row(y, "Current:", $"{price:#,0} gold / ticket");
            y += 20;

            Row(y, "Last:", $"{ledger.LastPriceFor(from):#,0} gold / ticket");
            y += 30;

            AddLabel(LabelX, y, Hue, "Quantity:");
            AddTextEntry(ValueX, y - 3, 60, 20, 0x480, 0, "1");
            y += 25;

            Row(y, "Total:", $"{price:#,0} gold");
            y += 20;

            Row(y, "Balance after:", $"{gold - price:#,0} gold, {plat:#,0} plat");
            y += 35;

            if (ledger.SignupsOpen)
            {
                AddButton(160, y, 0xFA5, 0xFA7, BuyButton, GumpButtonType.Reply, 0);
                AddLabel(185, y, Hue, "Buy");
            }
            else
            {
                AddLabel(Centered("Sign-ups are closed."), y, HeaderHue, "Sign-ups are closed.");
            }
        }

        private void Row(int y, string label, string value)
        {
            AddLabel(LabelX, y, Hue, label);
            AddLabel(ValueX, y, Hue, value);
        }

        private void Header(int y, string text)
        {
            AddLabel(Centered(text), y, HeaderHue, text);
        }

        private static int Centered(string text)
        {
            return Math.Max(10, Width / 2 - text.Length * 3);
        }

        private static string Describe(DateTime when)
        {
            TimeSpan left = when - DateTime.UtcNow;

            if (left <= TimeSpan.Zero)
                return "a moment";

            if (left.TotalDays >= 1.0)
                return $"{(int)left.TotalDays} day(s) {left.Hours} hour(s)";

            if (left.TotalHours >= 1.0)
                return $"{(int)left.TotalHours} hour(s) {left.Minutes} minute(s)";

            return $"{Math.Max(1, left.Minutes)} minute(s)";
        }

        private static string Spend(int amount)
        {
            if (amount >= 1000000)
                return $"{amount / 1000000.0:0.#}m gold";

            if (amount >= 1000)
                return $"{amount / 1000.0:0.#}k gold";

            return $"{amount:#,0} gold";
        }

        public override void OnResponse(NetState sender, RelayInfo info)
        {
            Mobile from = sender.Mobile;

            if (from == null || m_Ledger == null || m_Ledger.Deleted)
                return;

            if (info.ButtonID == InfoButton)
            {
                from.SendGump(new PlotBrokerInfoGump());
                return;
            }

            if (info.ButtonID != BuyButton)
                return;

            int count = 1;
            TextRelay entry = info.GetTextEntry(0);

            if (entry != null)
                int.TryParse(entry.Text.Trim(), out count);

            count = Math.Clamp(count, 1, 100);

            from.SendGump(new PlotBrokerConfirmGump(m_Ledger, from, count));
        }
    }
}
