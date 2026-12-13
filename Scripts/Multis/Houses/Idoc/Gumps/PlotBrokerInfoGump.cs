using Server.Gumps;

namespace Server.Multis
{
    /// <summary>
    /// The Information window behind the Plot Broker's Ledger's Information
    /// button. The text matches the shard's page.
    /// </summary>
    public class PlotBrokerInfoGump : Gump
    {
        public PlotBrokerInfoGump()
            : base(150, 150)
        {
            Closable = true;
            Disposable = true;
            Dragable = true;
            Resizable = false;

            AddPage(0);
            AddBackground(0, 0, 520, 240, 0x13BE);

            AddLabel(150, 18, 0x35, "Plot Broker's Ledger Information");

            AddHtml(
                20,
                50,
                480,
                140,
                "<BASEFONT COLOR=#FFFFFF>Welcome, traveler! If you're seeking a claim to this fine " +
                "plot of land, here's how it works:<br><br>" +
                "1. You may purchase tickets for a chance to win the house plot.<br>" +
                "2. Each new ticket costs more than the last.<br>" +
                "3. Each ticket strengthens your chances, but fortune grows fickle and the " +
                "early ones carry more weight than those that follow.</BASEFONT>",
                false,
                false);

            AddButton(250, 200, 0xFA5, 0xFA7, 0, GumpButtonType.Reply, 0);
            AddLabel(285, 200, 0x35, "Close");
        }
    }
}
