// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Linq;

using Server.Crucible.Frameworks.Prototyping;
using Server.Engines.XmlSpawner2;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Events
{
    //
    // One item a season's kills can drop.
    //
    // `TurnIn` separates currency from loot. A Treasures-of-Tokuno season
    // dropped minor artifacts that were worth wearing in their own right
    // (Lecurocian's Mempo of Fortune) next to pieces that existed only to be
    // traded, so a drop that does not count is still dropped: the player
    // keeps it, wears it or sells it, and the collector ignores it.
    //
    public sealed class EventCollectionDrop
    {
        public const double MinChance = 0.001;

        public string Item { get; set; } = string.Empty;

        // Per kill for this item alone. Each drop rolls independently, so a
        // rare desirable item does not have to compete with the currency for
        // one shared chance.
        public double Chance { get; set; } = 0.05;

        // True when the collector takes this item toward `Required`.
        public bool TurnIn { get; set; } = true;

        //
        // What one of this item is worth at the collector. A donation event
        // needs this: a pile of gold and a rare treasure cannot be the same
        // price. Default 1 keeps every document written before the field
        // behaving exactly as it did.
        //
        public int Points { get; set; } = 1;

        public bool IsConfigured => !string.IsNullOrWhiteSpace(Item);

        public string ItemLabel
        {
            get
            {
                string id = (Item ?? string.Empty).Trim();

                if (id.Length == 0)
                {
                    return "treasure";
                }

                string name = EventCollection.DisplayName(id);

                return string.IsNullOrWhiteSpace(name) ? id : name;
            }
        }
    }

    //
    // One prize and what it costs in points.
    //
    // The reward list used to be a list of names all costing `Required`.
    // A donation event wants a price on each one, so a robe can cost 500
    // and a rare blade 5,000. A document from before the field loads as a
    // list of prizes that all cost `Required`, so nothing changes for it.
    //
    public sealed class EventPrize
    {
        public string Item { get; set; } = string.Empty;

        public int Points { get; set; } = 1;

        public bool IsConfigured => !string.IsNullOrWhiteSpace(Item);

        public string ItemLabel =>
            string.IsNullOrWhiteSpace(Item)
                ? "prize"
                : EventCollection.DisplayName(Item);
    }

    //
    // One kind of pet a donation event takes, and what it pays.
    //
    // A pet is worth more than a pile of goods, so it gets its own row: a
    // horse and a dragon cannot be the same donation. The row names a
    // creature class or a creature definition id, and the pet is matched by
    // its exact type, the strictness the item rows use, so a lookalike
    // subclass is not taken for the row.
    //
    public sealed class EventPet
    {
        public string Type { get; set; } = string.Empty;

        public int Points { get; set; } = 1;

        public bool IsConfigured => !string.IsNullOrWhiteSpace(Type);

        public string TypeLabel
        {
            get
            {
                string name = (Type ?? string.Empty).Trim();

                if (name.Length == 0)
                {
                    return "pet";
                }

                string label = EventCollection.DisplayName(name);

                return string.IsNullOrWhiteSpace(label) ? name : label;
            }
        }
    }

    //
    // A collection an event run turns on: kills drop one or more item
    // definitions, and the collector the run places takes the ones marked
    // for turn-in in exchange for a reward.
    //
    // This is the Treasures-of-Tokuno shape without a compiled system per
    // season. The stock TreasuresOfTokuno service still exists and is not
    // touched; what differs between one season and the next here - the
    // drops, the region, their rates, the price of a reward - is a field on
    // this class, so a new season is a JSON document.
    //
    public sealed class EventCollection
    {
        public const int MaxRewards = 10;
        public const int MaxDrops = 10;
        public const int MaxPets = 10;
        public const int MaxTopPrizes = 5;
        public const int MaxRequired = 100;
        public const int MaxRegions = 24;
        public const int MaxDropCooldownSeconds = 86400;
        public const int MaxDailyDropCap = 100000;
        public const int DefaultDropCooldownSeconds = 30;
        public const int DefaultDailyDropCap = 200;
        public const double MinChance = EventCollectionDrop.MinChance;

        // What a kill can drop. A drop marked for turn-in is currency; the
        // rest are loot that stays with the player.
        public List<EventCollectionDrop> Drops { get; } =
            new List<EventCollectionDrop>();

        //
        // Where the season is live.
        //
        // A Treasures season is usually one facet: Tokuno has seven regions
        // but the whole facet is valid for its drops, so the facet is the
        // natural unit and naming a region there would be wrong. A hunt or an
        // invasion that only pays out in named places is a region list
        // instead, optionally bounded to one facet.
        //
        // Map is a facet name (empty = any facet). Regions holds region names
        // (empty = no region restriction). Both together mean "these regions,
        // on this facet".
        //
        public string Map { get; set; } = string.Empty;

        public List<string> Regions { get; } = new List<string>();

        // Turned-in drops handed in for one reward.
        public int Required { get; set; } = 10;

        public List<string> Rewards { get; } = new List<string>();

        //
        // Whether a player-crafted item satisfies a token.
        //
        // A definition token has no crafted form - matching is by the
        // definition id the spawner stamps on the item - so this only changes
        // what a class-name token accepts. Ticked (the default, and what a
        // document that predates the field means) is the classic behaviour:
        // any item of that type counts, however it was made. Untick it for a
        // season whose drops are the point, such as a hunt for gathered goods.
        //
        // The flag read is IQuality.PlayerConstructed, the same one
        // RunicReforging and Imbuing gate on. A class that does not implement
        // IQuality reports no flag, so a crafted item of such a class is
        // still accepted - the check narrows the hole rather than closing it
        // for every item type.
        //
        public bool AllowCrafted { get; set; } = true;

        //
        // True for a donation event: the items are handed in, not dropped by
        // kills. The kill-drop roll is skipped, the collector still takes the
        // items from a backpack, and `chance` stops mattering.
        //
        public bool DonationOnly { get; set; }

        //
        // Per-character limits on kill drops. The cooldown is seconds after
        // a kill that dropped something before the same character can get
        // another kill drop. The daily cap is how many drop items one
        // character may receive per UTC day. Zero turns either limit off.
        // Both are stored per event and character in collections.json.
        //
        public int DropCooldownSeconds { get; set; } = DefaultDropCooldownSeconds;

        public int DailyDropCap { get; set; } = DefaultDailyDropCap;

        public const int MaxPrizePoints = 1000000;

        public List<EventPrize> Prizes { get; } =
            new List<EventPrize>();

        //
        // The pets the collector takes and what each kind pays. A donation
        // event is about what a player gives up, and a pet is one of the
        // things RunUO already let a donation box take, so the same shape
        // serves here.
        //
        public List<EventPet> Pets { get; } =
            new List<EventPet>();

        public IEnumerable<EventPet> PetOptions =>
            Pets.Where(pet => pet != null && pet.IsConfigured);

        public bool HasPets => Pets.Any(pet => pet != null && pet.IsConfigured);

        //
        // The prizes for the biggest donors, in rank order: the first entry
        // is for first place, the fifth for fifth. The other prizes are bought
        // with points at any time; these are paid once, when the run ends, so
        // they are the reason to keep giving after a prize is affordable. An
        // empty list turns the payout off.
        //
        public List<string> TopPrizes { get; } = new List<string>();

        public IEnumerable<string> TopPrizeOptions =>
            TopPrizes.Where(item => !string.IsNullOrWhiteSpace(item))
                     .Select(item => item.Trim());

        public bool HasTopPrizes =>
            TopPrizes.Any(item => !string.IsNullOrWhiteSpace(item));

        //
        // The prizes the collector offers and what each costs. A document
        // that only carries the older `rewards` list has no prices, so every
        // reward costs `Required` - the old rule, kept for those documents.
        //
        public IEnumerable<EventPrize> RewardOptions
        {
            get
            {
                bool priced = false;

                foreach (EventPrize prize in Prizes)
                {
                    if (prize == null || !prize.IsConfigured)
                    {
                        continue;
                    }

                    priced = true;

                    yield return prize;
                }

                if (priced)
                {
                    yield break;
                }

                foreach (string reward in Rewards)
                {
                    if (string.IsNullOrWhiteSpace(reward))
                    {
                        continue;
                    }

                    yield return new EventPrize
                    {
                        Item = reward.Trim(),
                        Points = Math.Max(1, Required)
                    };
                }
            }
        }

        public int CheapestPrize
        {
            get
            {
                int cheapest = 0;

                foreach (EventPrize prize in RewardOptions)
                {
                    int price = Math.Max(1, prize.Points);

                    if (cheapest == 0 || price < cheapest)
                    {
                        cheapest = price;
                    }
                }

                return cheapest;
            }
        }

        public bool IsConfigured =>
            Drops.Any(drop => drop != null && drop.IsConfigured) || HasPets;

        //
        // Whether a kill at this place counts for the season. Null-safe: a
        // creature in no region is still covered by a facet-only season, and
        // a region-only season still wants a region on the creature.
        //
        public bool Covers(Mobile mobile)
        {
            return mobile != null && Covers(mobile.Map, mobile.Region);
        }

        public bool Covers(Map map, Region region)
        {
            string facet = (Map ?? string.Empty).Trim();

            if (facet.Length > 0 &&
                (map == null ||
                 !string.Equals(map.Name, facet, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            int named = 0;

            foreach (string name in Regions)
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                named++;

                if (region != null && region.IsPartOf(name.Trim()))
                {
                    return true;
                }
            }

            // Nothing named: the facet - or, with no facet either, anywhere.
            return named == 0;
        }

        //
        // What the console line and the collector gump call the scope:
        // "anywhere", "Tokuno", "Khaldun" or "Khaldun, Wrong on Tokuno".
        //
        public string WhereLabel
        {
            get
            {
                List<string> names = Regions
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name.Trim())
                    .ToList();

                string facet = (Map ?? string.Empty).Trim();

                if (names.Count == 0)
                {
                    return facet.Length == 0 ? "anywhere" : facet;
                }

                string places = string.Join(", ", names);

                return facet.Length == 0 ? places : places + " on " + facet;
            }
        }

        //
        // The drops the collector accepts. A season made only of keepable
        // items has no currency, and the validator says so rather than
        // leaving a collector that can never pay out.
        //
        public IEnumerable<EventCollectionDrop> TurnInDrops =>
            Drops.Where(drop => drop != null && drop.IsConfigured && drop.TurnIn);

        //
        // The name used in the collector's lines and gump title. One turn-in
        // item is named; several are called treasures, because listing every
        // one of them in a sentence reads badly and the turn-in gump already
        // shows the items themselves.
        //
        public string ItemLabel
        {
            get
            {
                List<EventCollectionDrop> drops = TurnInDrops.ToList();

                if (drops.Count == 0)
                {
                    return "treasure";
                }

                if (drops.Count == 1)
                {
                    return drops[0].ItemLabel;
                }

                return "treasures";
            }
        }

        public string Describe()
        {
            string where = WhereLabel;

            string drops = string.Join(
                ", ",
                Drops.Where(drop => drop != null && drop.IsConfigured)
                     .Select(
                         drop =>
                             $"'{drop.ItemLabel}' at {drop.Chance:P0}" +
                             (drop.TurnIn
                                 ? $" for {drop.Points} pts"
                                 : " to keep")));

            if (drops.Length == 0)
            {
                drops = "no drops";
            }

            //
            // A donation event rolls no kill drops, so its line says the items
            // are accepted rather than that they fall.
            //
            string line = DonationOnly
                ? $"{drops} accepted in {where}, {Required} per reward"
                : $"{drops} per kill in {where}, {Required} per reward";

            string pets = string.Join(
                ", ",
                Pets.Where(pet => pet != null && pet.IsConfigured)
                    .Select(pet => $"'{pet.TypeLabel}' for {pet.Points} pts"));

            if (pets.Length > 0)
            {
                line += $"; pets: {pets}";
            }

            return line;
        }

        //
        // Whether the collector takes this item. A turn-in drop is an item
        // definition, matched by the attachment the spawner stamps, so a
        // lookalike cannot be passed off as one.
        //
        public bool IsTurnIn(Item item)
        {
            if (item == null || item.Deleted)
            {
                return false;
            }

            //
            // The flag sits here rather than in Matches: the name still
            // matches, and it is the collector that declines to take it.
            //
            if (!AllowCrafted &&
                item is IQuality quality &&
                quality.PlayerConstructed)
            {
                return false;
            }

            foreach (EventCollectionDrop drop in TurnInDrops)
            {
                if (Matches(item, drop.Item))
                {
                    return true;
                }
            }

            return false;
        }

        //
        // What this item is worth when the collector takes it. The
        // best-paying matching row wins, so a plain class row and a
        // definition row can both name the same item without the cheaper row
        // deciding the price. Callers check IsTurnIn first, which is what
        // enforces allowCrafted.
        //
        // A pile goes in as one click, so it pays for every unit in it: a
        // stack of 5,000 gold at 1 point is 5,000 points. A single item is
        // one unit whatever its Amount says, because Amount above 1 on a
        // non-stackable item describes a pile the item does not have.
        //
        public int PointsFor(Item item)
        {
            if (item == null || item.Deleted)
            {
                return 0;
            }

            int best = 0;

            foreach (EventCollectionDrop drop in TurnInDrops)
            {
                if (Matches(item, drop.Item))
                {
                    best = Math.Max(best, Math.Max(1, drop.Points));
                }
            }

            if (best == 0)
            {
                return 0;
            }

            long units = item.Stackable ? Math.Max(1, item.Amount) : 1;
            long total = best * units;

            return (int)Math.Min(int.MaxValue, total);
        }

        //
        // What this pet is worth when the collector takes it. The
        // best-paying matching row wins, for the same reason the item
        // version does: two rows may name the same creature. A summon is
        // never takeable because it costs the player nothing to give.
        //
        public int PointsForPet(Mobile pet)
        {
            if (pet is not BaseCreature creature ||
                creature.Deleted ||
                creature.Summoned)
            {
                return 0;
            }

            int best = 0;

            foreach (EventPet row in PetOptions)
            {
                if (MatchesPet(creature, row.Type))
                {
                    best = Math.Max(best, Math.Max(1, row.Points));
                }
            }

            return best;
        }

        //
        // Tokens are recognised by the attachment the spawner puts on every
        // definition-built entity. Comparing the definition id is what stops
        // a plain gold ring satisfying a ring-shaped token.
        //
        // A class name has no document behind it, so the item's own type is
        // its identity. Exact type equality keeps the same strictness: a
        // lookalike subclass does not satisfy it either.
        //
        public static bool Matches(Item item, string definitionOrClass)
        {
            if (item == null ||
                item.Deleted ||
                string.IsNullOrWhiteSpace(definitionOrClass))
            {
                return false;
            }

            string name = definitionOrClass.Trim();

            if (IsDefinitionName(name))
            {
                var attachment = XmlAttach.FindAttachment(
                    item,
                    typeof(PrototypeAttachment)) as PrototypeAttachment;

                return attachment != null &&
                       string.Equals(
                           attachment.DefinitionId,
                           name,
                           StringComparison.OrdinalIgnoreCase);
            }

            Type type = ScriptCompiler.FindTypeByName(name, true);

            return type != null && item.GetType() == type;
        }

        //
        // The pet half of the same lookup. A definition-built creature is
        // recognised by the attachment the spawner stamps, and a class name
        // by exact type equality.
        //
        public static bool MatchesPet(Mobile pet, string definitionOrClass)
        {
            if (pet == null ||
                pet.Deleted ||
                string.IsNullOrWhiteSpace(definitionOrClass))
            {
                return false;
            }

            string name = definitionOrClass.Trim();

            if (IsDefinitionName(name))
            {
                var attachment = XmlAttach.FindAttachment(
                    pet,
                    typeof(PrototypeAttachment)) as PrototypeAttachment;

                return attachment != null &&
                       string.Equals(
                           attachment.DefinitionId,
                           name,
                           StringComparison.OrdinalIgnoreCase);
            }

            Type type = ScriptCompiler.FindTypeByName(name, true);

            return type != null && pet.GetType() == type;
        }

        //
        // What a drop or a reward may name: an item definition id, or a
        // compiled item class. The quest reward path already accepts both -
        // DefinitionReward for the document, the stock Type path for the
        // class - and a season should not be narrower than a quest.
        //
        // The string is kept exactly as it was typed, so a document that names
        // a class keeps naming the class. Validation deliberately does not
        // build anything: an editor check must not construct an item to find
        // out whether the name is spelled right.
        //
        public static bool IsValidItem(string itemName, out string reason)
        {
            reason = null;

            string name = (itemName ?? string.Empty).Trim();

            if (name.Length == 0)
            {
                reason = "is empty.";
                return false;
            }

            if (DefinitionSpawner.TryFind(name, out string path))
            {
                if (!DefinitionSpawner.IsItemDefinition(path))
                {
                    reason = "is not an item definition.";
                    return false;
                }

                return true;
            }

            if (!IsItemClass(name))
            {
                reason = "is neither an item definition nor an item class name.";
                return false;
            }

            return true;
        }

        //
        // The creature half of IsValidItem, with the same rule that the
        // check must not build anything: a pet row names a creature class or
        // a creature definition, and nothing is tamed in order to find out.
        //
        public static bool IsValidCreature(string typeName, out string reason)
        {
            reason = null;

            string name = (typeName ?? string.Empty).Trim();

            if (name.Length == 0)
            {
                reason = "is empty.";
                return false;
            }

            if (DefinitionSpawner.TryFind(name, out _))
            {
                if (DefinitionSpawner.DefinitionKind(name) != "creature")
                {
                    reason = "is not a creature definition.";
                    return false;
                }

                return true;
            }

            Type type = ScriptCompiler.FindTypeByName(name, true);

            if (type == null ||
                !typeof(BaseCreature).IsAssignableFrom(type) ||
                type.IsAbstract ||
                type.GetConstructor(Type.EmptyTypes) == null)
            {
                reason = "is neither a creature definition nor a tameable " +
                         "creature class name.";
                return false;
            }

            return true;
        }

        //
        // Whether the reward is a document rather than a class. Only a
        // document is a content reference; see EventContentSource.
        //
        public static bool IsDefinitionName(string itemName)
        {
            return DefinitionSpawner.TryFind(itemName, out _);
        }

        public static string DisplayName(string itemName)
        {
            string name = (itemName ?? string.Empty).Trim();

            if (name.Length == 0)
            {
                return "reward";
            }

            if (DefinitionSpawner.TryFind(name, out _))
            {
                return DefinitionSpawner.DefinitionName(name);
            }

            return name;
        }

        //
        // Builds one reward, definition first and compiled class second, which
        // is the order TryCreateDefinitionEntity reports: false means "not a
        // definition, try the class", true with a null entity means "a
        // definition that could not be built".
        //
        public static bool TryCreateItem(
            string itemName,
            out Item item,
            out string error)
        {
            item = null;
            error = null;

            string name = (itemName ?? string.Empty).Trim();

            if (name.Length == 0)
            {
                error = "names nothing.";
                return false;
            }

            if (DefinitionSpawner.TryCreateDefinitionEntity(
                    name,
                    out object entity,
                    out error))
            {
                item = entity as Item;

                if (item != null)
                {
                    return true;
                }

                // A creature definition is a document mistake; nothing placed
                // it, so it must not be left standing in the world.
                if (entity is Mobile mobile)
                {
                    mobile.Delete();
                }

                if (string.IsNullOrWhiteSpace(error))
                {
                    error = "is not an item definition.";
                }

                return false;
            }

            Type type = ScriptCompiler.FindTypeByName(name, true);

            if (type == null || !typeof(Item).IsAssignableFrom(type))
            {
                error = "is neither an item definition nor an item class name.";
                return false;
            }

            if (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) == null)
            {
                error = "cannot be created: no parameterless constructor.";
                return false;
            }

            try
            {
                item = Activator.CreateInstance(type) as Item;
            }
            catch (Exception ex)
            {
                error = "failed to build: " + ex.Message;
            }

            if (item == null)
            {
                error = error ?? "did not build an item.";
                return false;
            }

            return true;
        }

        private static bool IsItemClass(string name)
        {
            Type type = ScriptCompiler.FindTypeByName(name, true);

            return type != null &&
                   typeof(Item).IsAssignableFrom(type) &&
                   !type.IsAbstract &&
                   type.GetConstructor(Type.EmptyTypes) != null;
        }
    }
}
