// Based on reworked elements from the Heritage Sovereign System by Dan Tasar at TrueUO.com

using System;
using System.Collections.Generic;
using Server;
using Server.Mobiles;
using Server.Items;

namespace Server.Items
{
    // ============================
    //  HERITAGE SOVEREIGN ITEM
    // ============================
    public class HeritageSovereign : Item
    {
        [Constructable]
        public HeritageSovereign() : this(1)
        {
        }

        [Constructable]
        public HeritageSovereign(int amount) : base(0x14EF) // ORIGINAL ITEM ID
        {
            LootType = LootType.Cursed;
            Hue = 2713; // ORIGINAL HUE
            Stackable = true;
            Amount = amount;

            UpdateName();
        }

        public static bool CanSearch(Mobile m)
        {
            return m != null && m.Region.GetLogoutDelay(m) <= TimeSpan.Zero;
        }

        // TRUE TRADITIONAL SERIALIZATION CONSTRUCTOR
        public HeritageSovereign(Serial serial) : base(serial)
        {
        }

        private void UpdateName()
        {
            if (Amount == 1)
                Name = "This dirty, crumpled paper appears to be a voucher good for 1 Sovereign store credit";
            else
                Name = $"This dirty, crumpled paper appears to be a voucher good for {Amount} Sovereign store credits";
        }

        protected override void OnAmountChange(int oldValue)
        {
            base.OnAmountChange(oldValue);
            UpdateName();
        }

        public override void AddNameProperty(ObjectPropertyList list)
        {
            list.Add(Name);
        }

        public override void GetProperties(ObjectPropertyList list)
        {
            base.GetProperties(list);

            list.Add("Reward Currency");
            list.Add("Double Click: Deposit to your virtual wallet");
        }

        public override double DefaultWeight => (Core.Expansion >= Expansion.ML ? (0.01 / 3) : 0.01);

        public override void OnDoubleClick(Mobile from)
        {
            if (from == null || from.Deleted)
                return;

            if (from.AccessLevel < AccessLevel.Counselor && !CanSearch(from))
            {
                from.SendLocalizedMessage(1156586);
                return;
            }
            else if (!IsChildOf(from.Backpack))
            {
                from.SendLocalizedMessage(1042001); // Must be in pack
                return;
            }
            else if (from is PlayerMobile pm)
            {
                pm.DepositSovereigns(Amount);
                Delete();

                from.SendMessage("Your Sovereigns have been added to your virtual wallet. Visit the UO Store to view and spend your Sovereigns");
            }
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);
            writer.Write(0);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);
            int version = reader.ReadInt();
            UpdateName();
        }
    }
}

namespace Server.CustomSystems
{
    // =========================================================================
    //  LOOT SYSTEM - ENGINE RE-WELD FOR THE FORGING
    // =========================================================================
    public static class StoreCurrencyLootSystem
    {
        public static void Initialize()
        {
            // Core entry validation hooks
        }

