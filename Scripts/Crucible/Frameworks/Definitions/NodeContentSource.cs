using Server.Crucible.Definitions;

namespace Server.Crucible.Content
{
    //
    // Contributes the node vocabulary the graph engine executes.
    //
    // PrototypeGraph's switch is still the executor. This source mirrors
    // its ids so validation can reject a typo at save time and the editor
    // has one list to read. Adding a node family means adding it here
    // alongside the executor; the two deliberately live next to each
    // other.
    //
    public sealed class NodeContentSource : IContentSource
    {
        public string Name
        {
            get { return "nodes"; }
        }

        public void Contribute(ContentRegistry registry, NodeRegistry nodes)
        {
            // Events
            nodes.Register(
                new NodeDescriptor(
                    "event.onDeath",
                    "Events",
                    "Runs when the creature dies.",
                    false)
                    .WithPin("exec", 0, NodePinDirection.Exec, "exec")
                    .WithPin("corpse", 1, NodePinDirection.Data, "corpse")
                    .WithPin("killer", 2, NodePinDirection.Data, "mobile")
                    .WithPin("creature", 3, NodePinDirection.Data, "creature"));

            nodes.Register(
                new NodeDescriptor(
                    "event.onThink",
                    "Events",
                    "Runs on each think tick.",
                    false)
                    .WithPin("exec", 0, NodePinDirection.Exec, "exec")
                    .WithPin("self", 1, NodePinDirection.Data, "creature"));

            nodes.Register(
                new NodeDescriptor(
                    "event.onDoubleClick",
                    "Events",
                    "Runs when the creature is double-clicked.",
                    false)
                    .WithPin("exec", 0, NodePinDirection.Exec, "exec")
                    .WithPin("user", 1, NodePinDirection.Data, "mobile"));

            nodes.Register(
                new NodeDescriptor(
                    "event.onProximity",
                    "Events",
                    "Runs when a mobile comes within range.",
                    false)
                    .WithPin("exec", 0, NodePinDirection.Exec, "exec")
                    .WithPin("user", 1, NodePinDirection.Data, "mobile"));

            // Creatures
            nodes.Register(
                new NodeDescriptor(
                    "creature.spawn",
                    "Creatures",
                    "Spawns a creature type, optionally repeated, named and hued.",
                    true)
                    .WithProperty("type", NodePropertyType.Reference, true, string.Empty)
                    .WithProperty("count", NodePropertyType.Number, false, "1")
                    .WithProperty("name", NodePropertyType.Text, false, string.Empty)
                    .WithProperty("hue", NodePropertyType.Number, false, "0"));
            Declarative(nodes, "creature.group", "Creatures", "Spawns a group of related creatures around the host.");
            Declarative(nodes, "creature.identity", "Creatures", "Sets the public identity: name, title and hue.");
            Declarative(nodes, "creature.taming", "Creatures", "Sets taming difficulty and control slots.");
            Declarative(nodes, "creature.tribe", "Creatures", "Sets the creature's tribe and opposition.");

            // Items
            nodes.Register(new NodeDescriptor("item.create", "Items", "Creates an item and attaches it to the creature or container.", true));
            nodes.Register(new NodeDescriptor("item.resource", "Items", "Creates a stack of a resource with an amount range.", true));
            nodes.Register(new NodeDescriptor("item.container", "Items", "Creates a container and makes it the active target for fills.", true));
            nodes.Register(new NodeDescriptor("item.fill", "Items", "Fills the active container with generated items.", true));
            nodes.Register(new NodeDescriptor("item.give", "Items", "Moves an item into a pack or container.", false));
            nodes.Register(new NodeDescriptor("item.equip", "Items", "Equips an item on the creature.", false));
            nodes.Register(new NodeDescriptor("item.artifact", "Items", "Applies artifact level and attributes to an item.", true));

            // Stats and skill
            Declarative(nodes, "creature.stats", "Stats", "Sets hits, stamina, mana and the raw stat values.");
            Declarative(nodes, "creature.skills", "Stats", "Sets skill values.");
            Declarative(nodes, "creature.resist", "Stats", "Sets physical and elemental resistances.");
            nodes.Register(new NodeDescriptor("creature.ai", "Stats", "Sets the AI profile and fight mode.", false));

            // Equipment
            nodes.Register(new NodeDescriptor("weapon.config", "Equipment", "Configures a weapon's damage, speed and durability.", false));
            nodes.Register(new NodeDescriptor("armor.config", "Equipment", "Configures an armor piece's rating and durability.", false));

            // Loot
            Declarative(nodes, "loot.pack", "Loot", "Creates the loot pack.");
            Declarative(nodes, "loot.item", "Loot", "Places a weighted item in the loot pack.");
            Declarative(nodes, "loot.gold", "Loot", "Places a gold range in the loot pack.");

            // Vendor
            Declarative(nodes, "vendor.catalogue", "Vendor", "Defines the buy and sell catalogue of a vendor.");

            // Abilities (capability wiring; the capability registry owns the ids)
            nodes.Register(new NodeDescriptor("ability.powerWordKill", "Abilities", "Grants the Power Word Kill special ability.", false));
            nodes.Register(new NodeDescriptor("ability.summonAdds", "Abilities", "Grants the Summon Adds special ability and its templates.", false));
            nodes.Register(new NodeDescriptor("ability.summonUndead", "Abilities", "Alias of ability.summonAdds kept for older definitions.", false));

            // World
            nodes.Register(new NodeDescriptor("world.door", "World", "Places a working door.", false));
            nodes.Register(new NodeDescriptor("world.trap", "World", "Places a trap.", false));
            nodes.Register(new NodeDescriptor("world.sign", "World", "Places a sign with text.", false));

            // Flow
            nodes.Register(
                new NodeDescriptor("flow.branch", "Flow", "Chooses an output from a condition.", false)
                    .WithProperty("condition", NodePropertyType.Boolean, false, "true"));

            nodes.Register(
                new NodeDescriptor("flow.chance", "Flow", "Takes an output with a percentage chance.", false)
                    .WithProperty("percent", NodePropertyType.Number, false, "50"));

            nodes.Register(
                new NodeDescriptor("flow.delay", "Flow", "Runs its output after a delay.", false)
                    .WithProperty("seconds", NodePropertyType.Number, false, "1"));

            nodes.Register(new NodeDescriptor("flow.foreach", "Flow", "Runs its output once per item in a list.", false));

            // Values
            nodes.Register(
                new NodeDescriptor("value.random", "Values", "Produces a random integer in a range.", false)
                    .WithProperty("min", NodePropertyType.Number, false, "0")
                    .WithProperty("max", NodePropertyType.Number, false, "10"));

            nodes.Register(
                new NodeDescriptor("value.constant", "Values", "Produces a constant integer.", false)
                    .WithProperty("value", NodePropertyType.Number, false, "0"));
        }

        private static void Declarative(
            NodeRegistry nodes,
            string id,
            string category,
            string description)
        {
            nodes.Register(new NodeDescriptor(id, category, description, true));
        }
    }
}
