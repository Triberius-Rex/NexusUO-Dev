using System;
using Server.Mobiles;
using Server.Accounting;

namespace Server.Items
{
    public class ConclaveTicketMachine : Item
    {
        private int m_ActiveRound;

        [CommandProperty(AccessLevel.GameMaster)]
        public int ActiveRound
        {
            get => m_ActiveRound;
            set { m_ActiveRound = value; Name = $"Lottery Dispenser - Active: Night {m_ActiveRound}"; InvalidateProperties(); }
        }

        [Constructable]
        public ConclaveTicketMachine() : base(0x18DB)
        {
            m_ActiveRound = 1; // Default to Night 1
            Name = "Lottery Dispenser - Active: Night 1";
            Movable = false;
            Hue = 1150;
        }

        public ConclaveTicketMachine(Serial serial) : base(serial) { }

        public override void OnDoubleClick(Mobile from)
        {
            if (from == null || from.Backpack == null) return;
            if (!from.InRange(GetWorldLocation(), 2)) { from.SendLocalizedMessage(500446); return; }

            Account acct = from.Account as Account;
            if (acct != null && acct.GetTag("WonLaunchCastle") == "true")
            {
                from.SendMessage(0x22, "The dispenser locks up. This account has already claimed a Grand Castle prize during a previous drawing.");
                from.PlaySound(0x5C);
                return;
            }

            foreach (Item item in from.Backpack.Items)
            {
                if (item is ConclaveLotteryTicket t && t.DrawingRound == m_ActiveRound)
                {
                    from.SendMessage(0x22, $"The dispenser clicks. You already hold a ticket for Night {m_ActiveRound}.");
                    from.PlaySound(0x5C);
                    return;
                }
            }

            ConclaveLotteryTicket newTicket = new ConclaveLotteryTicket(m_ActiveRound);
            if (from.Backpack.TryDropItem(from, newTicket, false))
            {
                from.SendMessage(0x55, $"A ticket scroll for Night {m_ActiveRound} slides into your pack.");
                from.PlaySound(0x241);
            }
            else
            {
                newTicket.Delete();
                from.SendLocalizedMessage(1156846);
            }
        }

        // =========================================================================
        // THE TACTILE DRAWING DRAG-AND-DROP INTERCEPT
        // Drop the winning lottery scroll onto the console to tag the account
        // and trigger server-wide victory announcements automatically.
        // =========================================================================
        public override bool OnDragDrop(Mobile from, Item dropped)
        {
            if (from == null || from.AccessLevel < AccessLevel.GameMaster)
                return false;

            if (dropped is ConclaveLotteryTicket ticket)
            {
                if (string.IsNullOrEmpty(ticket.ClaimedAccount) || string.IsNullOrEmpty(ticket.ClaimedPlayer))
                {
                    from.SendMessage(0x22, "This ticket was never registered or signed with a player's essence.");
                    return false;
                }

                Account acct = Accounts.GetAccount(ticket.ClaimedAccount) as Account;
                
                if (acct != null)
                {
                    acct.SetTag("WonLaunchCastle", "true");

                    string victoryMessage = $"[Conclave Drawing]: {ticket.ClaimedPlayer} has won a Grand Castle Giveaway prize for Night {ticket.DrawingRound}!";
                    World.Broadcast(0x3F, true, victoryMessage);

                    Effects.PlaySound(GetWorldLocation(), Map, 0x5B5); // Heavenly chime
                    from.SendMessage(0x55, $"Successfully processed drawing. {ticket.ClaimedPlayer}'s account has been flagged.");
                    
                    ticket.Delete();
                    return true;
                }
            }

            from.SendMessage(0x22, "The machine rejects that item. You must drop a signed Conclave Lottery Ticket.");
            return false;
        }

        // =========================================================================
        // ⭐ THE PERFECTLY ALIGNED SERIALIZATION BLOCK
        // Restores the original base write/read indices to match your index save state.
        // =========================================================================
        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0); // Version 0
            writer.Write(m_ActiveRound);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            int version = reader.ReadInt();
            m_ActiveRound = reader.ReadInt();
        }
    }
}
