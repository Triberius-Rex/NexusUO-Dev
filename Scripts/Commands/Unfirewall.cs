using Server.Accounting;
using System;

namespace Server.Commands
{
    //
    // Removes an entry from the firewall list. [Firewall only adds, and the
    // admin gump can remove, but a locked-out address cannot use the gump, so
    // an operator with another account needs a command they can type.
    //
    public class Unfirewall
    {
        public static void Initialize()
        {
            CommandSystem.Register("Unfirewall", AccessLevel.Administrator, OnCommand);
        }

        [Usage("Unfirewall <address | range | pattern>")]
        [Description(
            "Removes an entry from the firewall list so that address can connect " +
            "again. With no argument it lists the entries.")]
        public static void OnCommand(CommandEventArgs e)
        {
            if (e.Length < 1)
            {
                SendList(e.Mobile);
                return;
            }

            if (e.Length > 1)
            {
                e.Mobile.SendMessage("Usage: [Unfirewall <address | range | pattern>");
                return;
            }

            string text = e.Arguments[0].Trim();

            if (text.Length == 0)
            {
                e.Mobile.SendMessage("Usage: [Unfirewall <address | range | pattern>");
                return;
            }

            Firewall.IFirewallEntry wanted = Firewall.ToFirewallEntry(text);

            int removed = 0;

            for (int i = Firewall.List.Count - 1; i >= 0; --i)
            {
                Firewall.IFirewallEntry entry = Firewall.List[i];

                if (entry.Equals(wanted) ||
                    string.Equals(entry.ToString(), text, StringComparison.OrdinalIgnoreCase))
                {
                    Firewall.RemoveAt(i);
                    ++removed;
                }
            }

            if (removed == 0)
            {
                e.Mobile.SendMessage(
                    "No firewall entry matches '{0}'. The list holds {1} entr{2}.",
                    text,
                    Firewall.List.Count,
                    Firewall.List.Count == 1 ? "y" : "ies");

                return;
            }

            CommandLogging.WriteLine(
                e.Mobile,
                "{0} {1} unfirewalling {2}",
                e.Mobile.AccessLevel,
                CommandLogging.Format(e.Mobile),
                text);

            e.Mobile.SendMessage(
                "Removed {0} firewall entr{1} matching '{2}'. {3} entr{4} left.",
                removed,
                removed == 1 ? "y" : "ies",
                text,
                Firewall.List.Count,
                Firewall.List.Count == 1 ? "y" : "ies");
        }

        private static void SendList(Mobile from)
        {
            if (Firewall.List.Count == 0)
            {
                from.SendMessage("The firewall list is empty.");
                return;
            }

            from.SendMessage(
                "Firewalled ({0}): {1}",
                Firewall.List.Count,
                string.Join(", ", Firewall.List));

            from.SendMessage("Remove one with [Unfirewall <address | range | pattern>.");
        }
    }
}
