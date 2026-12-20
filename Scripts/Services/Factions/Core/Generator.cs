using System;
using System.Collections.Generic;
using Server.Commands;
using Server.Mobiles;
using Server.Ethics;
using System.Linq;

namespace Server.Factions
{
    public class Generator
    {
        public static void Initialize()
        {
            CommandSystem.Register("GenerateFactions", AccessLevel.Administrator, new CommandEventHandler(GenerateFactions_OnCommand));
            CommandSystem.Register("DeleteFactions", AccessLevel.Administrator, new CommandEventHandler(DeleteFactions_OnCommand));
        }

        // Undoes the faction system: world objects, spawns, carried faction items,
        // membership, town ownership, treasuries, elections and ethics state.
        // Returns the number of items and creatures deleted.
        public static int RemoveFactions()
        {
            int removed = 0;

            // 1. Towns: release ownership (this removes hired guards and vendors), clear treasuries and posts.
            List<Town> towns = Town.Towns;

            for (int i = 0; i < towns.Count; ++i)
            {
                Town town = towns[i];

                town.Owner = null;
                town.Silver = 0;
                town.Tax = 0;
                town.LastTaxChange = DateTime.MinValue;
                town.LastIncome = DateTime.MinValue;
                town.Sheriff = null;
                town.Finance = null;

                List<VendorList> vendorLists = town.VendorLists;

                if (vendorLists != null)
                {
                    for (int j = 0; j < vendorLists.Count; ++j)
                    {
                        List<BaseFactionVendor> vendors = vendorLists[j].Vendors;

                        for (int k = vendors.Count - 1; k >= 0; --k)
                        {
                            if (!vendors[k].Deleted)
                            {
                                vendors[k].Delete();
                                removed++;
                            }
                        }
                    }
                }

                List<GuardList> guardLists = town.GuardLists;

                if (guardLists != null)
                {
                    for (int j = 0; j < guardLists.Count; ++j)
                    {
                        List<BaseFactionGuard> guards = guardLists[j].Guards;

                        for (int k = guards.Count - 1; k >= 0; --k)
                        {
                            if (!guards[k].Deleted)
                            {
                                guards[k].Delete();
                                removed++;
                            }
                        }
                    }
                }
            }

            // 2. Factions: remove every member, release faction items, delete traps, reset leadership and election.
            List<Faction> factions = Faction.Factions;

            for (int i = 0; i < factions.Count; ++i)
            {
                Faction faction = factions[i];

                List<PlayerState> members = new List<PlayerState>(faction.Members);

                for (int j = 0; j < members.Count; ++j)
                {
                    Mobile mob = members[j].Mobile;

                    if (mob != null)
                    {
                        faction.RemoveMember(mob);
                        removed++;
                    }
                }

                faction.Members.Clear();
                faction.ZeroRankOffset = 0;
                faction.Commander = null;
                faction.Silver = 0;
                faction.Tithe = 50;

                List<FactionItem> factionItems = new List<FactionItem>(faction.State.FactionItems);

                for (int j = 0; j < factionItems.Count; ++j)
                {
                    FactionItem fi = factionItems[j];

                    if (fi != null)
                        fi.Detach();
                }

                faction.State.FactionItems.Clear();

                List<BaseFactionTrap> traps = new List<BaseFactionTrap>(faction.State.Traps);

                for (int j = 0; j < traps.Count; ++j)
                {
                    if (traps[j] != null && !traps[j].Deleted)
                    {
                        traps[j].Delete();
                        removed++;
                    }
                }

                faction.State.Traps.Clear();

                if (faction.Election != null)
                {
                    faction.Election.Candidates.Clear();
                    faction.Election.State = ElectionState.Pending;
                }
            }

            // 3. Generated world objects (stones, monoliths, sigils, collection boxes).
            removed += WeakEntityCollection.Delete("factions");

            // 4. Loose faction items in the world and in containers, including faction silver and trap deeds.
            List<Item> items = new List<Item>();
            List<Mobile> mobiles = new List<Mobile>();

            foreach (Item item in World.Items.Values)
            {
                if (item == null || item.Deleted)
                    continue;

                if (item is Sigil || item is StrongholdRune || item is ShrineGem || item is EnchantedBandage ||
                    item is PowderOfPerseverance || item is Silver || item is BaseFactionTrap || item is BaseFactionTrapDeed)
                {
                    items.Add(item);
                }
            }

            for (int i = 0; i < items.Count; ++i)
            {
                if (!items[i].Deleted)
                {
                    items[i].Delete();
                    removed++;
                }
            }

            // 5. Faction guards, vendors and war horses that are not tied to a town list.
            foreach (Mobile mob in World.Mobiles.Values)
            {
                if (mob == null || mob.Deleted)
                    continue;

                if (mob is BaseFactionGuard || mob is BaseFactionVendor || mob is FactionWarHorse || mob is BaseWarHorse)
                    mobiles.Add(mob);
            }

            for (int i = 0; i < mobiles.Count; ++i)
            {
                if (!mobiles[i].Deleted)
                {
                    mobiles[i].Delete();
                    removed++;
                }
            }

            // 6. Ethics state and faction collection reward points on every player.
            for (int i = 0; i < Ethic.Ethics.Length; ++i)
            {
                Ethic ethic = Ethic.Ethics[i];
                List<Server.Ethics.Player> players = new List<Server.Ethics.Player>(ethic.Players);

                for (int j = 0; j < players.Count; ++j)
                    players[j].Detach();

                ethic.Players.Clear();
            }

            foreach (PlayerMobile mob in World.Mobiles.Values.OfType<PlayerMobile>())
                mob.ClearFactionCollectionPoints();

            Settings.FactionsDisabledNotice?.Clear();

            Console.WriteLine("Factions removed: {0} items and creatures deleted.", removed);

            return removed;
        }

