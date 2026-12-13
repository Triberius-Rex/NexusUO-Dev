using Server.Gumps;
using Server.Network;

namespace Server.Multis
{
    /// <summary>
    /// The "Confirm Purchase" window the ledger opens before it takes gold.
    /// </summary>
    public class PlotBrokerConfirmGump : Gump
    {
        private const int Width = 400;

        private readonly IdocPlotLedger m_Ledger;
        private readonly int m_Count;

        public PlotBrokerConfirmGump(IdocPlotLedger ledger, Mobile from, int count)
            : base(200, 180)
        {
            m_Ledger = ledger;
            m_Count = count;

            Closable = true;
            Disposable = true;
            Dragable = true;
            Resizable = false;

            AddPage(0);
            AddBackground(0, 0, Width, 210, 0x13BE);

            AddLabel(Centered("Confirm Purchase"), 20, 0x35, "Confirm Purchase");
            AddLabel(Centered($"Purchase {count} ticket(s) for:"), 55, 0x35, $"Purchase {count} ticket(s) for:");
            AddLabel(Centered($"{ledger.CostFor(from, count):#,0} gold?"), 78, 0x35, $"{ledger.CostFor(from, count):#,0} gold?");

            AddButton(165, 115, 0xFA5, 0xFA7, 1, GumpButtonType.Reply, 0);
            AddLabel(200, 115, 0x35, "Yes");

            AddButton(165, 150, 0xFA5, 0xFA7, 2, GumpButtonType.Reply, 0);
            AddLabel(200, 150, 0x35, "Cancel");
        }

        private static int Centered(string text)
        {
            return System.Math.Max(10, Width / 2 - text.Length * 3);
        }

        public override void OnResponse(NetState sender, RelayInfo info)
        {
            Mobile from = sender.Mobile;

            if (from == null || m_Ledger == null || m_Ledger.Deleted)
                return;

            if (info.ButtonID == 1)
                m_Ledger.Buy(from, m_Count);

            if (!m_Ledger.Deleted)
                from.SendGump(new PlotBrokerGump(m_Ledger, from));
        }
    }
}
