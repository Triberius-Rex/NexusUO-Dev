using System;
using Server;
using Server.Items;
using Server.Mobiles;

namespace Server.Items
{
    // =========================================================================
    // ⭐ THE FORGING — WEIGHTED RARE FOUNDER PROMO BOX
    // Fixed Constructor Race Conditions to Guarantee Token Account Binding
    // =========================================================================
    public class FounderPromoBox : GiftBox
    {
        private string m_BoxRarityTier = "Rare Neon";

        [Constructable]
        public FounderPromoBox()
            : this(1)
        {
        }

        [Constructable]
        public FounderPromoBox(int amount)
        {
            Name = "The Forging: Official Founder Pack";

            // Roll a precision floating-point decimal between 0.0 and 1.0
            double diceRoll = Utility.RandomDouble();
            int selectedHue = 0;

            // 🎲 THE WEIGHTED PROBABILITY MATRICES
            if (diceRoll <= 0.10)
            {
                // ✨ TIER 3: LEGENDARY ULTRA RARES (10% Absolute Selection Chance)
                // Split 50/50 between your personal Ice White (0x481) and Blaze (0x489)!
                if (Utility.RandomBool())
                {
                    selectedHue = 0x481; // Ice White
                    m_BoxRarityTier = "Legendary Ice";
                }
                else
                {
                    selectedHue = 0x489; // Blaze Neon (1161)
                    m_BoxRarityTier = "Legendary Blaze";
                }
            }
            else if (diceRoll > 0.10 && diceRoll <= 0.30)
            {
                // 💎 TIER 2: EPIC METALLICS (20% Absolute Selection Chance)
                // Polished Bronze (0x7A), Hunter Forest (0x55), Deep Charcoal (0x4AA)
                int[] epicHues = new int[] { 0x7A, 0x55, 0x4AA };
                selectedHue = epicHues[Utility.Random(epicHues.Length)];
                m_BoxRarityTier = "Epic Metallic";
            }
            else
            {
                // 🪵 TIER 1: RARE NEONS (70% Absolute Selection Chance)
                // Neon Purple (0x5B), Neon Blue (0x5D), Blood Crimson (0x21)
                int[] rareHues = new int[] { 0x5B, 0x5D, 0x21, 0x11D };
                selectedHue = rareHues[Utility.Random(rareHues.Length)];
                m_BoxRarityTier = "Rare Neon";
            }

            // 🛡️ THE FAIL-SAFE ELSE BLOCK
            if (selectedHue <= 0)
            {
                selectedHue = 0x4AA;
                m_BoxRarityTier = "Epic Metallic";
            }

            // Crush the base container hue 0 reset bugs cleanly
            this.Hue = selectedHue;

            // 1. Drop standard un-bound rewards safely inside the container layout
            DropItem(new EtherealHorse()); 
            DropItem(new FounderTitleDeed());           

            // 2. ⭐ THE POST-CONSTRUCTOR DEEP LOCK ENFORCEMENT
            // Instantiate the inherited token into a local memory reference pointer
            FoundersCharacterToken campaignToken = new FoundersCharacterToken();

            // Explicitly force your campaign tracking properties to True 
            // AFTER all parent class initialization loops have fully concluded!
            campaignToken.IsAccountBound = true;

            // Drop the configured, locked token directly inside the gift box container space
            DropItem(campaignToken);
        }
        public override void AddNameProperties(ObjectPropertyList list)
        {
            base.AddNameProperties(list);
            
            list.Add("Welcome to the Forging.");
        }

        public FounderPromoBox(Serial serial)
            : base(serial)
        {
        }
        // =========================================================================
        // ⭐ THE FORGING — SECURE CONTAINER ARRIVAL SCANNER
        // Fires automatically when the entire box lands inside a character's pack.
        // Sweeps internal slots to force-bind the token to the box claimer instantly!
        // =========================================================================
        public override void OnAdded(object parent)
        {
            base.OnAdded(parent);

            // Ignore initial world boot memory loads
            if (World.Loading) 
                return;

            // Leverage RootParent to find the ultimate character holding this box bundle
            Mobile rootMobile = this.RootParent as Mobile;
            if (rootMobile != null && rootMobile.Account is Server.Accounting.Account acct)
            {
                // Sweep the container items array to find your custom token
                foreach (Item item in this.Items)
                {
                    if (item is FoundersCharacterToken campaignToken)
                    {
                        // If the token inside hasn't been stamped yet, lock it down permanently
                        if (string.IsNullOrEmpty(campaignToken.AccountOwner))
                        {
                            campaignToken.AccountOwner = acct.Username;
                            campaignToken.InvalidateProperties();
                            
                            Console.WriteLine($"[Box Security Link]: Securely locked nested token {campaignToken.Serial} to master account '{acct.Username}' via Box Container Arrival.");
                        }
                    }
                }
            }
        }
      
        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0); // version
            writer.Write((string)m_BoxRarityTier); 
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            int version = reader.ReadInt();
            m_BoxRarityTier = reader.ReadString();
        }
    }
}

