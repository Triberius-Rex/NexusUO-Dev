using System;
using Server.Mobiles;
using Server.Accounting;

namespace Server.Items
{
    public class ConclaveLotteryTicket : Item
    {
        private string m_ClaimedAccount;
        private string m_ClaimedPlayer;
        private int m_DrawingRound; // Tracks Night 1 vs Night 2

        [CommandProperty(AccessLevel.GameMaster)]
        public string ClaimedAccount
        {
            get => m_ClaimedAccount;
            set { m_ClaimedAccount = value; InvalidateProperties(); }
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public string ClaimedPlayer
        {
            get => m_ClaimedPlayer;
            set { m_ClaimedPlayer = value; InvalidateProperties(); }
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public int DrawingRound
        {
            get => m_DrawingRound;
            set { m_DrawingRound = value; InvalidateProperties(); }
        }

        [Constructable]
        public ConclaveLotteryTicket() : this(1) { }

        [Constructable]
        public ConclaveLotteryTicket(int round) : base(0x14F0)
        {
            m_DrawingRound = round;
            Name = $"Lord Broch's Grand Lottery Ticket - Night {m_DrawingRound}";
            Weight = 0.1;
            Hue = round == 1 ? 1153 : 1150; // White for Night 1, Gold for Night 2
            LootType = LootType.Blessed;
        }

        public ConclaveLotteryTicket(Serial serial) : base(serial) { }

        public override void AddNameProperties(ObjectPropertyList list)
        {
            base.AddNameProperties(list);
            if (!string.IsNullOrEmpty(m_ClaimedPlayer))
                list.Add($"[Registered: {m_ClaimedPlayer} - Night {m_DrawingRound}]");
            else
                list.Add($"[Unregistered - Double-Click for Night {m_DrawingRound}]");
        }

        public override void OnDoubleClick(Mobile from)
        {
            if (from == null || from.Backpack == null) return;
            if (!IsChildOf(from.Backpack)) { from.SendLocalizedMessage(1042001); return; }
            if (!string.IsNullOrEmpty(m_ClaimedAccount)) { from.SendMessage(0x22, "This token has already been sealed."); return; }

            Account acct = from.Account as Account;
            if (acct == null) return;

            foreach (Item item in from.Backpack.Items)
            {
                if (item is ConclaveLotteryTicket ticket && ticket.ClaimedAccount == acct.Username && ticket.DrawingRound == m_DrawingRound)
                {
                    from.SendMessage(0x22, $"Violation: Your account has already claimed an entry for Night {m_DrawingRound}.");
                    return;
                }
            }

            ClaimedAccount = acct.Username;
            ClaimedPlayer = from.Name;
            from.SendMessage(0x55, $"Success: Your essence is fused to Night {m_DrawingRound}'s drawing.");
            from.PlaySound(0x5B5);
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(1); // Version
            writer.Write(m_ClaimedAccount);
            writer.Write(m_ClaimedPlayer);
            writer.Write(m_DrawingRound);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            int version = reader.ReadInt();
            m_ClaimedAccount = reader.ReadString();
            m_ClaimedPlayer = reader.ReadString();
            m_DrawingRound = reader.ReadInt();
        }
    }
}
