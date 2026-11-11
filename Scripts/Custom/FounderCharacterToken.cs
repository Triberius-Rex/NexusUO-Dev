using Server.Gumps;
using Server.Mobiles;
using Server.Accounting; // Required for master Account reference mapping
using System;

namespace Server.Items
{
    // =========================================================================
    // ⭐ THE FORGING — SECURE INHERITED ACCOUNT-BOUND FOUNDERS TOKEN
    // Inherits MythicCharacterToken directly to bypass strict type conversion walls
    // =========================================================================
    public class FoundersCharacterToken : MythicCharacterToken
    {
        private string m_AccountOwner = string.Empty;
        private bool m_IsAccountBoundCampaignItem = false; // Default: 100% open and tradeable

        [CommandProperty(AccessLevel.GameMaster)]
        public string AccountOwner
        {
            get => m_AccountOwner;
            set { m_AccountOwner = value; InvalidateProperties(); }
        }

        [CommandProperty(AccessLevel.GameMaster)]
        public bool IsAccountBound
        {
            get => m_IsAccountBoundCampaignItem;
            set { m_IsAccountBoundCampaignItem = value; InvalidateProperties(); }
        }

        [Constructable]
        public FoundersCharacterToken() : base()
        {
            LootType = LootType.Blessed;
            m_AccountOwner = string.Empty;
            m_IsAccountBoundCampaignItem = false;
        }

        public FoundersCharacterToken(bool forceAccountBound) : base()
        {
            LootType = LootType.Blessed;
            m_AccountOwner = string.Empty;
            m_IsAccountBoundCampaignItem = forceAccountBound;
        }

        public override void OnDoubleClick(Mobile m)
        {
            if (m == null || m.Deleted) return;

            if (m is PlayerMobile mobile && IsChildOf(mobile.Backpack))
            {
                Account acct = mobile.Account as Account;
                if (acct == null)
                {
                    mobile.SendMessage(0x22, "System Error: Master account profile could not be verified.");
                    return;
                }

                // 🛡️ THE ACCOUNT BINDING VERIFICATION PASS
                if (m_IsAccountBoundCampaignItem)
                {
                    if (string.IsNullOrEmpty(m_AccountOwner))
                    {
                        m_AccountOwner = acct.Username;
                        InvalidateProperties();
                        mobile.SendMessage(0x59, $"This token has been permanently hard-locked to your account: {m_AccountOwner}");
                    }
                    else if (m_AccountOwner != acct.Username && mobile.AccessLevel == AccessLevel.Player)
                    {
                        mobile.SendMessage(0x22, $"This asset is bound to another account and cannot be used by you.");
                        return;
                    }
                }

                if (mobile.Skills.Total > 2000)
                {
                    mobile.SendLocalizedMessage(1152368); // Over 200 skill points error
                }
                else
                {
                    // ⭐ FIXED VIA INHERITANCE:
                    // Because this class now inherits from MythicCharacterToken, 
                    // 'this' passes cleanly into the constructor with zero conversion crashes!
                    mobile.CloseGump(typeof(MythicCharacterToken.MythicCharacterGump));
                    BaseGump.SendGump(new MythicCharacterToken.MythicCharacterGump(mobile, this));
                }
            }
            else
            {
                m.SendMessage(0x22, "The promotional token must rest directly inside your backpack to initialize.");
            }
        }

               // =========================================================================
        // ⭐ SINGLE-ITEM MOVE SECURITY GUMP PASS
        // Captures a direct click-and-drag out of the box grid layout instantly
        // =========================================================================
        public override void OnAdded(object parent)
        {
            base.OnAdded(parent);

            if (!m_IsAccountBoundCampaignItem) 
                return;

            if (string.IsNullOrEmpty(m_AccountOwner) && !World.Loading)
            {
                Mobile rootMobile = this.RootParent as Mobile;
                if (rootMobile != null && rootMobile.Account is Account acct)
                {
                    m_AccountOwner = acct.Username;
                    this.InvalidateProperties();
                    Console.WriteLine($"[Token Security Link]: Direct drag-drop locked token {this.Serial} to account '{m_AccountOwner}'.");
                }
            }
        }
        // =========================================================================
        // ⭐ THE FORGING — DYNAMIC ACCOUNT BOUND PROPERTIES OVERRIDE
        // Appends clear visual text parameters to the item's hover tooltip list
        // =========================================================================
        public override void GetProperties(ObjectPropertyList list)
        {
            // First, load all the default promotional token text layers from the parent class
            base.GetProperties(list);
            
            // If this specific token instance was flagged to be an account-bound campaign piece
            if (m_IsAccountBoundCampaignItem)
            {
                if (!string.IsNullOrEmpty(m_AccountOwner))
                {
                    // Baseline notification tracker before the item is initially dropped or claimed
                    list.Add("[Account Bound]");
                }
            }
        }

        public FoundersCharacterToken(Serial serial) : base(serial)
        {
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0); // Version tracking map
            writer.Write((string)m_AccountOwner);
            writer.Write((bool)m_IsAccountBoundCampaignItem);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            int version = reader.ReadInt();
            m_AccountOwner = reader.ReadString();
            m_IsAccountBoundCampaignItem = reader.ReadBool();
        }
    }
}
