// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Crucible.Definitions;
using Server.Mobiles;

namespace Server.Crucible.Content
{
    //
    // The node vocabulary, in one place.
    //
    // Everything a node is - its id, title, category, pins, properties,
    // labels and defaults - is declared here. The Lab builds its palette
    // and its inspector from /api/proto/nodes, and the save validator
    // checks a document against the same descriptors. Before this file
    // was the source, the palette lived in prototyping-lab.html, the ids
    // in this ledger and the properties in a third table, so adding a
    // node was a three-file edit and a property the executor ignored was
    // never reported.
    //
    // What is not here: execution. PrototypeGraph.Execute still runs a
    // node, and PrototypeGraph.VerifyRegistry compares its id list with
    // this one at startup so neither side can drift in silence.
    //
    // `declarative` is the build pass: a true node runs on the new
    // instance with no wiring (PrototypeGraph._declarative). Pin order
    // is the order the editor draws and the executor reads, so do not
    // reorder an existing node's pins.
    //
    public sealed class NodeContentSource : IContentSource
    {
        //
        // The page-owned vocabularies, copied here so save validation and
        // NodeRegistry.ValidateNode can check a choice value. The Lab still
        // draws its pickers from the same lists; a value outside the list is
        // refused at save instead of reaching the executor as text.
        //
        private static readonly Dictionary<string, string[]> Vocabulary =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "SKILLS", new[]
                    {
                        "Alchemy", "Anatomy", "AnimalLore", "ItemID", "ArmsLore", "Parrying",
                        "Begging", "Blacksmith", "Fletching", "Peacemaking", "Camping",
                        "Carpentry", "Cartography", "Cooking", "DetectHidden", "Discordance",
                        "EvalInt", "Healing", "Fishing", "ForensicEval", "Herding",
                        "Hiding", "Provocation", "Inscribe", "Lockpicking", "Magery",
                        "ResistSpells", "Tactics", "Snooping", "Musicianship", "Poisoning",
                        "Archery", "SpiritSpeak", "Stealing", "Tailoring", "Taming",
                        "TasteID", "Tinkering", "Tracking", "Veterinary", "Swords",
                        "Macing", "Fencing", "Wrestling", "Lumberjacking", "Mining",
                        "Meditation", "Stealth", "RemoveTrap", "Necromancy", "Focus",
                        "Chivalry", "Bushido", "Ninjitsu", "Spellweaving", "Mysticism",
                        "Imbuing", "Throwing"
                    } },
                { "RESISTANCES", new[] { "Physical", "Fire", "Cold", "Poison", "Energy" } },
                { "SLAYERS", new[]
                    {
                        "None", "Silver", "OrcSlaying", "TrollSlaughter", "OgreTrashing",
                        "Repond", "DragonSlaying", "Terathan", "SnakesBane", "LizardmanSlaughter",
                        "GargoylesFoe", "ArachnidDoom", "ScorpionsBane", "ElementalHealth",
                        "DemonDismissal", "Exorcism", "Fey", "Undead"
                    } },
                { "AI_TYPES", new[]
                    {
                        "AI_Melee", "AI_Archer", "AI_Mage", "AI_Animal", "AI_Vendor",
                        "AI_Healer", "AI_Thief", "AI_TribeHealer"
                    } },
                { "FIGHT_MODES", new[] { "Aggressive", "Defensive", "Passive", "All" } },
                { "LOOT_PACKS", new[] { "Meager", "Average", "Rich", "FilthyRich", "UltraRich" } },
                { "MOUNTS", BuildMountVocabulary() },
                { "LAYERS", BuildLayerVocabulary() }
            };

        //
        // Every rideable class, so the Mount choice matches the compiled
        // mounts: all concrete public BaseMount and EtherealMount types
        // with a parameterless constructor, sorted by name.
        //
        private static string[] BuildMountVocabulary()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Type[] types;

            try
            {
                types = typeof(BaseMount).Assembly.GetTypes();
            }
            catch (System.Reflection.ReflectionTypeLoadException ex)
            {
                types = ex.Types;
            }

            foreach (Type type in types)
            {
                if (type == null ||
                    !type.IsClass ||
                    type.IsAbstract ||
                    type.IsGenericTypeDefinition ||
                    !(type.IsPublic || type.IsNestedPublic) ||
                    type.GetConstructor(Type.EmptyTypes) == null)
                {
                    continue;
                }

                if (!typeof(BaseMount).IsAssignableFrom(type) &&
                    !typeof(EtherealMount).IsAssignableFrom(type))
                {
                    continue;
                }

                names.Add(type.Name);
            }

            var sorted = new List<string>(names);
            sorted.Sort(StringComparer.OrdinalIgnoreCase);
            return sorted.ToArray();
        }

        //
        // Every layer an item can be worn on, in enum order. The aliases
        // FirstValid / LastUserValid and the non-worn layers (backpack,
        // mount, vendor, bank, trade) stay out so a row cannot pick them.
        //
        private static string[] BuildLayerVocabulary()
        {
            var names = new List<string>();

            foreach (string name in Enum.GetNames(typeof(Layer)))
            {
                if (string.Equals(name, nameof(Layer.FirstValid), StringComparison.Ordinal) ||
                    string.Equals(name, nameof(Layer.LastUserValid), StringComparison.Ordinal))
                {
                    continue;
                }

                Layer layer = (Layer)Enum.Parse(typeof(Layer), name);

                if ((byte)layer >= (byte)Layer.FirstValid &&
                    (byte)layer <= (byte)Layer.LastUserValid)
                {
                    names.Add(name);
                }
            }

            return names.ToArray();
        }

        public string Name
        {
            get { return "nodes"; }
        }

        public void Contribute(ContentRegistry registry, NodeRegistry nodes)
        {
            // ---------------- events ----------------

            nodes.Register(
                new NodeDescriptor(
                    "event.onDeath",
                    "Events",
                    "Runs when the creature dies.",
                    false)
                    .WithTitle("On Death")
                    .Out("Out")
                    .Out("Corpse", "corpse")
                    .Out("Killer", "mobile")
                    .Out("Creature", "creature"));

            nodes.Register(
                new NodeDescriptor(
                    "event.onDoubleClick",
                    "Events",
                    "Runs when the creature is double-clicked.",
                    false)
                    .WithTitle("On Double Click")
                    .Out("Out")
                    .Out("User", "ref"));

            nodes.Register(
                new NodeDescriptor(
                    "event.onThink",
                    "Events",
                    "Runs on each think tick.",
                    false)
                    .WithTitle("On Think")
                    .Out("Out")
                    .Out("Self", "ref")
                    .Field("interval", "Interval (seconds)", NodePropertyType.Number, "1"));

            nodes.Register(
                new NodeDescriptor(
                    "event.onProximity",
                    "Events",
                    "Runs when a mobile comes within range.",
                    false)
                    .WithTitle("On Proximity")
                    .Out("Out")
                    .Out("Mover", "mobile")
                    .Field("lines", "Lines (one per line)", NodePropertyType.TextList)
                    .Field("radius", "Radius (tiles)", NodePropertyType.Number, "3")
                    .Field("cooldown", "Cooldown (seconds, per player)", NodePropertyType.Number, "10")
                    .Field("hue", "Hue (0x.. or number)", NodePropertyType.Text, "0x35"));

            nodes.Register(
                new NodeDescriptor(
                    "event.onDamaged",
                    "Events",
                    "Runs when the creature takes damage from any source.",
                    false)
                    .WithTitle("On Damaged")
                    .Out("Out")
                    .Out("Attacker", "mobile")
                    .Out("Damage", "number")
                    .Out("Creature", "creature"));

            nodes.Register(
                new NodeDescriptor(
                    "event.onSpellDamaged",
                    "Events",
                    "Runs when a spell damages the creature.",
                    false)
                    .WithTitle("On Spell Damaged")
                    .Out("Out")
                    .Out("Caster", "mobile")
                    .Out("Damage", "number")
                    .Out("Creature", "creature"));

            nodes.Register(
                new NodeDescriptor(
                    "event.onGaveMelee",
                    "Events",
                    "Runs when the creature's melee attack lands.",
                    false)
                    .WithTitle("On Gave Melee")
                    .Out("Out")
                    .Out("Target", "mobile"));

            // ---------------- creatures ----------------

            nodes.Register(
                new NodeDescriptor(
                    "creature.spawn",
                    "Creatures",
                    "Spawns a creature type, optionally repeated, named and hued.",
                    false)
                    .WithTitle("Spawn Creature")
                    .In("In")
                    .Out("Out")
                    .Out("Creature", "creature")
                    .Field("type", "Creature type", NodePropertyType.Creature, string.Empty, true)
                    .Field("count", "Count", NodePropertyType.Number, "1")
                    .Field("name", "Name override", NodePropertyType.Text)
                    .Field("hue", "Hue", NodePropertyType.Number, "0"));

            nodes.Register(
                new NodeDescriptor(
                    "creature.group",
                    "Creatures",
                    "Spawns a group of related creatures around the host.",
                    false)
                    .WithTitle("Spawn Group")
                    .In("In")
                    .Out("Out")
                    .Out("Creatures", "ref")
                    .Field("type", "Creature type", NodePropertyType.Creature, string.Empty, true)
                    .Field("count", "Count", NodePropertyType.Number, "3")
                    .Field("radius", "Radius", NodePropertyType.Number, "6"));

            nodes.Register(
                new NodeDescriptor(
                    "creature.identity",
                    "Creatures",
                    "Sets the public identity: name, title, body and hue.",
                    true)
                    .WithTitle("Set Identity")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Field("name", "Name", NodePropertyType.Text)
                    .Field("title", "Title", NodePropertyType.Text)
                    .Field("body", "Body id", NodePropertyType.Number, "0")
                    .Field("hue", "Hue", NodePropertyType.Number, "0"));

            nodes.Register(
                new NodeDescriptor(
                    "creature.taming",
                    "Creatures",
                    "Sets taming difficulty and control slots.",
                    true)
                    .WithTitle("Set Taming")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Field("tamable", "Tamable", NodePropertyType.Boolean, "true")
                    .Field("slots", "Control slots", NodePropertyType.Number, "1"));

            nodes.Register(
                new NodeDescriptor(
                    "creature.tribe",
                    "Creatures",
                    "Sets the creature's tribe and opposition.",
                    true)
                    .WithTitle("Set Tribe")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Field("group", "Tribe group", NodePropertyType.Text));

            nodes.Register(
                new NodeDescriptor(
                    "creature.faction",
                    "Creatures",
                    "Aligns the creature with a faction.",
                    true)
                    .WithTitle("Set Faction Alignment")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Choice("faction", "Faction", "None", "None", "Council of Mages", "Minax", "Shadowlords", "True Britannians"));

            nodes.Register(
                new NodeDescriptor(
                    "creature.mount",
                    "Creatures",
                    "Mounts the creature on a mount. Needs a human or elf body.",
                    true)
                    .WithTitle("Mount Creature")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .ChoiceFrom("mount", "Mount", "Horse", "MOUNTS"));

            nodes.Register(
                new NodeDescriptor(
                    "creature.equipment",
                    "Creatures",
                    "Wears equipment and clothing by layer and hue; worn items are blessed and unlootable.",
                    true)
                    .WithTitle("Set Equipment")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Table(
                        "items",
                        "Worn items",
                        NodeDescriptor.Column("layer", "Layer", NodePropertyType.Choice).WithSource("LAYERS"),
                        NodeDescriptor.Column("type", "Item type", NodePropertyType.Item),
                        NodeDescriptor.Column("hue", "Hue", NodePropertyType.Number, "0")));

            // ---------------- items ----------------

            nodes.Register(
                new NodeDescriptor(
                    "item.create",
                    "Items",
                    "Creates an item and attaches it to the creature or container.",
                    false)
                    .WithTitle("Create Item")
                    .In("In")
                    .Out("Out")
                    .Out("Item", "ref")
                    .Field("type", "Item type", NodePropertyType.Item, string.Empty, true)
                    .Field("amount", "Amount", NodePropertyType.Number, "1")
                    .Field("hue", "Hue", NodePropertyType.Number, "0")
                    .Field("name", "Name override", NodePropertyType.Text)

                    //
                    // A death chain creates the item after the creature
                    // is gone, so "ground" scatters it near the corpse
                    // and "corpse" puts it inside the body with the
                    // stock loot.
                    //
                    .Choice("place", "Drops into", "ground", "ground", "corpse"));

            nodes.Register(
                new NodeDescriptor(
                    "item.resource",
                    "Items",
                    "Creates a stack of a resource with an amount.",
                    false)
                    .WithTitle("Add Resource")
                    .In("In")
                    .Out("Out")
                    .Out("Item", "ref")
                    .Field("type", "Resource type", NodePropertyType.Item, string.Empty, true)
                    .Field("amount", "Amount", NodePropertyType.Number, "10"));

            nodes.Register(
                new NodeDescriptor(
                    "item.container",
                    "Items",
                    "Creates a container and makes it the active target for fills.",
                    false)
                    .WithTitle("Create Container")
                    .In("In")
                    .Out("Out")
                    .Out("Container", "ref")
                    .Field("type", "Container type", NodePropertyType.Item, string.Empty, true)
                    .Field("name", "Name", NodePropertyType.Text));

            nodes.Register(
                new NodeDescriptor(
                    "item.fill",
                    "Items",
                    "Fills the active container with generated items.",
                    false)
                    .WithTitle("Fill Container")
                    .In("In")
                    .In("Container", "ref")
                    .Out("Out")
                    .Field("type", "Item type", NodePropertyType.Item, string.Empty, true)
                    .Field("chance", "Chance %", NodePropertyType.Number, "100")
                    .Field("min", "Min", NodePropertyType.Number, "1")
                    .Field("max", "Max", NodePropertyType.Number, "1"));

            nodes.Register(
                new NodeDescriptor(
                    "item.give",
                    "Items",
                    "Moves an item into a pack, a bank or a container.",
                    false)
                    .WithTitle("Give To Mobile")
                    .In("In")
                    .In("Mobile", "ref")
                    .In("Item", "ref")
                    .Out("Out")
                    .Choice("to", "Destination", "pack", "pack", "bank"));

            nodes.Register(
                new NodeDescriptor(
                    "item.equip",
                    "Items",
                    "Equips an item on the creature.",
                    false)
                    .WithTitle("Equip Item")
                    .In("In")
                    .In("Mobile", "ref")
                    .In("Item", "ref")
                    .Out("Out"));

            nodes.Register(
                new NodeDescriptor(
                    "item.artifact",
                    "Items",
                    "Applies artifact rarity and attributes to an item.",
                    false)
                    .WithTitle("Make Artifact")
                    .In("In")
                    .In("Item", "ref")
                    .Out("Out")
                    .Field("rarity", "Rarity (1-11)", NodePropertyType.Number, "8"));

            // ---------------- abilities ----------------

            nodes.Register(
                new NodeDescriptor(
                    "ability.castSpell",
                    "Abilities",
                    "Casts a named spell as the creature, on a cooldown.",
                    false)
                    .WithTitle("Cast Spell")
                    .In("In")
                    .Out("Out")
                    .Field(
                        "spell",
                        "Spell name (e.g. Fireball or FireballSpell)",
                        NodePropertyType.Text,
                        string.Empty,
                        true)
                    .Field("cooldown", "Cooldown (seconds)", NodePropertyType.Number, "10")
                    .Field("hitsPercent", "Only below % of hits (0 = always)", NodePropertyType.Number, "0"));

            nodes.Register(
                new NodeDescriptor(
                    "ability.powerWordKill",
                    "Abilities",
                    "Radius kill with a message, particles and a cooldown.",
                    false)
                    .WithTitle("Power Word Kill")
                    .In("In")
                    .Out("Out")
                    .Field("radius", "Radius (tiles)", NodePropertyType.Number, "1")
                    .Field("damageMin", "Damage min", NodePropertyType.Number, "50000")
                    .Field("damageMax", "Damage max", NodePropertyType.Number, "60000")
                    .Field("cooldown", "Cooldown (seconds)", NodePropertyType.Number, "900")
                    .Field("hitsPercent", "Only below % of hits (0 = always)", NodePropertyType.Number, "0")
                    .Choice("targets", "Targets", "players", "players", "all")
                    .Field("hue", "Effect hue (0x.. or number)", NodePropertyType.Text, "0x43")
                    .Field(
                        "message",
                        "Message",
                        NodePropertyType.Text,
                        "The Death Knight has a remarkable power over death... too bad you were listening!"));

            nodes.Register(
                new NodeDescriptor(
                    "ability.summonAdds",
                    "Abilities",
                    "Raises min-max creatures from a comma list of classes or definitions.",
                    false)
                    .WithTitle("Summon Adds")
                    .In("In")
                    .Out("Out")
                    .Out("Creatures", "ref")
                    .Field("types", "Types (class name or definition id, comma list)", NodePropertyType.Text, "Skeleton,Wraith")
                    .Field("min", "Min", NodePropertyType.Number, "1")
                    .Field("max", "Max", NodePropertyType.Number, "3")
                    .Field("radius", "Spawn radius", NodePropertyType.Number, "2")
                    .Field("cap", "Stop at N nearby (0 = no cap)", NodePropertyType.Number, "1")
                    .Field("cooldown", "Cooldown (seconds)", NodePropertyType.Number, "30")
                    .Field("hitsPercent", "Only below % of hits (0 = always)", NodePropertyType.Number, "0")
                    .Field("sound", "Sound id (0x.. or number)", NodePropertyType.Text, "0x567"));

            nodes.Register(
                new NodeDescriptor(
                    "ability.summonUndead",
                    "Abilities",
                    "Alias of ability.summonAdds, kept for older definitions.",
                    false)
                    .WithTitle("Summon Undead (alias)")
                    .In("In")
                    .Out("Out")
                    .Out("Creatures", "ref")
                    .Field("types", "Types (class name or definition id, comma list)", NodePropertyType.Text, "Skeleton,Wraith")
                    .Field("min", "Min", NodePropertyType.Number, "1")
                    .Field("max", "Max", NodePropertyType.Number, "3")
                    .Field("radius", "Spawn radius", NodePropertyType.Number, "2")
                    .Field("cap", "Stop at N nearby (0 = no cap)", NodePropertyType.Number, "1")
                    .Field("cooldown", "Cooldown (seconds)", NodePropertyType.Number, "30")
                    .Field("hitsPercent", "Only below % of hits (0 = always)", NodePropertyType.Number, "0")
                    .Field("sound", "Sound id (0x.. or number)", NodePropertyType.Text, "0x567"));

            // ---------------- stats ----------------

            nodes.Register(
                new NodeDescriptor(
                    "creature.stats",
                    "Stats",
                    "Sets hits, stamina, mana and the raw stat values.",
                    true)
                    .WithTitle("Set Stats")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Field("damageMin", "Damage min", NodePropertyType.Number, "1")
                    .Field("damageMax", "Damage max", NodePropertyType.Number, "5")
                    .Field("hitsMin", "Hits min", NodePropertyType.Number, "10")
                    .Field("hitsMax", "Hits max", NodePropertyType.Number, "20")
                    .Field("stamMin", "Stam min", NodePropertyType.Number, "10")
                    .Field("stamMax", "Stam max", NodePropertyType.Number, "20")
                    .Field("manaMin", "Mana min", NodePropertyType.Number, "0")
                    .Field("manaMax", "Mana max", NodePropertyType.Number, "0"));

            nodes.Register(
                new NodeDescriptor(
                    "creature.skills",
                    "Stats",
                    "Sets skill values, each rolled inside its own min-max.",
                    true)
                    .WithTitle("Set Skills")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Table(
                        "skills",
                        "Skills",
                        NodeDescriptor.Column("skill", "Skill", NodePropertyType.Choice).WithSource("SKILLS"),
                        NodeDescriptor.Column("min", "Min", NodePropertyType.Number, "60"),
                        NodeDescriptor.Column("max", "Max", NodePropertyType.Number, "80")));

            nodes.Register(
                new NodeDescriptor(
                    "creature.resist",
                    "Stats",
                    "Sets physical and elemental resistances.",
                    true)
                    .WithTitle("Set Resistances")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Table(
                        "resistances",
                        "Resistances",
                        NodeDescriptor.Column("type", "Type", NodePropertyType.Choice).WithSource("RESISTANCES"),
                        NodeDescriptor.Column("value", "Value", NodePropertyType.Number, "25")));

            nodes.Register(
                new NodeDescriptor(
                    "creature.ai",
                    "Stats",
                    "Sets the AI profile, fight mode and perception range.",
                    true)
                    .WithTitle("Set AI")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .ChoiceFrom("aiType", "AI type", "AI_Melee", "AI_TYPES")
                    .ChoiceFrom("fightMode", "Fight mode", "Aggressive", "FIGHT_MODES")
                    .Field("perception", "Perception range", NodePropertyType.Number, "10"));

            // ---------------- equipment ----------------

            nodes.Register(
                new NodeDescriptor(
                    "weapon.config",
                    "Equipment",
                    "Configures a weapon's damage, skill and slayer.",
                    false)
                    .WithTitle("Configure Weapon")
                    .In("In")
                    .In("Weapon", "ref")
                    .Out("Out")
                    .Field("minDamage", "Min damage", NodePropertyType.Number, "5")
                    .Field("maxDamage", "Max damage", NodePropertyType.Number, "15")
                    .ChoiceFrom("skill", "Skill", "Swords", "SKILLS")
                    .ChoiceFrom("slayer", "Slayer", "None", "SLAYERS"));

            nodes.Register(
                new NodeDescriptor(
                    "armor.config",
                    "Equipment",
                    "Configures an armor piece's rating and durability.",
                    false)
                    .WithTitle("Configure Armor")
                    .In("In")
                    .In("Armor", "ref")
                    .Out("Out")
                    .Field("rating", "Armor rating", NodePropertyType.Number, "10")
                    .Field("hitsMin", "Durability min", NodePropertyType.Number, "20")
                    .Field("hitsMax", "Durability max", NodePropertyType.Number, "40"));

            // ---------------- loot ----------------

            nodes.Register(
                new NodeDescriptor(
                    "loot.pack",
                    "Loot",
                    "Creates the loot pack.",
                    true)
                    .WithTitle("Add Loot Pack")
                    .In("In")
                    .In("Creature", "creature")
                    .Out("Out")
                    .ChoiceFrom("pack", "Pack", "Average", "LOOT_PACKS")
                    .Field("amount", "Amount", NodePropertyType.Number, "1")
                    .Field("chance", "Chance %", NodePropertyType.Number, "100"));

            nodes.Register(
                new NodeDescriptor(
                    "loot.item",
                    "Loot",
                    "Places a weighted item in the loot pack.",
                    true)
                    .WithTitle("Add Loot Item")
                    .In("In")
                    .In("Creature", "creature")
                    .Out("Out")
                    .Field("type", "Item type", NodePropertyType.Item, string.Empty, true)
                    .Field("chance", "Chance %", NodePropertyType.Number, "100")
                    .Field("min", "Min", NodePropertyType.Number, "1")
                    .Field("max", "Max", NodePropertyType.Number, "1"));

            nodes.Register(
                new NodeDescriptor(
                    "loot.gold",
                    "Loot",
                    "Places a gold range in the loot pack.",
                    true)
                    .WithTitle("Pack Gold")
                    .In("In")
                    .In("Creature", "creature")
                    .Out("Out")
                    .Field("min", "Min", NodePropertyType.Number, "50")
                    .Field("max", "Max", NodePropertyType.Number, "150"));

            // ---------------- vendors ----------------

            nodes.Register(
                new NodeDescriptor(
                    "vendor.catalogue",
                    "Vendors",
                    "Defines the buy and sell catalogue of a vendor.",
                    true)
                    .WithTitle("Vendor Catalogue")
                    .In("In")
                    .In("Vendor", "ref")
                    .Out("Out")
                    .Table(
                        "buy",
                        "Sells",
                        NodeDescriptor.Column("type", "Item type", NodePropertyType.Item),
                        NodeDescriptor.Column("price", "Price", NodePropertyType.Number, "10"),
                        NodeDescriptor.Column("amount", "Restock", NodePropertyType.Number, "10"),
                        NodeDescriptor.Column("stack", "Stack", NodePropertyType.Text))
                    .Table(
                        "sell",
                        "Buys",
                        NodeDescriptor.Column("type", "Item type (or *)", NodePropertyType.Item),
                        NodeDescriptor.Column("price", "Price paid", NodePropertyType.Number, "3")));

            // ---------------- world ----------------

            nodes.Register(
                new NodeDescriptor(
                    "world.door",
                    "World",
                    "Places a working door.",
                    false)
                    .WithTitle("Place Door")
                    .In("In")
                    .Out("Out")
                    .Out("Door", "ref")
                    .Field("type", "Door type", NodePropertyType.Item)
                    .Field("locked", "Locked", NodePropertyType.Boolean, "false")
                    .Field("keyValue", "Key value", NodePropertyType.Number, "0"));

            nodes.Register(
                new NodeDescriptor(
                    "world.trap",
                    "World",
                    "Places a trap.",
                    false)
                    .WithTitle("Place Trap")
                    .In("In")
                    .Out("Out")
                    .Out("Trap", "ref")
                    .Field("type", "Trap type", NodePropertyType.Item)
                    .Field("damage", "Damage", NodePropertyType.Number, "20")
                    .Field("passive", "Passive trigger", NodePropertyType.Boolean, "false")
                    .Field("reset", "Reset (seconds)", NodePropertyType.Number, "0"));

            nodes.Register(
                new NodeDescriptor(
                    "world.teleport",
                    "World",
                    "Moves a creature to a fixed point on a facet.",
                    false)
                    .WithTitle("Teleport")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Field("map", "Facet (empty = the same one)", NodePropertyType.Text)
                    .Field("x", "X", NodePropertyType.Number, "0")
                    .Field("y", "Y", NodePropertyType.Number, "0")
                    .Field("z", "Z", NodePropertyType.Number, "0"));

            nodes.Register(
                new NodeDescriptor(
                    "world.fireField",
                    "World",
                    "Lays a line of unsaved fire tiles that burn what stands on them.",
                    false)
                    .WithTitle("Fire Field")
                    .In("In")
                    .Out("Out")
                    .Out("Fields", "ref")
                    .Field("length", "Tiles in the line", NodePropertyType.Number, "3")
                    .Field("duration", "Seconds on fire", NodePropertyType.Number, "25")
                    .Field("damageMin", "Damage min (per second)", NodePropertyType.Number, "2")
                    .Field("damageMax", "Damage max (per second)", NodePropertyType.Number, "4")
                    .Choice("targets", "Targets", "players", "players", "all")
                    .Choice("direction", "Direction", "south", "south", "east"));

            nodes.Register(
                new NodeDescriptor(
                    "ability.fireColumn",
                    "Abilities",
                    "Lays a line of fire tiles towards the creature's target, with a screen flash.",
                    false)
                    .WithTitle("Fire Column")
                    .In("In")
                    .Out("Out")
                    .Out("Fields", "ref")
                    .Field("length", "Tiles in the column", NodePropertyType.Number, "8")
                    .Field("duration", "Seconds on fire", NodePropertyType.Number, "28")
                    .Field("damageMin", "Damage min (per second)", NodePropertyType.Number, "2")
                    .Field("damageMax", "Damage max (per second)", NodePropertyType.Number, "4")
                    .Choice("targets", "Targets", "players", "players", "all")
                    .Field("flash", "Screen flash", NodePropertyType.Boolean, "true")
                    .Field("cooldown", "Cooldown (seconds)", NodePropertyType.Number, "30"));

            nodes.Register(
                new NodeDescriptor(
                    "ability.meteorShower",
                    "Abilities",
                    "Calls the crimson meteor down on a target: a tick sequence with one damage pulse.",
                    false)
                    .WithTitle("Meteor Shower")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Field("radius", "Box half-width (tiles)", NodePropertyType.Number, "2")
                    .Field("ticks", "Ticks (250 ms each)", NodePropertyType.Number, "25")
                    .Field("damageMin", "Damage min", NodePropertyType.Number, "70")
                    .Field("damageMax", "Damage max", NodePropertyType.Number, "125")
                    .Field("fieldChance", "Fire tile chance (%)", NodePropertyType.Number, "33")
                    .Field("fieldDuration", "Fire tile seconds", NodePropertyType.Number, "25")
                    .Choice("targets", "Targets", "players", "players", "all")
                    .Field("cooldown", "Cooldown (seconds)", NodePropertyType.Number, "60"));

            nodes.Register(
                new NodeDescriptor(
                    "ability.gaze",
                    "Abilities",
                    "Freezes a target in stone for a while when the creature has line of sight to it.",
                    false)
                    .WithTitle("Gaze")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Field("duration", "Seconds frozen", NodePropertyType.Number, "8")
                    .Field("chance", "Chance (%)", NodePropertyType.Number, "50")
                    .Field("cooldown", "Cooldown (seconds)", NodePropertyType.Number, "45")
                    .Choice("targets", "Targets", "players", "players", "all"));

            nodes.Register(
                new NodeDescriptor(
                    "ability.statusEffect",
                    "Abilities",
                    "Paralyzes, freezes or poisons a target for a while.",
                    false)
                    .WithTitle("Status Effect")
                    .In("In")
                    .In("Target", "ref")
                    .Out("Out")
                    .Choice("effect", "Effect", "paralyze", "paralyze", "freeze", "poison")
                    .Field("duration", "Seconds", NodePropertyType.Number, "5")
                    .Choice("poison", "Poison level", "regular", "lesser", "regular", "greater", "deadly", "lethal")
                    .Field("chance", "Chance (%)", NodePropertyType.Number, "100")
                    .Field("cooldown", "Cooldown (seconds)", NodePropertyType.Number, "0"));

            nodes.Register(
                new NodeDescriptor(
                    "region.damage",
                    "World",
                    "Marks a rectangle that damages whatever stands in it, then removes itself.",
                    false)
                    .WithTitle("Damage Region")
                    .In("In")
                    .Out("Out")
                    .Field("width", "Width (tiles)", NodePropertyType.Number, "4")
                    .Field("height", "Height (tiles)", NodePropertyType.Number, "4")
                    .Field("duration", "Seconds it exists", NodePropertyType.Number, "60")
                    .Field("interval", "Seconds between hits", NodePropertyType.Number, "1")
                    .Field("damageMin", "Damage min", NodePropertyType.Number, "2")
                    .Field("damageMax", "Damage max", NodePropertyType.Number, "4")
                    .Choice("targets", "Targets", "players", "players", "all")
                    .Field("message", "Message on each hit", NodePropertyType.Text));

            nodes.Register(
                new NodeDescriptor(
                    "world.sign",
                    "World",
                    "Places a sign with text.",
                    false)
                    .WithTitle("Place Sign")
                    .In("In")
                    .Out("Out")
                    .Out("Sign", "ref")
                    .Field("type", "Sign type", NodePropertyType.Item, "Sign")
                    .Field("text", "Text", NodePropertyType.TextList));

            // ---------------- flow ----------------

            nodes.Register(
                new NodeDescriptor(
                    "flow.branch",
                    "Flow",
                    "Chooses an output from a condition.",
                    false)
                    .WithTitle("Branch")
                    .In("In")
                    .In("Condition", "bool")
                    .Out("True")
                    .Out("False")
                    .Field("condition", "Default", NodePropertyType.Boolean, "true"));

            nodes.Register(
                new NodeDescriptor(
                    "flow.chance",
                    "Flow",
                    "Takes an output with a percentage chance.",
                    false)
                    .WithTitle("Chance Gate")
                    .In("In")
                    .Out("Hit")
                    .Out("Miss")
                    .Field("percent", "Chance %", NodePropertyType.Number, "50"));

            nodes.Register(
                new NodeDescriptor(
                    "flow.delay",
                    "Flow",
                    "Runs its output after a delay, never shorter than one second.",
                    false)
                    .WithTitle("Delay")
                    .In("In")
                    .Out("Out")
                    .Field("seconds", "Seconds (minimum 1)", NodePropertyType.Number, "1"));

            nodes.Register(
                new NodeDescriptor(
                    "flow.foreach",
                    "Flow",
                    "Runs its output once per item in a list.",
                    false)
                    .WithTitle("For Each")
                    .In("In")
                    .In("List", "ref")
                    .Out("Body")
                    .Out("Done"));

            // ---------------- values ----------------

            nodes.Register(
                new NodeDescriptor(
                    "value.list",
                    "Values",
                    "Produces a list of text values for flow.foreach and other list inputs.",
                    false)
                    .WithTitle("List")
                    .Out("Values", "ref")
                    .Field("items", "Items (one per line)", NodePropertyType.TextList));

            nodes.Register(
                new NodeDescriptor(
                    "value.random",
                    "Values",
                    "Produces a random integer in a range.",
                    false)
                    .WithTitle("Random Int")
                    .Out("Value", "number")
                    .Field("min", "Min", NodePropertyType.Number, "0")
                    .Field("max", "Max", NodePropertyType.Number, "10"));

            nodes.Register(
                new NodeDescriptor(
                    "value.constant",
                    "Values",
                    "Produces a constant integer.",
                    false)
                    .WithTitle("Constant")
                    .Out("Value", "number")
                    .Field("value", "Value", NodePropertyType.Number, "0"));

            FillVocabulary(nodes);
        }

        //
        // A Choice that names a shared vocabulary carries that source name
        // only, because the list used to live in the page. The descriptors
        // are already registered, so the options can be filled here once
        // from this file's copy of the same lists.
        //
        private static void FillVocabulary(NodeRegistry nodes)
        {
            foreach (NodeDescriptor descriptor in nodes.All())
            {
                foreach (NodePropertyDescriptor property in descriptor.Properties)
                {
                    FillProperty(property);
                }
            }
        }

        private static void FillProperty(NodePropertyDescriptor property)
        {
            if (property == null)
            {
                return;
            }

            if (property.Type == NodePropertyType.Choice &&
                property.Options.Count == 0 &&
                !string.IsNullOrEmpty(property.Source) &&
                Vocabulary.TryGetValue(property.Source, out string[] options))
            {
                property.WithOptions(options);
            }

            foreach (NodePropertyDescriptor column in property.Columns)
            {
                FillProperty(column);
            }
        }
    }
}
