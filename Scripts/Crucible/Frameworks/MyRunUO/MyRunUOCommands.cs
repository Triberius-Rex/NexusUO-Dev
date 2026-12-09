using System;

using Server.Commands;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.MyRunUO
{
    //
    // The two commands the old MyRunUO registered, kept with the same words so
    // a player who knew them still does.
    //
    public static class MyRunUOCommands
    {
        public static void Initialize()
        {
            if (!MyRunUOApi.Enabled)
            {
                Console.WriteLine("MyRunUO: character profiles off.");

                return;
            }

            Console.WriteLine(
                "MyRunUO: character profiles at /my-characters.");

            CommandSystem.Register("PublicChar", AccessLevel.Player, PublicChar);
            CommandSystem.Register("PrivateChar", AccessLevel.Player, PrivateChar);
        }

        [Usage("PublicChar")]
        [Description("Shows your skills and stats to other players on the My Characters page.")]
        private static void PublicChar(CommandEventArgs e)
        {
            if (!(e.Mobile is PlayerMobile player))
            {
                return;
            }

            if (player.PublicMyRunUO)
            {
                player.SendMessage("Your skills and stats are already shown publicly.");

                return;
            }

            player.PublicMyRunUO = true;

            player.SendMessage(
                "Your skills and stats are now shown publicly on the My Characters page.");
        }

        [Usage("PrivateChar")]
        [Description("Shows only your three best skills on the My Characters page.")]
        private static void PrivateChar(CommandEventArgs e)
        {
            if (!(e.Mobile is PlayerMobile player))
            {
                return;
            }

            if (!player.PublicMyRunUO)
            {
                player.SendMessage("Your skills and stats are already private.");

                return;
            }

            player.PublicMyRunUO = false;

            player.SendMessage(
                "Only your three best skills, at a general level, are shown on the " +
                "My Characters page.");
        }
    }
}
