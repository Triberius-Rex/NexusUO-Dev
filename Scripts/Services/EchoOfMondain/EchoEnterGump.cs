using Server.Engines.EchoOfMondain;
using Server.Network;

namespace Server.Gumps
{
    //
    // The confirmation the statue shows before an encounter starts.
    //
    // Background is the standard stone frame (0x13BE) with dark inset bars
    // (0xA40). The original 0x2456 parchment piece drew a dithered edge over
    // the left half of the text, which made the prompt unreadable.
    //
    public class EchoEnterGump : Gump
    {
        private const int Width = 360;
        private const int Height = 210;

        private readonly MondainEchoStatue m_Statue;

        public EchoEnterGump(MondainEchoStatue statue)
            : base((640 - Width) / 2, (480 - Height) / 2)
        {
            m_Statue = statue;

            Closable = true;
            Disposable = true;
            Dragable = true;
            Resizable = false;

            AddPage(0);
            AddBackground(0, 0, Width, Height, 0x13BE);

            AddImageTiled(10, 10, Width - 20, 24, 0xA40);
            AddHtml(10, 13, Width - 20, 20,
                "<basefont color=#F2D98A><center><b>The Echo of Mondain</b></center></basefont>",
                false, false);

            AddImageTiled(10, 38, Width - 20, 118, 0xA40);
            AddHtml(20, 48, Width - 40, 100,
                "<basefont color=#FFFFFF><center>" +
                "The mages of the Lycaeum have bound the likeness of Mondain.<br><br>" +
                "Will you step into the echo?</center></basefont>",
                false, false);

            AddButton(74, 166, 0xFB7, 0xFB8, 1, GumpButtonType.Reply, 0);
            AddHtml(112, 169, 100, 20, "<basefont color=#FFFFFF>Enter</basefont>", false, false);

            AddButton(198, 166, 0xFB1, 0xFB2, 0, GumpButtonType.Reply, 0);
            AddHtml(236, 169, 100, 20, "<basefont color=#FFFFFF>Not yet</basefont>", false, false);
        }

        public override void OnResponse(NetState sender, RelayInfo info)
        {
            if (info.ButtonID != 1 || m_Statue == null || m_Statue.Deleted)
            {
                return;
            }

            m_Statue.TryEnter(sender.Mobile);
        }
    }
}
