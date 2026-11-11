using System;
using System.Collections.Generic;
using Server.Mobiles;

namespace Server.Items
{
    public class ConclaveLotteryBox : LockableContainer
    {
        [Constructable]
        public ConclaveLotteryBox() : base(0x0E80) // Graphic: ⭐ FIXED - Swapped to 0x0E80 Golden Metal Box Art
        {
            Name = "Lord Broch's Secure Conclave Lottery Box";
            Movable = false; // Locks to the world grid automatically upon placement
            Hue = 0; // Natural golden brass tint from the raw UO art asset file
            Locked = true; // Blocks standard double-click container opening loops globally
        }

        public ConclaveLotteryBox(Serial serial) : base(serial) { }

        // =========================================================================
        // OWNER-EXCLUSIVE DRAWING MECHANIC
        // Double-clicking the box pulls ONE random ticket and drops it in your pack.
        // Stripped of version switches since you plan to replace the box each round.
        // =========================================================================
        public override void OnDoubleClick(Mobile from)
        {
            if (from == null) return;

            // Strict Owner Shield: Blocks standard players and lower staff tiers completely
            if (from.AccessLevel < AccessLevel.Owner)
            {
                from.SendMessage(0x22, "The lottery box is securely sealed by the Regent's magical ward.");
                return;
            }

            if (!from.InRange(GetWorldLocation(), 2))
            {
                from.SendLocalizedMessage(500446); // That is too far away.
                return;
            }

            // Gather all valid, signed lottery tickets currently resting inside the box
            List<ConclaveLotteryTicket> ticketPool = new List<ConclaveLotteryTicket>();
            
            foreach (Item item in Items)
            {
                if (item is ConclaveLotteryTicket ticket)
                {
                    ticketPool.Add(ticket);
                }
            }

            if (ticketPool.Count == 0)
            {
                from.SendMessage(0x22, "The lottery box is currently empty.");
                return;
            }

            // Select exactly one random ticket from the gathered pool array natively
            int randomIndex = Utility.Random(ticketPool.Count);
            ConclaveLotteryTicket drawnTicket = ticketPool[randomIndex];

            if (from.Backpack != null && from.Backpack.TryDropItem(from, drawnTicket, false))
            {
                from.SendMessage(0x55, $"[Drawing]: You have randomly drawn a ticket out of the pool ({ticketPool.Count} entries remaining).");
                from.PlaySound(0x5C0); // Scroll rustling/parchment sound effect
            }
            else
            {
                from.SendMessage(0x22, "Your backpack is too full to receive the drawn ticket.");
            }
        }

        // Handle item drops onto the box cleanly
        public override bool OnDragDrop(Mobile from, Item dropped)
        {
            if (from == null || dropped == null) return false;

            if (dropped is ConclaveLotteryTicket ticket)
            {
                if (string.IsNullOrEmpty(ticket.ClaimedAccount) || string.IsNullOrEmpty(ticket.ClaimedPlayer))
                {
                    from.SendMessage(0x22, "You cannot submit an unregistered ticket. Infuse it with your essence first.");
                    return false;
                }

                // Accept the ticket cleanly and internalize it into the container pool
                DropItem(ticket);
                from.SendMessage(0x55, "Your ticket scroll clatters into the locked box. Your entry is officially registered.");
                from.PlaySound(0x42); // Iron gate/heavy latch clicking sound effect
                return true;
            }

            from.SendMessage(0x22, "This box only accepts registered Conclave Lottery Tickets.");
            return false;
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0); // Version
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            reader.ReadInt();
        }
    }
}
