// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

using Server.Commands;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.MyRunUO
{
    //
    // The two commands the old MyRunUO registered, kept with the same words so
    // a player who knew them still does. The meaning is reversed: the directory
    // lists every player character, so [PrivateChar is the one that changes
    // anything and [PublicChar puts the character back.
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
        [Description("Shows your character in the My NexusUO directory again.")]
        private static void PublicChar(CommandEventArgs e)
        {
            if (!(e.Mobile is PlayerMobile player))
            {
                return;
            }

            if (player.AccessLevel >= AccessLevel.Counselor)
            {
                player.SendMessage(
                    "Staff characters are never listed in the My NexusUO directory.");

                return;
            }

            if (!player.PrivateMyRunUO)
            {
                player.SendMessage(
                    "Your character is already shown in the My NexusUO directory.");

                return;
            }

            player.PrivateMyRunUO = false;

            player.SendMessage(
                "Your character is shown in the My NexusUO directory again.");
        }

        [Usage("PrivateChar")]
        [Description("Hides your character from the My NexusUO directory.")]
        private static void PrivateChar(CommandEventArgs e)
        {
            if (!(e.Mobile is PlayerMobile player))
            {
                return;
            }

            if (player.AccessLevel >= AccessLevel.Counselor)
            {
                player.SendMessage(
                    "Staff characters are never listed in the My NexusUO directory.");

                return;
            }

            if (player.PrivateMyRunUO)
            {
                player.SendMessage(
                    "Your character is already hidden from other players.");

                return;
            }

            player.PrivateMyRunUO = true;

            player.SendMessage(
                "Your character is hidden from other players. Type [PublicChar " +
                "to show it in the My NexusUO directory again.");
        }
    }
}