        public static void DeleteFactions_OnCommand(CommandEventArgs e)
        {
            int removed = RemoveFactions();

            if (e.Mobile != null)
                e.Mobile.SendMessage("Factions removed: {0} items and creatures deleted.", removed);
        }

        public static void GenerateFactions_OnCommand(CommandEventArgs e)
        {
            if (Settings.Enabled)
            {
                new FactionPersistence();

                List<Faction> factions = Faction.Factions;

                foreach (Faction faction in factions)
                    Generate(faction);

                List<Town> towns = Town.Towns;

                foreach (Town town in towns)
                    Generate(town);

                e.Mobile.SendMessage("Factions generated!");
            }
            else
            {
                e.Mobile.SendMessage("You must enable factions first by disabling VvV before you can generate.");
            }
        }

        public static void Generate(Town town)
        {
            Map facet = Faction.Facet;

            TownDefinition def = town.Definition;

            if (!CheckExistance(def.Monolith, facet, typeof(TownMonolith)))
            {
                TownMonolith mono = new TownMonolith(town);
                mono.MoveToWorld(def.Monolith, facet);
                mono.Sigil = new Sigil(town);
                WeakEntityCollection.Add("factions", mono);
                WeakEntityCollection.Add("factions", mono.Sigil);
            }

            if (!CheckExistance(def.TownStone, facet, typeof(TownStone)))
            {
                TownStone stone = new TownStone(town);
                WeakEntityCollection.Add("factions", stone);
                stone.MoveToWorld(def.TownStone, facet);
            }
        }

        public static void Generate(Faction faction)
        {
            Map facet = Faction.Facet;

            List<Town> towns = Town.Towns;

            StrongholdDefinition stronghold = faction.Definition.Stronghold;

            if (!CheckExistance(stronghold.JoinStone, facet, typeof(JoinStone)))
            {
                JoinStone join = new JoinStone(faction);
                WeakEntityCollection.Add("factions", join);
                join.MoveToWorld(stronghold.JoinStone, facet);
            }

            if (!CheckExistance(stronghold.FactionStone, facet, typeof(FactionStone)))
            {
                FactionStone stone = new FactionStone(faction);
                WeakEntityCollection.Add("factions", stone);
                stone.MoveToWorld(stronghold.FactionStone, facet);
            }

            for (int i = 0; i < stronghold.Monoliths.Length; ++i)
            {
                Point3D monolith = stronghold.Monoliths[i];

                if (!CheckExistance(monolith, facet, typeof(StrongholdMonolith)))
                {
                    StrongholdMonolith mono = new StrongholdMonolith(towns[i], faction);
                    WeakEntityCollection.Add("factions", mono);
                    mono.MoveToWorld(monolith, facet);
                }
            }

            if (Core.Expansion >= Expansion.ML && !CheckExistance(stronghold.FactionStone, facet, typeof(FactionCollectionBox)))
            {
                FactionCollectionBox box = new FactionCollectionBox(faction);
                WeakEntityCollection.Add("factions", box);
                box.MoveToWorld(stronghold.CollectionBox, facet);
            }
        }

        private static bool CheckExistance(Point3D loc, Map facet, Type type)
        {
            foreach (Item item in facet.GetItemsInRange(loc, 0))
            {
                if (type.IsAssignableFrom(item.GetType()))
                    return true;
            }

            return false;
        }
    }
}