        public static void OnCreatureDeath(Mobile creature, Mobile killer, Container corpse)
        {
            if (creature == null || corpse == null || corpse.Deleted)
                return;

            BaseCreature c = creature as BaseCreature;

            // 1. Safety Filters (Target non-player monsters, filter summons and pets)
            if (c == null || c.Player || c.Summoned || c.Controlled)
                return;

            // 2. Build the Eligible Player Damage Pool
            List<PlayerMobile> eligiblePlayers = new List<PlayerMobile>();

            if (c.DamageEntries != null)
            {
                foreach (DamageEntry de in c.DamageEntries)
                {
                    Mobile damager = de.Damager;
                    if (damager == null) continue;

                    if (damager is BaseCreature bc && bc.Controlled && bc.ControlMaster is PlayerMobile pmMaster)
                        damager = pmMaster;

                    if (damager is PlayerMobile pm && pm.Alive && !eligiblePlayers.Contains(pm))
                        eligiblePlayers.Add(pm);
                }
            }

            if (eligiblePlayers.Count == 0 && killer != null)
            {
                Mobile k = killer;
                if (k is BaseCreature bc && bc.Controlled && bc.ControlMaster is PlayerMobile pmMaster)
                    k = pmMaster;

                if (k is PlayerMobile pm)
                    eligiblePlayers.Add(pm);
            }

            if (eligiblePlayers.Count == 0)
                return;

            // Select active loot recipient
            PlayerMobile targetWinner = eligiblePlayers[Utility.Random(eligiblePlayers.Count)];

            // =========================================================================
            // 🛡️ THE FORGING HARDENED ECONOMY REGISTRY — SOVEREIGN ENGINE
            // Forces 100% drop rate EXCLUSIVELY on Felucca Champion Spawn Bosses.
            // All Peerless, Trammel Champs, and standard mobs require a 10% drop roll.
            // =========================================================================

            // 1. Separate Champions from standard high-HP Peerless/Custom Bosses
            bool isChampBoss = (c is BaseChampion) || (c.GetType().IsSubclassOf(typeof(BaseChampion)));
            
            bool isPeerlessOrCustom = (c.GetType().Namespace != null && c.GetType().Namespace.Contains("Server.Engines.Peerless")) ||
                                      (c.HitsMax >= 25000); // Fail-safe fallback catch for massive custom bosses

            bool isEndgameBoss = isChampBoss || isPeerlessOrCustom;

            // 2. ⭐ THE CRITICAL EXCLUSION FILTER: Only Felucca Champions bypass the 10% gate
            bool bypassDropRoll = isChampBoss && (c.Map == Map.Felucca);

            if (!bypassDropRoll)
            {
                // Strict 10% flat calculation applied globally to standard mobs,
                // out-of-facet champions, and all Peerless/endgame bosses.
                if (Utility.RandomDouble() > 0.10)
                    return; // Aborts execution. Fails the 10% economic drop lottery.
            }

            // =========================================================================
            // 3. HARDENED HEALTH POOL SCALING MATRIX FOR THE FORGING
            // Disqualifies all trash spawns under 500 Max HP completely (No Rewards)
            // =========================================================================
            int maxHits = c.HitsMax;
            int baseReward = 0;

            if (isChampBoss && c.Map == Map.Felucca)
            {
                baseReward = 100; // Guaranteed reward amount for Felucca Champions
            }
            else
            {
                // --- THE HARD 500 HP ECONOMY FLOOR ---
                // Completely disqualifies any minor world creature under 500 HP
                if (maxHits < 500)
                {
                    return; // Aborts execution immediately. Trash mobs drop 0 tokens.
                }
                
                // Scaled Progression Tiers applied to standard monsters and non-Felucca bosses
                if (maxHits >= 500 && maxHits < 1000)
                    baseReward = 5;   // Drakes, Ogre Lords, Liches, Efreet
                else if (maxHits >= 1000 && maxHits < 5000)
                    baseReward = 10;  // Dragons, Blood Elementals, Succubi, Ice Fiends
                else if (maxHits >= 5000 && maxHits < 10000)
                    baseReward = 25;  // Ancient Wyrms, Balrons, Shadow Iron Elementals
                else // 10,000 HP and higher heavy world bosses, Trammel Champions, or Peerless monsters
                    baseReward = 50;
            }

            if (baseReward == 0)
                return;

            // 4. Double Reward Evaluation Checked against player luck values
            double doubleChance = 0.01;
            double playerLuck = Math.Max(0, targetWinner.Luck);
            double luckFactor = playerLuck / 2500.0;

            if (luckFactor > 1.0)
                luckFactor = 1.0;

            doubleChance += (luckFactor * 0.09);

            // Block Peerless and Champions from doubling to protect shard stability
            if (!isEndgameBoss && Utility.RandomDouble() <= doubleChance)
            {
                baseReward *= 2;
                targetWinner.PlaySound(0x5B6);

                string percentDisplay = (doubleChance * 100.0).ToString("F1");
                targetWinner.SendMessage(0x35, $"Your Luck ({percentDisplay}% chance) triggered a double reward drop! ({baseReward} Sovereigns)");
            }
            else
            {
                targetWinner.SendMessage(0x59, "You notice a strange note shifting inside the monster's remains...");
            }

            // 5. Inject the Voucher directly into the physical corpse container
            corpse.DropItem(new HeritageSovereign(baseReward));
        }
    }
}
