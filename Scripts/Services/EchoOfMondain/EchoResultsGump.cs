using Server.Engines.EchoOfMondain;
using Server.Network;
using System;

namespace Server.Gumps
{
    //
    // The report shown when an encounter ends.
    //
    // Laid out like the official Echo of Mondain Encounter Results gump: a dark
    // ornate panel (0x24AE) with a black inner field, a gold title, one row of
    // three labelled stat bars and a footer bar for Mondain's remaining health.
    // Our ledger only has one challenger and does not track healing, so the row
    // is a single name and the healing column reports that it is untracked.
    //
    public class EchoResultsGump : Gump
    {
        private const int Width = 480;
        private const int Height = 300;

        private const int ColOne = 196;
        private const int ColTwo = 288;
        private const int ColThree = 380;
        private const int ColWidth = 84;

        private const int DealtHue = 0xFF9A9A;
        private const int HealingHue = 0x9BE58F;
        private const int TakenHue = 0x9AB6FF;

        public EchoResultsGump(MondainEncounter encounter, bool victory, string reason)
            : base((640 - Width) / 2, (480 - Height) / 2)
        {
            string title = victory ? "The Echo is Undone" : "The Echo Endures";
            string outcome = victory ? "Victory" : "Defeat";
            string name = encounter.Player != null && !encounter.Player.Deleted
                ? encounter.Player.Name
                : "the challenger";

            TimeSpan span = encounter.Duration;
            int seconds = (int)span.TotalSeconds;

            int dealt = encounter.DamageDealt;
            int taken = encounter.DamageTaken;
            int peak = Math.Max(1, Math.Max(dealt, taken));

            Closable = true;
            Disposable = true;
            Dragable = true;
            Resizable = false;

            AddPage(0);
            AddBackground(0, 0, Width, Height, 0x24AE);
            AddImageTiled(14, 14, Width - 28, Height - 28, 0xA40);

            AddHtml(20, 22, Width - 40, 38,
                "<basefont color=#F2D98A><center><b>Echo of Mondain</b><br>Encounter Results</center></basefont>",
                false, false);

            AddHtml(20, 60, Width - 40, 18,
                "<basefont color=" + (victory ? "#9BE58F" : "#F09A9A") + "><center>" +
                outcome + " - " + reason + "</center></basefont>",
                false, false);

            AddImageTiled(24, 80, Width - 48, 2, 0xBBC);

            AddHtml(ColOne, 90, ColWidth, 18,
                "<basefont color=" + Hue(DealtHue) + "><center>Damage Dealt</center></basefont>",
                false, false);

            AddHtml(ColTwo, 90, ColWidth, 18,
                "<basefont color=" + Hue(HealingHue) + "><center>Healing</center></basefont>",
                false, false);

            AddHtml(ColThree, 90, ColWidth, 18,
                "<basefont color=" + Hue(TakenHue) + "><center>Damage Taken</center></basefont>",
                false, false);

            AddHtml(24, 110, ColOne - 34, 20,
                "<basefont color=#FFFFFF>" + name + "</basefont>",
                false, false);

            AddStatBar(ColOne, 112, ColWidth, 14, dealt / (double)peak);
            AddStatBar(ColTwo, 112, ColWidth, 14, 0.0);
            AddStatBar(ColThree, 112, ColWidth, 14, taken / (double)peak);

            AddHtml(ColOne, 128, ColWidth, 16,
                "<basefont color=" + Hue(DealtHue) + "><center>" + dealt + "</center></basefont>",
                false, false);

            AddHtml(ColTwo, 128, ColWidth, 16,
                "<basefont color=" + Hue(HealingHue) + "><center>not tracked</center></basefont>",
                false, false);

            AddHtml(ColThree, 128, ColWidth, 16,
                "<basefont color=" + Hue(TakenHue) + "><center>" + taken + "</center></basefont>",
                false, false);

            AddImageTiled(24, 148, Width - 48, 2, 0xBBC);

            AddHtml(24, 156, 240, 18,
                "<basefont color=#FFFFFF>Time in the arena: " +
                (seconds / 60) + "m " + (seconds % 60) + "s</basefont>",
                false, false);

            AddHtml(Width - 264, 156, 240, 18,
                "<basefont color=" + Hue(victory ? HealingHue : DealtHue) + "><div align=right>" +
                "Outcome: " + outcome + "</div></basefont>",
                false, false);

            AddHtml(24, 186, ColOne - 34, 18,
                "<basefont color=#FFFFFF>Mondain's Health Remaining</basefont>",
                false, false);

            AddStatBar(ColOne, 184, Width - 34 - ColOne, 14, encounter.BossHealthPercent / 100.0);

            AddHtml(ColOne, 200, Width - 34 - ColOne, 16,
                "<basefont color=#FFFFFF><center>" + encounter.BossHealthPercent + "%</center></basefont>",
                false, false);

            AddButton(24, 252, 0xFB7, 0xFB8, 1, GumpButtonType.Reply, 0);
            AddHtml(62, 255, 100, 20, "<basefont color=#FFFFFF>Close</basefont>", false, false);
        }

        private static string Hue(int hue)
        {
            return "#" + hue.ToString("X6");
        }

        //
        // A stat bar: black interior, thin silver outline, silver fill. Gump
        // tiled images cannot be hued, so the column colour lives in the
        // labels above and below the bar rather than in the fill itself.
        //
        private void AddStatBar(int x, int y, int width, int height, double fraction)
        {
            if (fraction < 0.0)
            {
                fraction = 0.0;
            }
            else if (fraction > 1.0)
            {
                fraction = 1.0;
            }

            AddImageTiled(x, y, width, height, 0xA40);

            AddImageTiled(x, y, width, 1, 0xBBC);
            AddImageTiled(x, y + height - 1, width, 1, 0xBBC);
            AddImageTiled(x, y, 1, height, 0xBBC);
            AddImageTiled(x + width - 1, y, 1, height, 0xBBC);

            int fill = (int)Math.Round((width - 2) * fraction);

            if (fill > 0)
            {
                AddImageTiled(x + 1, y + 1, fill, height - 2, 0xBBC);
            }
        }

        public override void OnResponse(NetState sender, RelayInfo info)
        {
        }
    }
}
