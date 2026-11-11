using System;
using Server.Mobiles;
using Server.Gumps;
using Server.Prompts;
using Server.Engines.CommunicationCrystals;

namespace Server.Items
{
    public enum CrystalMode
    {
        Dual,
        BroadcastOnly,
        ReceiveOnly
    }

    public class CommunicationCrystal : Item
    {
        private int m_Frequency;
        private bool m_Active;
        private CrystalMode m_Mode;
        private bool m_AppendName;

        [CommandProperty(AccessLevel.GameMaster)]
        public int Frequency
        {
            get => m_Frequency;
            set { m_Frequency = value; InvalidateProperties(); }
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public bool Active
        {
            get => m_Active;
            set { m_Active = value; InvalidateProperties(); }
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public CrystalMode Mode
        {
            get => m_Mode;
            set { m_Mode = value; InvalidateProperties(); }
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public bool AppendName
        {
            get => m_AppendName;
            set { m_AppendName = value; InvalidateProperties(); }
        }

        [Constructable]
        public CommunicationCrystal() : base(0x1ECD)
        {
            Name = "Staff Communication Crystal";
            Weight = 1.0;
            m_Frequency = 1;
            m_Active = false;
            m_Mode = CrystalMode.Dual;
            m_AppendName = true;
            Hue = 1150; // Chaos Gold administrative authority tint

            // ⭐ FIXED: Removed the invalid base.AccessLevel compiler trap entirely. 
            // Security is cleanly and tightly enforced via the OnDoubleClick shield below.
            
            CrystalRouter.RegisterCrystal(this);
        }

        public CommunicationCrystal(Serial serial) : base(serial) { }

        public override void OnDelete()
        {
            CrystalRouter.UnregisterCrystal(this);
            base.OnDelete();
        }

        public override void AddNameProperties(ObjectPropertyList list)
        {
            base.AddNameProperties(list);
            list.Add("[Staff Command Tool]");
            list.Add($"[Channel: {m_Frequency}]");
            
            string modeDesc = m_Mode == CrystalMode.Dual ? "Dual (Tx/Rx)" : m_Mode == CrystalMode.BroadcastOnly ? "Broadcast Only" : "Receive Only";
            list.Add($"[Mode: {modeDesc}]");
            list.Add($"[Append Name: {(m_AppendName ? "Yes" : "No")}]");
            list.Add(m_Active ? "[Status: Active]" : "[Status: Inactive]");
        }

        public override void OnDoubleClick(Mobile from)
        {
            if (from == null || !(from is PlayerMobile pm)) return;

            // =========================================================================
            // ⭐ THE MASTER STAFF SECURITY SHIELD
            // Enforces the Game Master boundary instantly upon double-click interaction
            // =========================================================================
            if (from.AccessLevel < AccessLevel.GameMaster)
            {
                from.SendMessage(0x22, "This crystalline artifact does not resonate with your mortal energy.");
                from.PlaySound(0x5C);
                return;
            }

            if (!IsChildOf(from.Backpack) && Parent != from)
            {
                from.SendLocalizedMessage(1042001); // That must be in your pack.
                return;
            }

            pm.CloseGump(typeof(CrystalControlGump));
            BaseGump.SendGump(new CrystalControlGump(pm, this));
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(1); // Version

            writer.Write(m_Frequency);
            writer.Write(m_Active);
            writer.Write((int)m_Mode);
            writer.Write(m_AppendName);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            int version = reader.ReadInt();

            m_Frequency = reader.ReadInt();
            m_Active = reader.ReadBool();
            m_Mode = (CrystalMode)reader.ReadInt();
            
            if (version >= 1)
                m_AppendName = reader.ReadBool();
            else
                m_AppendName = true;

            CrystalRouter.RegisterCrystal(this);
        }
    }

    public class CrystalControlGump : BaseGump
    {
        private readonly CommunicationCrystal m_Crystal;

        public CrystalControlGump(PlayerMobile pm, CommunicationCrystal crystal) : base(pm, 150, 150)
        {
            m_Crystal = crystal;
        }

        public override void AddGumpLayout()
        {
            AddBackground(0, 0, 290, 290, 0x9C40);
            AddLabel(35, 15, 1153, "Staff Configuration");

            AddLabel(30, 50, 1153, $"Current Channel: {m_Crystal.Frequency}");
            AddButton(175, 48, 0x9C52, 0x9C5C, 1, GumpButtonType.Reply, 0);

            AddLabel(30, 80, 1153, "Active State:");
            AddButton(140, 78, m_Crystal.Active ? 0x9C5F : 0x9C55, 0x9C5F, 2, GumpButtonType.Reply, 0);
            AddLabel(175, 80, m_Crystal.Active ? 0x55 : 0x22, m_Crystal.Active ? "ON" : "OFF");

            AddLabel(30, 110, 1153, "Append Name:");
            AddButton(140, 108, m_Crystal.AppendName ? 0x9C5F : 0x9C55, 0x9C5F, 6, GumpButtonType.Reply, 0);
            AddLabel(175, 110, m_Crystal.AppendName ? 0x55 : 0x25, m_Crystal.AppendName ? "YES" : "NO");

            AddLabel(30, 150, 1150, "Select Tuning Filters:");
            
            AddButton(30, 180, m_Crystal.Mode == CrystalMode.Dual ? 0x9C4F : 0x9C4E, 0x9C4F, 3, GumpButtonType.Reply, 0);
            AddLabel(60, 178, 1153, "Dual (Send / Recv)");

            AddButton(30, 210, m_Crystal.Mode == CrystalMode.BroadcastOnly ? 0x9C4F : 0x9C4E, 0x9C4F, 4, GumpButtonType.Reply, 0);
            AddLabel(60, 208, 1153, "Broadcast (Mute Box)");

            AddButton(30, 240, m_Crystal.Mode == CrystalMode.ReceiveOnly ? 0x9C4F : 0x9C4E, 0x9C4F, 5, GumpButtonType.Reply, 0);
            AddLabel(60, 238, 1153, "Listen (Silent mic)");
        }

        public override void OnResponse(RelayInfo info)
        {
            if (User == null || m_Crystal == null || m_Crystal.Deleted) return;
            if (User.AccessLevel < AccessLevel.GameMaster) return;

            switch (info.ButtonID)
            {
                case 1:
                    User.SendMessage(0x55, "Enter a frequency channel number (1 - 999):");
                    User.Prompt = new DynamicTunePrompt(m_Crystal);
                    break;

                case 2:
                    m_Crystal.Active = !m_Crystal.Active;
                    User.PlaySound(m_Crystal.Active ? 0x1F2 : 0x3C4);
                    BaseGump.SendGump(new CrystalControlGump(User as PlayerMobile, m_Crystal));
                    break;

                case 3:
                    m_Crystal.Mode = CrystalMode.Dual; User.PlaySound(0x4A6);
                    BaseGump.SendGump(new CrystalControlGump(User as PlayerMobile, m_Crystal));
                    break;

                case 4:
                    m_Crystal.Mode = CrystalMode.BroadcastOnly; User.PlaySound(0x4A6);
                    BaseGump.SendGump(new CrystalControlGump(User as PlayerMobile, m_Crystal));
                    break;

                case 5:
                    m_Crystal.Mode = CrystalMode.ReceiveOnly; User.PlaySound(0x4A6);
                    BaseGump.SendGump(new CrystalControlGump(User as PlayerMobile, m_Crystal));
                    break;

                case 6:
                    m_Crystal.AppendName = !m_Crystal.AppendName;
                    User.PlaySound(0x4A6);
                    BaseGump.SendGump(new CrystalControlGump(User as PlayerMobile, m_Crystal));
                    break;
            }
        }
    }

    public class DynamicTunePrompt : Prompt
    {
        private readonly CommunicationCrystal m_Crystal;
        public DynamicTunePrompt(CommunicationCrystal c) { m_Crystal = c; }

        public override void OnResponse(Mobile from, string text)
        {
            if (from == null || m_Crystal == null || m_Crystal.Deleted) return;
            if (from.AccessLevel < AccessLevel.GameMaster) return;

            int freq = Utility.ToInt32(text);

            if (freq >= 1 && freq <= 999)
            {
                m_Crystal.Frequency = freq;
                from.SendMessage(0x55, $"Crystal core aligned onto frequency channel: {freq}");
                from.PlaySound(0x1F2);
            }
            else from.SendMessage(0x22, "Tuning failure: Channels scale strictly between 1 and 999.");

            if (from is PlayerMobile pm) BaseGump.SendGump(new CrystalControlGump(pm, m_Crystal));
        }
    }
}
