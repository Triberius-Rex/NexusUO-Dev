// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

using Server;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Diagnostics;
using Server.Engines.XmlSpawner2;
using Server.Items;
using Server.Mobiles;
using Server.Network;
using Server.Spells;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // Runtime for a definition's behaviour graph.
    //
    // A definition is inheritance (baseType + overrides) plus a graph of
    // nodes. Both live in the same JSON file; the graph is the optional
    // half. Two things happen with it:
    //
    //   1. Build pass (ApplyCreature): the nodes that describe the
    //      creature being built - stats, skills, resistances, AI,
    //      identity, taming, mount and loot - run once, in graph order, with
    //      the new creature as their target. Placing one of these nodes
    //      is therefore enough; no wiring is required.
    //
    //   2. Event pass (RunEvent): event.onDeath / event.onThink /
    //      event.onDoubleClick start an exec chain that runs when the
    //      event fires. Chains may use every node: creation, items,
    //      world placement, flow and values.
    //
    // Data pins are pull-based. A ref/number/bool input with an edge is
    // read from the source node's output (value.* nodes are evaluated
    // on demand); an unwired input falls back to the node's own props,
    // then to the current creation target, then to the event subject.
    //
    // The graph is immutable after Parse, so one instance can serve any
    // number of spawns and deserialised creatures.
    //
    public sealed class PrototypeGraph
    {
        public const int MaxChainSteps = 512;

        //
        // The shortest a flow.delay continuation may wait. A delayed step runs
        // after the chain that scheduled it has ended, so the attachment's
        // re-entrancy guard is released by then: a zero delay would turn a
        // self-damaging loop into a loop that runs once per timer tick, with a
        // fresh context each time. One second matches the shortest think
        // interval and bounds that loop to one pass a second.
        //
        public const double MinDelaySeconds = 1.0;

        private static readonly Dictionary<string, CacheEntry> _cache =
            new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        private sealed class CacheEntry
        {
            public DateTime Written;
            public PrototypeGraph Graph;
        }

        private readonly Dictionary<string, GraphNode> _nodes =
            new Dictionary<string, GraphNode>(StringComparer.Ordinal);

        private readonly Dictionary<string, List<GraphEdge>> _outgoing =
            new Dictionary<string, List<GraphEdge>>(StringComparer.Ordinal);

        private readonly Dictionary<string, List<GraphEdge>> _incoming =
            new Dictionary<string, List<GraphEdge>>(StringComparer.Ordinal);

        private readonly List<GraphEdge> _edges = new List<GraphEdge>();

        private static int _nesting;

        public bool IsEmpty { get; private set; }

        public IEnumerable<GraphNode> Nodes => _nodes.Values;

        // ============================================================
        //  PARSE AND CACHE
        // ============================================================

        public static PrototypeGraph Parse(JsonElement root)
        {
            var graph = new PrototypeGraph();

            if (root.ValueKind != JsonValueKind.Object)
            {
                graph.IsEmpty = true;
                return graph;
            }

            if (root.TryGetProperty("nodes", out JsonElement nodes) &&
                nodes.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in nodes.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string id = Str(entry, "id");
                    string type = Str(entry, "type");

                    if (id.Length == 0 || type.Length == 0 || graph._nodes.ContainsKey(id))
                    {
                        continue;
                    }

                    var node = new GraphNode
                    {
                        Id = id,
                        Type = type,
                        X = Int(entry, "x"),
                        Y = Int(entry, "y")
                    };

                    if (entry.TryGetProperty("props", out JsonElement props) &&
                        props.ValueKind == JsonValueKind.Object)
                    {
                        foreach (JsonProperty property in props.EnumerateObject())
                        {
                            node.Props[property.Name] = property.Value.Clone();
                        }
                    }

                    graph._nodes[id] = node;
                }
            }

            if (root.TryGetProperty("connections", out JsonElement links) &&
                links.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in links.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string fromNode = PinString(entry, "from");
                    string toNode = PinString(entry, "to");

                    if (fromNode.Length == 0 || toNode.Length == 0)
                    {
                        continue;
                    }

                    if (!graph._nodes.ContainsKey(fromNode) ||
                        !graph._nodes.ContainsKey(toNode))
                    {
                        continue;
                    }

                    var edge = new GraphEdge
                    {
                        FromNode = fromNode,
                        FromPin = Pin(entry, "from"),
                        ToNode = toNode,
                        ToPin = Pin(entry, "to")
                    };

                    graph._edges.Add(edge);
                    graph.Index(edge);
                }
            }

            graph.IsEmpty = graph._nodes.Count == 0;
            return graph;
        }

        private void Index(GraphEdge edge)
        {
            if (!_outgoing.TryGetValue(edge.FromNode, out List<GraphEdge> outList))
            {
                outList = new List<GraphEdge>();
                _outgoing[edge.FromNode] = outList;
            }

            outList.Add(edge);

            if (!_incoming.TryGetValue(edge.ToNode, out List<GraphEdge> inList))
            {
                inList = new List<GraphEdge>();
                _incoming[edge.ToNode] = inList;
            }

            inList.Add(edge);
        }

        //
        // Definitions are read from disk for runtime events, so a graph
        // is cached against the file's write time: editing the JSON and
        // respawning (or waiting for the next think tick) picks up the
        // change without a server restart.
        //
        public static PrototypeGraph Load(string definitionId)
        {
            if (string.IsNullOrWhiteSpace(definitionId))
            {
                return null;
            }

            string path = DefinitionSpawner.FindFile(
                definitionId.Trim().ToLowerInvariant());

            if (path == null)
            {
                return null;
            }

            DateTime written = File.GetLastWriteTimeUtc(path);

            if (_cache.TryGetValue(path, out CacheEntry cached) &&
                cached.Written == written)
            {
                return cached.Graph;
            }

            try
            {
                using JsonDocument document =
                    JsonDocument.Parse(File.ReadAllText(path));

                PrototypeGraph graph = Parse(document.RootElement);

                _cache[path] = new CacheEntry
                {
                    Written = written,
                    Graph = graph
                };

                return graph;
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Definition] Graph '{definitionId}' could not be read: " +
                    $"{ex.Message}");

                return null;
            }
        }

        // ============================================================
        //  BUILD PASS
        // ============================================================

        //
        // Nodes that describe the creature being built. They run in
        // graph order with the new creature as the default target, so
        // an author who drops a Set Stats node gets stats without
        // wiring anything up.
        //
        private static readonly HashSet<string> _declarative =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "creature.stats",
                "creature.skills",
                "creature.resist",
                "creature.ai",
                "creature.identity",
                "creature.taming",
                "creature.tribe",
                "creature.faction",
                "creature.mount",
                "creature.equipment",
                "loot.pack",
                "loot.item",
                "loot.gold",
                "vendor.catalogue"
            };

        //
        // Every node type Execute accepts. NodeContentSource declares the
        // matching descriptors; VerifyRegistry compares the two lists so
        // a node cannot be implemented without a palette entry, or
        // declared without an implementation, in silence. Adding a node
        // means adding its id here and its descriptor there.
        //
        public static readonly string[] NodeIds =
        {
            "event.onDeath",
            "event.onDoubleClick",
            "event.onThink",
            "event.onProximity",
            "event.onDamaged",
            "event.onSpellDamaged",
            "event.onGaveMelee",
            "creature.spawn",
            "creature.group",
            "creature.identity",
            "creature.taming",
            "creature.tribe",
            "creature.faction",
            "creature.mount",
            "creature.equipment",
            "item.create",
            "item.resource",
            "item.container",
            "item.fill",
            "item.give",
            "item.equip",
            "item.artifact",
            "ability.castSpell",
            "ability.powerWordKill",
            "ability.summonAdds",
            "ability.summonUndead",
            "ability.fireColumn",
            "ability.gaze",
            "ability.statusEffect",
            "ability.meteorShower",
            "creature.stats",
            "creature.skills",
            "creature.resist",
            "creature.ai",
            "weapon.config",
            "armor.config",
            "loot.pack",
            "loot.item",
            "loot.gold",
            "vendor.catalogue",
            "world.door",
            "world.trap",
            "world.sign",
            "world.fireField",
            "world.teleport",
            "region.damage",
            "flow.branch",
            "flow.chance",
            "flow.delay",
            "flow.foreach",
            "value.list",
            "value.random",
            "value.constant"
        };

        //
        // The drift check. Returns one line per mismatch, empty when the
        // executor and the descriptor ledger agree. It never throws: a
        // mismatch is reported at startup and in /api/proto/nodes, and
        // the shard keeps running, because taking a live world down over
        // a palette entry is worse than a loud line.
        //
        public static List<string> VerifyRegistry()
        {
            var problems = new List<string>();
            var implemented = new HashSet<string>(
                NodeIds,
                StringComparer.OrdinalIgnoreCase);
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (NodeDescriptor descriptor in NodeRegistry.Current.All())
            {
                declared.Add(descriptor.Id);

                if (!implemented.Contains(descriptor.Id))
                {
                    problems.Add(
                        "Descriptor exists without an implementation: " +
                        descriptor.Id);
                }
            }

            foreach (string id in NodeIds)
            {
                if (!declared.Contains(id))
                {
                    problems.Add(
                        "Implementation exists without a descriptor: " + id);
                }
            }

            return problems;
        }

        public void ApplyCreature(BaseCreature creature, SpawnResult result)
        {
            if (IsEmpty || creature == null)
            {
                return;
            }

            var context = new GraphContext(result)
            {
                Subject = creature,
                Creature = creature
            };

            foreach (GraphNode node in _nodes.Values)
            {
                if (!_declarative.Contains(node.Type))
                {
                    continue;
                }

                try
                {
                    Execute(node, context);
                }
                catch (Exception ex)
                {
                    Warn(context, $"{node.Type} ({node.Id}) failed: {ex.Message}");
                }
            }
        }

        public void ApplyItem(Item item, SpawnResult result)
        {
            if (IsEmpty || item == null)
            {
                return;
            }

            var context = new GraphContext(result)
            {
                Current = item
            };

            foreach (GraphNode node in _nodes.Values)
            {
                if (!_declarative.Contains(node.Type))
                {
                    continue;
                }

                try
                {
                    Execute(node, context);
                }
                catch (Exception ex)
                {
                    Warn(context, $"{node.Type} ({node.Id}) failed: {ex.Message}");
                }
            }
        }

        //
        // Build-pass nodes run once when the creature is built, whether or not
        // anything is wired to them. If one is also reachable from an event
        // node, the same node runs again on every event - so stats, loot or
        // vendor stock can be applied twice. Save validation refuses the
        // document so the author removes the extra event wiring instead of
        // discovering a second batch in the world.
        //
        public static List<string> DoubleRunErrors(JsonElement root)
        {
            var errors = new List<string>();

            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("nodes", out JsonElement nodes) ||
                nodes.ValueKind != JsonValueKind.Array)
            {
                return errors;
            }

            var types = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            var outgoing = new Dictionary<string, List<string>>(
                StringComparer.OrdinalIgnoreCase);

            foreach (JsonElement entry in nodes.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string id = Str(entry, "id");
                string type = Str(entry, "type");

                if (id.Length == 0 || type.Length == 0 || types.ContainsKey(id))
                {
                    continue;
                }

                types[id] = type;
                order.Add(id);
                outgoing[id] = new List<string>();
            }

            if (root.TryGetProperty(
                    "connections",
                    out JsonElement links) &&
                links.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement link in links.EnumerateArray())
                {
                    if (link.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string from = PinString(link, "from");
                    string to = PinString(link, "to");

                    if (from.Length == 0 || to.Length == 0 ||
                        !types.ContainsKey(from) || !types.ContainsKey(to))
                    {
                        continue;
                    }

                    outgoing[from].Add(to);
                }
            }

            var visited = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<string>();

            foreach (string id in order)
            {
                if (types[id].StartsWith(
                        "event.",
                        StringComparison.OrdinalIgnoreCase) &&
                    visited.Add(id))
                {
                    pending.Enqueue(id);
                }
            }

            while (pending.Count > 0)
            {
                string current = pending.Dequeue();

                if (!outgoing.TryGetValue(current, out List<string> next))
                {
                    continue;
                }

                foreach (string target in next)
                {
                    if (visited.Add(target))
                    {
                        pending.Enqueue(target);
                    }
                }
            }

            foreach (string id in order)
            {
                if (!visited.Contains(id) || !_declarative.Contains(types[id]))
                {
                    continue;
                }

                errors.Add(
                    $"Node '{id}' ({types[id]}) is a build-pass node reached " +
                    "from an event chain; it runs when the creature is built " +
                    "and again when the event fires. Remove the connection or " +
                    "use a separate node.");
            }

            return errors;
        }

        // ============================================================
        //  EVENT PASS
        // ============================================================

        public bool HasEvent(string eventType)
        {
            return _nodes.Values.Any(node =>
                Same(node.Type, eventType));
        }

        public IEnumerable<string> EventTypes =>
            _nodes.Values
                .Where(node => node.Type.StartsWith("event.", StringComparison.OrdinalIgnoreCase))
                .Select(node => node.Type)
                .Distinct(StringComparer.OrdinalIgnoreCase);

        //
        // Think interval: the slowest think node wins, never below a
        // second. 0 means the graph has no think node.
        //
        public int ThinkIntervalSeconds
        {
            get
            {
                int seconds = 0;

                foreach (GraphNode node in _nodes.Values)
                {
                    if (Same(node.Type, "event.onThink"))
                    {
                        seconds = Math.Max(seconds, GetInt(node, "interval", 1));
                    }
                }

                return seconds <= 0 ? 0 : Math.Max(1, seconds);
            }
        }

        //
        // Proximity: the widest radius and the longest cooldown win, so
        // two proximity nodes on one definition do not shadow each
        // other. A radius of 0 means the graph has no proximity node.
        //
        public int ProximityRadius
        {
            get
            {
                int radius = 0;

                foreach (GraphNode node in _nodes.Values)
                {
                    if (Same(node.Type, "event.onProximity"))
                    {
                        radius = Math.Max(radius, GetInt(node, "radius", 3));
                    }
                }

                return radius;
            }
        }

        public int ProximityCooldown
        {
            get
            {
                int seconds = 10;

                foreach (GraphNode node in _nodes.Values)
                {
                    if (Same(node.Type, "event.onProximity"))
                    {
                        seconds = Math.Max(
                            seconds,
                            GetInt(node, "cooldown", 10));
                    }
                }

                return Math.Max(0, seconds);
            }
        }

        public void RunEvent(string eventType, GraphContext context)
        {
            if (IsEmpty || context == null)
            {
                return;
            }

            foreach (GraphNode node in _nodes.Values.ToArray())
            {
                if (!Same(node.Type, eventType))
                {
                    continue;
                }

                ExecuteChain(node, context);
            }
        }

        private void ExecuteChain(GraphNode node, GraphContext context)
        {
            int? output = Execute(node, context);

            if (output.HasValue)
            {
                Continue(node, output.Value, context);
            }
        }

        private void Continue(GraphNode node, int pin, GraphContext context)
        {
            if (!_outgoing.TryGetValue(node.Id, out List<GraphEdge> edges))
            {
                return;
            }

            foreach (GraphEdge edge in edges.ToArray())
            {
                if (edge.FromPin != pin)
                {
                    continue;
                }

                if (!_nodes.TryGetValue(edge.ToNode, out GraphNode next))
                {
                    continue;
                }

                if (++context.Steps > MaxChainSteps)
                {
                    Warn(context, "Graph chain stopped: it exceeded 512 steps.");
                    return;
                }

                ExecuteChain(next, context);
            }
        }

        // ============================================================
        //  DATA PINS
        // ============================================================

        private object ReadInput(GraphNode node, int pin, GraphContext context)
        {
            if (!_incoming.TryGetValue(node.Id, out List<GraphEdge> edges))
            {
                return null;
            }

            GraphEdge edge = edges.FirstOrDefault(candidate =>
                candidate.ToPin == pin);

            if (edge == null)
            {
                return null;
            }

            if (!_nodes.TryGetValue(edge.FromNode, out GraphNode source))
            {
                return null;
            }

            return ReadOutput(source, edge.FromPin, context);
        }

        private object ReadOutput(
            GraphNode node,
            int pin,
            GraphContext context)
        {
            string key = Key(node.Id, pin);

            if (context.Values.TryGetValue(key, out object value))
            {
                return value;
            }

            //
            // Pure nodes have no exec input, so they are evaluated when
            // something reads them rather than when a chain reaches them.
            //
            if (Same(node.Type, "value.random"))
            {
                int min = GetInt(node, "min", 0);
                int max = GetInt(node, "max", 10);

                value = Utility.RandomMinMax(
                    Math.Min(min, max),
                    Math.Max(min, max));

                context.Values[key] = value;
                return value;
            }

            if (Same(node.Type, "value.constant"))
            {
                value = GetInt(node, "value", 0);
                context.Values[key] = value;
                return value;
            }

            if (Same(node.Type, "value.list"))
            {
                value = GetLines(node, "items");
                context.Values[key] = value;
                return value;
            }

            return null;
        }

        private T Input<T>(GraphNode node, int pin, GraphContext context)
            where T : class
        {
            return ReadInput(node, pin, context) as T;
        }

        private static string Key(string nodeId, int pin)
        {
            return nodeId + ":" + pin.ToString(CultureInfo.InvariantCulture);
        }

        private static void Set(
            GraphContext context,
            GraphNode node,
            int pin,
            object value)
        {
            context.Values[Key(node.Id, pin)] = value;
        }

        // ============================================================
        //  EXECUTION
        // ============================================================

        //
        // Returns the exec output pin to follow, or null when the node
        // drives its continuation itself (delay) or has no exec out.
        //
        private int? Execute(GraphNode node, GraphContext context)
        {
            switch (node.Type.ToLowerInvariant())
            {
                case "event.ondeath":
                    Set(context, node, 1, context.Corpse);
                    Set(context, node, 2, context.Killer);
                    Set(context, node, 3, context.Creature);
                    return 0;

                case "event.onthink":
                    Set(context, node, 1, context.Subject);
                    return 0;

                case "event.ondoubleclick":
                    Set(context, node, 1, context.User);
                    return 0;

                case "event.onproximity":
                    Set(context, node, 1, context.User);
                    SpeakProximity(node, context);
                    return 0;

                //
                // Both damage events carry the mobile that dealt it and the
                // amount, and expose the creature itself so a chain can
                // act on the body that was hit rather than only on the pin.
                //
                case "event.ondamaged":
                case "event.onspelldamaged":
                    Set(context, node, 1, context.Attacker);
                    Set(context, node, 2, context.Amount);
                    Set(context, node, 3, context.Creature);
                    return 0;

                //
                // The graph belongs to the creature that swung, so the
                // defender is the event's other mobile and travels in User,
                // the same way the mover does for proximity.
                //
                case "event.ongavemelee":
                    Set(context, node, 1, context.User);
                    return 0;

                case "creature.spawn":
                    return RunCreatureSpawn(node, context);

                case "creature.group":
                    return RunCreatureGroup(node, context);

                case "creature.identity":
                    return RunIdentity(node, context);

                case "creature.taming":
                    return RunTaming(node, context);

                case "creature.tribe":
                    return RunTribe(node, context);

                case "creature.faction":
                    return RunFaction(node, context);

                case "creature.mount":
                    return RunMount(node, context);

                case "creature.equipment":
                    return RunEquipment(node, context);

                case "item.create":
                case "item.resource":
                    return RunItemCreate(node, context);

                case "item.container":
                    return RunContainerCreate(node, context);

                case "item.fill":
                    return RunFill(node, context);

                case "item.give":
                    return RunGive(node, context);

                case "item.equip":
                    return RunEquip(node, context);

                case "item.artifact":
                    return RunArtifact(node, context);

                case "creature.stats":
                    return RunStats(node, context);

                case "creature.skills":
                    return RunSkills(node, context);

                case "creature.resist":
                    return RunResistances(node, context);

                case "creature.ai":
                    return RunAI(node, context);

                case "weapon.config":
                    return RunWeapon(node, context);

                case "armor.config":
                    return RunArmor(node, context);

                case "loot.pack":
                    return RunLootPack(node, context);

                case "loot.item":
                    return RunLootItem(node, context);

                case "loot.gold":
                    return RunLootGold(node, context);

                case "vendor.catalogue":
                    return RunVendorCatalogue(node, context);

                case "ability.castspell":
                    return RunCastSpell(node, context);

                case "ability.powerwordkill":
                    return RunPowerWordKill(node, context);

                case "ability.summonadds":
                    return RunSummonAdds(node, context);

                // The node was `ability.summonUndead` before it was made
                // generic; definitions authored against the old id still run.
                case "ability.summonundead":
                    return RunSummonAdds(node, context);

                case "world.door":
                    return RunDoor(node, context);

                case "world.trap":
                    return RunTrap(node, context);

                case "world.sign":
                    return RunSign(node, context);

                case "world.firefield":
                    return RunFireField(node, context);

                case "world.teleport":
                    return RunTeleport(node, context);

                case "ability.firecolumn":
                    return RunFireColumn(node, context);

                case "ability.gaze":
                    return RunGaze(node, context);

                case "ability.statuseffect":
                    return RunStatusEffect(node, context);

                case "ability.meteorshower":
                    return RunMeteorShower(node, context);

                case "region.damage":
                    return RunDamageRegion(node, context);

                case "flow.branch":
                    return ReadInput(node, 1, context) is bool wired
                        ? (wired ? 0 : 1)
                        : (GetBool(node, "condition", true) ? 0 : 1);

                case "flow.chance":
                    return Utility.RandomDouble() * 100.0 <
                           GetDouble(node, "percent", 50.0)
                        ? 0
                        : 1;

                case "flow.delay":
                    {
                        double seconds = Math.Max(
                            MinDelaySeconds,
                            GetDouble(node, "seconds", 1.0));

                        Timer.DelayCall(
                            TimeSpan.FromSeconds(seconds),
                            () => Continue(node, 0, context));

                        return null;
                    }

                case "flow.foreach":
                    return RunForEach(node, context);

                default:
                    Warn(context, $"Unknown node type '{node.Type}'.");
                    return 0;
            }
        }

        // ------------------------------------------------------------
        //  Creatures
        // ------------------------------------------------------------

        private int? RunCreatureSpawn(GraphNode node, GraphContext context)
        {
            string type = GetString(node, "type");
            int count = Math.Max(1, GetInt(node, "count", 1));
            string name = GetString(node, "name");
            int hue = GetInt(node, "hue", 0);

            object last = null;

            for (int i = 0; i < count; i++)
            {
                object created = CreateEntity(type, context);

                if (created == null)
                {
                    break;
                }

                if (created is Mobile mobile)
                {
                    if (name.Length > 0)
                    {
                        mobile.Name = name;
                    }

                    if (hue != 0)
                    {
                        mobile.Hue = hue;
                    }

                    Place(mobile, context);
                }

                last = created;
            }

            Set(context, node, 1, last);
            context.Current = last;

            return 0;
        }

        private int? RunCreatureGroup(GraphNode node, GraphContext context)
        {
            string type = GetString(node, "type");
            int count = Math.Max(1, GetInt(node, "count", 3));
            int radius = Math.Max(1, GetInt(node, "radius", 6));

            Mobile origin = context.Current as Mobile ??
                             context.Creature ??
                             context.Subject;

            Map map = origin?.Map;
            Point3D center = origin?.Location ?? new Point3D(0, 0, 0);

            var created = new List<BaseCreature>();

            if (map == null)
            {
                Warn(context, "creature.group needs a location.");
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    if (CreateEntity(type, context) is BaseCreature creature)
                    {
                        int x = center.X + Utility.RandomMinMax(-radius, radius);
                        int y = center.Y + Utility.RandomMinMax(-radius, radius);

                        creature.MoveToWorld(
                            new Point3D(x, y, map.GetAverageZ(x, y)),
                            map);

                        created.Add(creature);
                    }
                }
            }

            Set(context, node, 1, created);
            context.Current = created;

            return 0;
        }

        private int? RunIdentity(GraphNode node, GraphContext context)
        {
            Mobile target = MobileIn(node, 1, context);

            if (target == null)
            {
                Warn(context, "creature.identity has no target.");
                return 0;
            }

            string name = GetString(node, "name");
            string title = GetString(node, "title");
            int body = GetInt(node, "body", 0);
            int hue = GetInt(node, "hue", 0);

            if (name.Length > 0)
            {
                target.Name = name;
            }

            if (title.Length > 0)
            {
                SetProperty(target, "Title", title, context);
            }

            if (body > 0)
            {
                target.Body = body;
            }

            if (hue != 0)
            {
                target.Hue = hue;
            }

            return 0;
        }

        private int? RunTaming(GraphNode node, GraphContext context)
        {
            if (MobileIn(node, 1, context) is not BaseCreature creature)
            {
                Warn(context, "creature.taming has no creature target.");
                return 0;
            }

            creature.Tamable = GetBool(node, "tamable", true);
            creature.ControlSlots = Math.Max(0, GetInt(node, "slots", 1));

            return 0;
        }

        private int? RunTribe(GraphNode node, GraphContext context)
        {
            if (MobileIn(node, 1, context) is not BaseCreature creature)
            {
                Warn(context, "creature.tribe has no creature target.");
                return 0;
            }

            string group = GetString(node, "group").Trim();

            //
            // An empty group means "whatever the compiled class says",
            // so a node dropped on a creature by accident does not erase
            // its inheritance.
            //
            creature.TribeOverride = group.Length == 0 ? null : group;

            return 0;
        }

        private int? RunFaction(GraphNode node, GraphContext context)
        {
            if (MobileIn(node, 1, context) is not BaseCreature creature)
            {
                Warn(context, "creature.faction has no creature target.");
                return 0;
            }

            string name = GetString(node, "faction").Trim();

            if (name.Length == 0 || Same(name, "None"))
            {
                creature.FactionAllegiance = null;
                return 0;
            }

            global::Server.Factions.Faction faction = global::Server.Factions.Faction.Parse(name);

            if (faction == null)
            {
                Warn(context, $"creature.faction: unknown faction '{name}'.");
                return 0;
            }

            creature.FactionAllegiance = faction;

            return 0;
        }

        private int? RunMount(GraphNode node, GraphContext context)
        {
            BaseCreature creature = CreatureIn(node, 1, context);

            if (creature == null)
            {
                Warn(context, "creature.mount has no creature target.");
                return 0;
            }

            //
            // Mounts are drawn for human and elf bodies; gargoyles cannot
            // ride and a monster body has no mount artwork. The body is
            // read as it stands now, so a creature.identity node that
            // changes the body must come earlier in the node list.
            //
            if (!creature.Body.IsHuman || creature.Body.IsGargoyle)
            {
                Warn(
                    context,
                    "creature.mount needs a human or elf body; set the body " +
                    "before this node.");
                return 0;
            }

            if (creature.Mount != null)
            {
                Warn(context, "creature.mount: the creature is already mounted.");
                return 0;
            }

            string mountName = GetString(node, "mount").Trim();

            if (mountName.Length == 0)
            {
                Warn(context, "creature.mount needs a mount type.");
                return 0;
            }

            Type type = ScriptCompiler.FindTypeByName(mountName);

            if (type == null ||
                type.IsAbstract ||
                type.GetConstructor(Type.EmptyTypes) == null ||
                (!typeof(BaseMount).IsAssignableFrom(type) &&
                 !typeof(EtherealMount).IsAssignableFrom(type)))
            {
                Warn(context, $"creature.mount: '{mountName}' is not a mount.");
                return 0;
            }

            object created;

            try
            {
                created = Activator.CreateInstance(type);
            }
            catch (Exception ex)
            {
                Warn(
                    context,
                    $"creature.mount: '{mountName}' failed to create: " +
                    ex.Message);
                return 0;
            }

            try
            {
                if (created is EtherealMount ethereal)
                {
                    ethereal.Rider = creature;
                }
                else if (created is BaseMount mount)
                {
                    mount.Rider = creature;
                }
                else
                {
                    if (created is Mobile mobile)
                    {
                        mobile.Delete();
                    }
                    else if (created is Item item)
                    {
                        item.Delete();
                    }

                    Warn(context, $"creature.mount: '{mountName}' is not a mount.");
                    return 0;
                }
            }
            catch (Exception ex)
            {
                if (created is Mobile failedMobile)
                {
                    failedMobile.Delete();
                }
                else if (created is Item failedItem)
                {
                    failedItem.Delete();
                }

                Warn(
                    context,
                    $"creature.mount: '{mountName}' could not mount: " +
                    ex.Message);
                return 0;
            }

            CrucibleLog.Detail($"[Definition] Mount: {mountName}.");

            return 0;
        }

        private int? RunEquipment(GraphNode node, GraphContext context)
        {
            BaseCreature creature = CreatureIn(node, 1, context);

            if (creature == null)
            {
                Warn(context, "creature.equipment has no creature target.");
                return 0;
            }

            int equipped = 0;
            int rowIndex = 0;

            foreach (Row row in Rows(node, "items"))
            {
                rowIndex++;

                string typeName = row.Text("type").Trim();

                if (typeName.Length == 0)
                {
                    Warn(
                        context,
                        $"creature.equipment: row {rowIndex} has no item type.");
                    continue;
                }

                Layer layer = Layer.Invalid;
                string layerText = row.Text("layer").Trim();

                if (layerText.Length > 0 && !TryEnum(layerText, out layer))
                {
                    Warn(
                        context,
                        $"creature.equipment: row {rowIndex} has unknown layer " +
                        $"'{layerText}'.");
                    continue;
                }

                Item item = CreateItem(typeName, context);

                if (item == null)
                {
                    continue;
                }

                //
                // An empty layer falls back to the item's own normal layer.
                //
                if (layer == Layer.Invalid)
                {
                    layer = item.Layer;
                }

                if (!IsWearableLayer(layer))
                {
                    Warn(
                        context,
                        $"creature.equipment: '{typeName}' has no wearable layer " +
                        $"in row {rowIndex}.");
                    item.Delete();
                    continue;
                }

                item.Layer = layer;

                int hue = row.Int("hue", 0);

                if (hue != 0)
                {
                    item.Hue = hue;
                }

                //
                // The author chooses what is worn on this layer, so a piece
                // the base class already put there is replaced.
                //
                Item existing = creature.FindItemOnLayer(layer);

                if (existing != null)
                {
                    existing.Delete();
                }

                if (!creature.EquipItem(item))
                {
                    Warn(
                        context,
                        $"creature.equipment: '{typeName}' could not be worn on " +
                        $"layer '{layer}'.");
                    item.Delete();
                    continue;
                }

                equipped++;
            }

            if (equipped == 0)
            {
                Warn(context, "creature.equipment equipped nothing.");
            }

            //
            // Blessed is the engine's unstealable, unlootable state. Every
            // worn item is set to it, including gear inherited from the base
            // class, so the clothing does not reach the corpse.
            //
            foreach (Item worn in creature.Items)
            {
                if (worn != null &&
                    !worn.Deleted &&
                    worn.Parent == creature &&
                    IsWearableLayer(worn.Layer))
                {
                    worn.LootType = LootType.Blessed;
                }
            }

            CrucibleLog.Detail($"[Definition] Equipment: {equipped} item(s).");

            return 0;
        }

        private static bool IsWearableLayer(Layer layer)
        {
            byte value = (byte)layer;

            return value >= (byte)Layer.FirstValid &&
                   value <= (byte)Layer.LastUserValid;
        }

        // ------------------------------------------------------------
        //  Items
        // ------------------------------------------------------------

        private int? RunItemCreate(GraphNode node, GraphContext context)
        {
            bool resource = Same(node.Type, "item.resource");

            string type = GetString(node, "type");
            int amount = Math.Max(
                1,
                GetInt(node, "amount", resource ? 10 : 1));

            Item item = CreateItem(type, context);

            if (item != null)
            {
                if (amount > 1)
                {
                    try
                    {
                        item.Amount = amount;
                    }
                    catch (Exception ex)
                    {
                        Warn(context, $"'{type}' cannot stack: {ex.Message}");
                    }
                }

                int hue = GetInt(node, "hue", 0);

                if (hue != 0)
                {
                    item.Hue = hue;
                }

                string name = GetString(node, "name");

                if (name.Length > 0)
                {
                    item.Name = name;
                }

                string place = GetString(node, "place");

                if (Same(place, "corpse") &&
                    context.Corpse is Container corpse &&
                    !corpse.Deleted)
                {
                    corpse.DropItem(item);

                    CrucibleLog.Detail(
                        $"[Graph] item.create '{type}' -> " +
                        $"{item.GetType().Name} '{item.Name}' inside the corpse.");
                }
                else
                {
                    if (Same(place, "corpse"))
                    {
                        Warn(
                            context,
                            "This chain has no corpse, so the item was " +
                            "dropped on the ground.");
                    }

                    Place(item, context);

                    CrucibleLog.Detail(
                        $"[Graph] item.create '{type}' -> " +
                        $"{item.GetType().Name} '{item.Name}' at " +
                        $"{item.X},{item.Y} {item.Map}.");
                }
            }
            else
            {
                CrucibleLog.Detail(
                    $"[Graph] item.create '{type}' made nothing.");
            }

            Set(context, node, 1, item);
            context.Current = item;

            return 0;
        }

        private int? RunContainerCreate(GraphNode node, GraphContext context)
        {
            string type = GetString(node, "type");
            Item item = CreateItem(type, context);

            if (item == null)
            {
                Set(context, node, 1, null);
                return 0;
            }

            if (item is not Container container)
            {
                Warn(context, $"'{type}' is not a container.");
                item.Delete();
                Set(context, node, 1, null);
                return 0;
            }

            string name = GetString(node, "name");

            if (name.Length > 0)
            {
                container.Name = name;
            }

            Place(container, context);

            Set(context, node, 1, container);
            context.Current = container;

            return 0;
        }

        private int? RunFill(GraphNode node, GraphContext context)
        {
            Container container = Input<Container>(node, 1, context) ??
                                  context.Current as Container;

            if (container == null)
            {
                Warn(context, "item.fill needs a container.");
                return 0;
            }

            string type = GetString(node, "type");
            double chance = Clamp(GetDouble(node, "chance", 100.0));
            int min = Math.Max(1, GetInt(node, "min", 1));
            int max = Math.Max(min, GetInt(node, "max", 1));

            if (Utility.RandomDouble() * 100.0 > chance)
            {
                return 0;
            }

            Item item = CreateItem(type, context);

            if (item == null)
            {
                return 0;
            }

            int amount = Utility.RandomMinMax(min, max);

            try
            {
                item.Amount = amount;
            }
            catch
            {
                // Not stackable: one is all a single entry can hold.
            }

            container.DropItem(item);

            return 0;
        }

        private int? RunGive(GraphNode node, GraphContext context)
        {
            Mobile to = Input<Mobile>(node, 1, context) ??
                        context.Current as Mobile ??
                        context.Creature ??
                        context.Subject;

            Item item = Input<Item>(node, 2, context) ??
                        context.Current as Item;

            if (to == null || item == null)
            {
                Warn(context, "item.give needs a mobile and an item.");
                return 0;
            }

            bool bank = Same(GetString(node, "to"), "bank");

            Container target = bank ? to.BankBox : to.Backpack;

            if (target == null)
            {
                Warn(context, bank
                    ? $"{to.Name ?? "target"} has no bank box."
                    : $"{to.Name ?? "target"} has no backpack.");

                return 0;
            }

            target.DropItem(item);

            return 0;
        }

        private int? RunEquip(GraphNode node, GraphContext context)
        {
            Mobile to = Input<Mobile>(node, 1, context) ?? context.Creature;
            Item item = Input<Item>(node, 2, context) ?? context.Current as Item;

            if (to == null || item == null)
            {
                Warn(context, "item.equip needs a mobile and an item.");
                return 0;
            }

            try
            {
                to.EquipItem(item);
            }
            catch (Exception ex)
            {
                Warn(context, "item.equip failed: " + ex.Message);
            }

            return 0;
        }

        private int? RunArtifact(GraphNode node, GraphContext context)
        {
            Item item = Input<Item>(node, 1, context) ?? context.Current as Item;

            if (item == null)
            {
                Warn(context, "item.artifact needs an item.");
                return 0;
            }

            int rarity = Math.Max(1, GetInt(node, "rarity", 8));

            //
            // Artifact metadata differs per item family, so this sets
            // whichever rarity property the item actually exposes and
            // says so when it has none.
            //
            if (!SetFirstProperty(
                    item,
                    new[] { "ArtifactRarity", "Rarity" },
                    rarity.ToString(),
                    context))
            {
                Warn(
                    context,
                    $"'{item.GetType().Name}' has no writable artifact rarity " +
                    $"property; rarity {rarity} was not recorded.");
            }

            return 0;
        }

        // ------------------------------------------------------------
        //  Abilities
        // ------------------------------------------------------------

        //
        // Power Word Kill: a shout that drops whatever is standing next to
        // the creature. Extracted from LordSoth.PowerWordKill so the same
        // behaviour can be dropped on any definition instead of living
        // inside one boss class. The cooldown is kept on the graph
        // attachment, per creature and per node, so two bosses do not share
        // one timer.
        //
        //
        // Cast Spell: casts a named spell as the creature.
        //
        // The name is the class name the engine registers, "FireballSpell",
        // and the bare name "Fireball" works too. Nothing here invents
        // damage: the spell's circle, its formula and the caster's skills
        // decide it, so `creature.skills` is where an author scales a
        // caster. A spell the creature cannot pay for or start comes back
        // as a warning rather than a silent nothing.
        //
        // A targeted spell asks its caster for a target after the cast
        // delay, so this node starts the cast and the creature's AI chooses
        // the target on its next think - the same path a cast the AI started
        // itself takes (MageAI.ProcessTarget). A definition whose AI never
        // processes a target leaves the cursor on the creature, so give a
        // caster a mage AI (creature.ai) before relying on targeted spells.
        //
        private int? RunCastSpell(GraphNode node, GraphContext context)
        {
            if (context.Creature is not BaseCreature self || self.Deleted || !self.Alive)
            {
                Warn(context, "ability.castSpell needs a living creature.");
                return 0;
            }

            int below = Math.Max(0, GetInt(node, "hitsPercent", 0));

            if (below > 0 && self.Hits > self.HitsMax * below / 100)
            {
                return 0;
            }

            int cooldown = Math.Max(0, GetInt(node, "cooldown", 10));

            if (context.Attachment != null &&
                !context.Attachment.TryCooldown(node.Id, cooldown))
            {
                return 0;
            }

            string name = GetString(node, "spell").Trim();

            if (name.Length == 0)
            {
                Warn(context, "ability.castSpell needs a spell name.");
                return 0;
            }

            Spell spell = FindSpell(name, self);

            if (spell == null)
            {
                Warn(context, $"ability.castSpell: no spell named '{name}'.");
                return 0;
            }

            if (!spell.Cast())
            {
                Warn(
                    context,
                    $"ability.castSpell: {name} did not start " +
                    "(mana, a busy cast or a dead caster).");
                return 0;
            }

            CrucibleLog.Detail(
                $"[Definition] Cast Spell: {name} started.");

            return 0;
        }

        //
        // Spell names are class names, and SpellRegistry.NewSpell resolves
        // one through the fifteen school namespaces by full name. An author
        // should not have to know which school a spell is in or whether the
        // class ends in "Spell", so a miss falls back to a scan of the
        // registry by simple name.
        //
        private static Spell FindSpell(string name, Mobile caster)
        {
            Spell spell = SpellRegistry.NewSpell(name, caster, null);

            if (spell != null)
            {
                return spell;
            }

            bool suffixed = name.EndsWith("Spell", StringComparison.OrdinalIgnoreCase);

            if (!suffixed)
            {
                spell = SpellRegistry.NewSpell(name + "Spell", caster, null);

                if (spell != null)
                {
                    return spell;
                }
            }

            foreach (Type type in SpellRegistry.Types)
            {
                if (type == null ||
                    type.IsAbstract ||
                    type.IsSubclassOf(typeof(SpecialMove)))
                {
                    continue;
                }

                if (!string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(type.Name, name + "Spell", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    return Activator.CreateInstance(
                        type,
                        new object[] { caster, null }) as Spell;
                }
                catch (Exception)
                {
                    return null;
                }
            }

            return null;
        }

        private int? RunPowerWordKill(GraphNode node, GraphContext context)
        {
            if (context.Creature is not BaseCreature self || self.Deleted || !self.Alive)
            {
                Warn(context, "ability.powerWordKill needs a living creature.");
                return 0;
            }

            int below = Math.Max(0, GetInt(node, "hitsPercent", 0));

            if (below > 0 && self.Hits > self.HitsMax * below / 100)
            {
                return 0;
            }

            int cooldown = Math.Max(0, GetInt(node, "cooldown", 900));

            if (context.Attachment != null &&
                !context.Attachment.TryCooldown(node.Id, cooldown))
            {
                return 0;
            }

            int radius = Math.Max(1, GetInt(node, "radius", 1));
            bool playersOnly = !Same(GetString(node, "targets"), "all");
            int min = Math.Max(1, GetInt(node, "damageMin", 50000));
            int max = Math.Max(min, GetInt(node, "damageMax", 60000));
            int hue = GetHue(node, "hue", 67);
            string message = GetString(node, "message");

            var victims = new List<Mobile>();

            foreach (Mobile m in self.GetMobilesInRange(radius))
            {
                if (m == null || m == self || m.Deleted || !m.Alive)
                {
                    continue;
                }

                if (m.AccessLevel > AccessLevel.Player)
                {
                    continue;
                }

                if (playersOnly && !m.Player)
                {
                    continue;
                }

                if (!self.CanBeHarmful(m))
                {
                    continue;
                }

                victims.Add(m);
            }

            foreach (Mobile victim in victims)
            {
                if (message.Length > 0)
                {
                    victim.SendMessage(message);
                }

                self.DoHarmful(victim);
                victim.FixedParticles(0x36CB, 1, 9, 9911, hue, 5, EffectLayer.Head);
                victim.Damage(Utility.RandomMinMax(min, max), self);
            }

            CrucibleLog.Detail(
                $"[Definition] Power Word Kill: {victims.Count} victim(s).");

            return 0;
        }

        //
        // Summon Adds: raises a pool of creatures around the creature.
        // Started life as LordSoth's undead army; the pool is now whatever the
        // definition names, so a boss can add wolves, elementals or other
        // definition-backed minions instead of undead. `cap` is what stops a
        // think chain from flooding the shard: while that many pool members
        // are already nearby the node does nothing.
        //
        private int? RunSummonAdds(GraphNode node, GraphContext context)
        {
            if (context.Creature is not BaseCreature self || self.Deleted || !self.Alive)
            {
                Warn(context, "ability.summonAdds needs a living creature.");
                return 0;
            }

            int below = Math.Max(0, GetInt(node, "hitsPercent", 0));

            if (below > 0 && self.Hits > self.HitsMax * below / 100)
            {
                return 0;
            }

            int cooldown = Math.Max(0, GetInt(node, "cooldown", 30));

            if (context.Attachment != null &&
                !context.Attachment.TryCooldown(node.Id, cooldown))
            {
                return 0;
            }

            //
            // Anything the creation path understands: a creature class name
            // ("Skeleton") or a definition id ("rat-king"). There is no type
            // assumption left in the node.
            //
            string[] pool = SplitList(GetString(node, "types"), null);

            if (pool.Length == 0)
            {
                Warn(context, "ability.summonAdds needs at least one type.");
                return 0;
            }

            int cap = Math.Max(0, GetInt(node, "cap", 1));

            if (cap > 0 && CountNearby(self, pool) >= cap)
            {
                return 0;
            }

            Map map = self.Map;

            if (map == null)
            {
                Warn(context, "ability.summonAdds needs a map.");
                return 0;
            }

            int min = Math.Max(0, GetInt(node, "min", 1));
            int max = Math.Max(min, GetInt(node, "max", 3));
            int count = Utility.RandomMinMax(min, max);
            int spread = Math.Max(1, GetInt(node, "radius", 2));
            int sound = GetHue(node, "sound", 0x567);

            Mobile target = context.Killer ?? context.User ?? self.Combatant as Mobile;

            if (sound > 0)
            {
                self.PlaySound(sound);
            }

            var created = new List<BaseCreature>();

            for (int i = 0; i < count; i++)
            {
                object entity = CreateEntity(pool[Utility.Random(pool.Length)], context);

                if (entity is not BaseCreature spawn)
                {
                    // A list entry that resolved to an item, or to nothing at
                    // all, would otherwise be built and never placed. Skip it
                    // instead of abandoning the rest of the pool.
                    (entity as Item)?.Delete();
                    continue;
                }

                spawn.Team = self.Team;

                PlaceNear(spawn, self, map, spread);

                if (target != null && !target.Deleted && target.Alive)
                {
                    spawn.Combatant = target;
                }

                created.Add(spawn);
            }

            Set(context, node, 1, created);

            CrucibleLog.Detail(
                $"[Definition] Summon Adds: {created.Count} add(s).");

            return 0;
        }

        private static string[] SplitList(string raw, string fallback)
        {
            string text = string.IsNullOrWhiteSpace(raw) ? fallback : raw;

            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<string>();
            }

            return text
                .Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(entry => entry.Trim())
                .Where(entry => entry.Length > 0)
                .ToArray();
        }

        private static int CountNearby(BaseCreature self, string[] pool)
        {
            int found = 0;

            foreach (Mobile m in self.GetMobilesInRange(10))
            {
                if (m == null || m == self || m.Deleted || m is not BaseCreature creature)
                {
                    continue;
                }

                string name = creature.GetType().Name;
                string definition = (XmlAttach.FindAttachment(
                    creature,
                    typeof(PrototypeAttachment)) as PrototypeAttachment)?.DefinitionId;

                for (int i = 0; i < pool.Length; i++)
                {
                    // A pool entry is a class name or a definition id, so both
                    // spellings of the same add count toward the cap.
                    if (string.Equals(name, pool[i], StringComparison.OrdinalIgnoreCase) ||
                        (definition != null &&
                         string.Equals(definition, pool[i], StringComparison.OrdinalIgnoreCase)))
                    {
                        found++;
                        break;
                    }
                }
            }

            return found;
        }

        private static void PlaceNear(
            BaseCreature creature,
            Mobile origin,
            Map map,
            int radius)
        {
            Point3D center = origin.Location;

            for (int attempt = 0; attempt < 10; attempt++)
            {
                int x = center.X + Utility.RandomMinMax(-radius, radius);
                int y = center.Y + Utility.RandomMinMax(-radius, radius);

                if (map.CanFit(x, y, center.Z, 16, false, false))
                {
                    creature.MoveToWorld(new Point3D(x, y, center.Z), map);
                    return;
                }

                int z = map.GetAverageZ(x, y);

                if (map.CanFit(x, y, z, 16, false, false))
                {
                    creature.MoveToWorld(new Point3D(x, y, z), map);
                    return;
                }
            }

            creature.MoveToWorld(center, map);
        }

        // ------------------------------------------------------------
        //  Stats
        // ------------------------------------------------------------

        private int? RunStats(GraphNode node, GraphContext context)
        {
            BaseCreature creature = CreatureIn(node, 1, context);

            if (creature == null)
            {
                Warn(context, "creature.stats has no creature target.");
                return 0;
            }

            if (TryRange(node, "hits", out int hitsMin, out int hitsMax))
            {
                creature.SetHits(hitsMin, hitsMax);
                CrucibleLog.Detail(
                    $"[Definition] Stats: hits {hitsMin}-{hitsMax} -> " +
                    $"{creature.HitsMax}.");
            }

            if (TryRange(node, "stam", out int stamMin, out int stamMax))
            {
                creature.SetStam(stamMin, stamMax);
                CrucibleLog.Detail(
                    $"[Definition] Stats: stam {stamMin}-{stamMax} -> " +
                    $"{creature.StamMax}.");
            }

            if (TryRange(node, "mana", out int manaMin, out int manaMax))
            {
                creature.SetMana(manaMin, manaMax);
                CrucibleLog.Detail(
                    $"[Definition] Stats: mana {manaMin}-{manaMax} -> " +
                    $"{creature.ManaMax}.");
            }

            if (TryRange(node, "damage", out int damageMin, out int damageMax))
            {
                creature.SetDamage(damageMin, damageMax);
                CrucibleLog.Detail(
                    $"[Definition] Stats: damage {damageMin}-{damageMax}.");
            }

            return 0;
        }

        private int? RunSkills(GraphNode node, GraphContext context)
        {
            BaseCreature creature = CreatureIn(node, 1, context);

            if (creature == null)
            {
                Warn(context, "creature.skills has no creature target.");
                return 0;
            }

            foreach (Row row in Rows(node, "skills"))
            {
                if (!TryEnum(row.Text("skill"), out SkillName skill))
                {
                    Warn(context, $"Unknown skill '{row.Text("skill")}'.");
                    continue;
                }

                int min = Math.Max(0, row.Int("min", 60));
                int max = Math.Max(min, row.Int("max", 80));

                double value = Utility.RandomMinMax(min, max);

                try
                {
                    creature.Skills[skill].Base = value;
                }
                catch (Exception ex)
                {
                    Warn(context, $"Skill '{skill}' failed: {ex.Message}");
                }
            }

            return 0;
        }

        private int? RunResistances(GraphNode node, GraphContext context)
        {
            BaseCreature creature = CreatureIn(node, 1, context);

            if (creature == null)
            {
                Warn(context, "creature.resist has no creature target.");
                return 0;
            }

            foreach (Row row in Rows(node, "resistances"))
            {
                if (!TryEnum(row.Text("type"), out ResistanceType type))
                {
                    Warn(context, $"Unknown resistance '{row.Text("type")}'.");
                    continue;
                }

                creature.SetResistance(type, row.Int("value", 25));
            }

            return 0;
        }

        private int? RunAI(GraphNode node, GraphContext context)
        {
            BaseCreature creature = CreatureIn(node, 1, context);

            if (creature == null)
            {
                Warn(context, "creature.ai has no creature target.");
                return 0;
            }

            if (TryEnum(GetString(node, "aiType"), out AIType ai))
            {
                creature.AI = ai;
            }
            else if (GetString(node, "aiType").Length > 0)
            {
                Warn(context, $"Unknown AI type '{GetString(node, "aiType")}'.");
            }

            if (TryEnum(GetString(node, "fightMode"), out FightMode mode))
            {
                creature.FightMode = mode;
            }

            int perception = Math.Max(0, GetInt(node, "perception", 10));

            if (perception > 0)
            {
                creature.RangePerception = perception;
            }

            return 0;
        }

        // ------------------------------------------------------------
        //  Equipment
        // ------------------------------------------------------------

        private int? RunWeapon(GraphNode node, GraphContext context)
        {
            BaseWeapon weapon = Input<BaseWeapon>(node, 1, context) ??
                                context.Current as BaseWeapon ??
                                context.Creature?.Weapon as BaseWeapon;

            if (weapon == null)
            {
                Warn(context, "weapon.config needs a weapon.");
                return 0;
            }

            SetProperty(weapon, "MinimumDamage", GetInt(node, "minDamage", 5).ToString(), context);
            SetProperty(weapon, "MaximumDamage", GetInt(node, "maxDamage", 15).ToString(), context);

            string skill = GetString(node, "skill");

            if (skill.Length > 0)
            {
                SetProperty(weapon, "Skill", skill, context);
            }

            string slayer = GetString(node, "slayer");

            if (slayer.Length > 0 && !Same(slayer, "none"))
            {
                SetProperty(weapon, "Slayer", slayer, context);
            }

            return 0;
        }

        private int? RunArmor(GraphNode node, GraphContext context)
        {
            BaseArmor armor = Input<BaseArmor>(node, 1, context) ??
                              context.Current as BaseArmor;

            if (armor == null)
            {
                Warn(context, "armor.config needs a piece of armor.");
                return 0;
            }

            SetProperty(armor, "BaseArmorRating", GetInt(node, "rating", 10).ToString(), context);

            int hitsMin = Math.Max(1, GetInt(node, "hitsMin", 20));
            int hitsMax = Math.Max(hitsMin, GetInt(node, "hitsMax", 40));
            int durability = Utility.RandomMinMax(hitsMin, hitsMax);

            SetProperty(armor, "MaxHitPoints", durability.ToString(), context);
            SetProperty(armor, "HitPoints", durability.ToString(), context);

            return 0;
        }

        // ------------------------------------------------------------
        //  Loot
        // ------------------------------------------------------------

        private int? RunLootPack(GraphNode node, GraphContext context)
        {
            BaseCreature creature = CreatureIn(node, 1, context);

            if (creature == null)
            {
                Warn(context, "loot.pack has no creature target.");
                return 0;
            }

            string packName = GetString(node, "pack");
            LootPack pack = LootPackOf(packName);

            if (pack == null)
            {
                Warn(context, $"Unknown loot pack '{packName}'.");
                return 0;
            }

            Container backpack = BackpackOf(creature);

            if (backpack is not BaseContainer lootContainer)
            {
                Warn(context, "Could not create a backpack for loot.");
                return 0;
            }

            int amount = Math.Max(1, GetInt(node, "amount", 1));
            double chance = Clamp(GetDouble(node, "chance", 100.0));
            int before = backpack.Items.Count;

            for (int i = 0; i < amount; i++)
            {
                if (chance < 100.0 && Utility.RandomDouble() * 100.0 > chance)
                {
                    continue;
                }

                //
                // Death stage: most pack entries are death-only, so
                // spawning them at spawn stage would add nothing.
                //
                pack.Generate(creature, lootContainer, LootStage.Death, 0, false);
            }

            int added = backpack.Items.Count - before;

            context.Result.LootItems += added;

            CrucibleLog.Detail(
                $"[Definition] Loot: {packName} x{amount} at {chance:0.##}% -> " +
                $"{added} item(s).");

            if (added == 0)
            {
                Warn(context, $"Loot pack '{packName}' produced no items.");
            }

            return 0;
        }

        private int? RunLootItem(GraphNode node, GraphContext context)
        {
            BaseCreature creature = CreatureIn(node, 1, context);

            if (creature == null)
            {
                Warn(context, "loot.item has no creature target.");
                return 0;
            }

            if (Utility.RandomDouble() * 100.0 >
                Clamp(GetDouble(node, "chance", 100.0)))
            {
                return 0;
            }

            Container backpack = BackpackOf(creature);
            Item item = CreateItem(GetString(node, "type"), context);

            if (backpack == null || item == null)
            {
                return 0;
            }

            int min = Math.Max(1, GetInt(node, "min", 1));
            int max = Math.Max(min, GetInt(node, "max", 1));

            try
            {
                item.Amount = Utility.RandomMinMax(min, max);
            }
            catch
            {
                // Not stackable.
            }

            backpack.DropItem(item);
            context.Result.LootItems++;

            return 0;
        }

        private int? RunLootGold(GraphNode node, GraphContext context)
        {
            BaseCreature creature = CreatureIn(node, 1, context);

            if (creature == null)
            {
                Warn(context, "loot.gold has no creature target.");
                return 0;
            }

            Container backpack = BackpackOf(creature);

            if (backpack == null)
            {
                Warn(context, "Could not create a backpack for gold.");
                return 0;
            }

            int min = Math.Max(1, GetInt(node, "min", 50));
            int max = Math.Max(min, GetInt(node, "max", 150));
            int amount = Utility.RandomMinMax(min, max);

            backpack.DropItem(new Gold(amount));
            context.Result.LootItems++;

            return 0;
        }

        // ------------------------------------------------------------
        //  World
        // ------------------------------------------------------------

        private int? RunDoor(GraphNode node, GraphContext context)
        {
            Item item = CreateItem(GetString(node, "type"), context);

            if (item is not BaseDoor door)
            {
                Warn(context, "world.door needs a door type (a BaseDoor).");
                item?.Delete();
                Set(context, node, 1, null);
                return 0;
            }

            door.Locked = GetBool(node, "locked", false);

            int keyValue = GetInt(node, "keyValue", 0);

            if (keyValue != 0)
            {
                door.KeyValue = (uint)keyValue;
            }

            Place(door, context);

            Set(context, node, 1, door);
            context.Current = door;

            return 0;
        }

        private int? RunTrap(GraphNode node, GraphContext context)
        {
            Item item = CreateItem(GetString(node, "type"), context);

            if (item is not BaseTrap trap)
            {
                Warn(context, "world.trap needs a trap type (a BaseTrap).");
                item?.Delete();
                Set(context, node, 1, null);
                return 0;
            }

            int damage = GetInt(node, "damage", 20);

            SetFirstProperty(
                trap,
                new[] { "DamageLevel", "Damage" },
                damage.ToString(),
                context);

            SetFirstProperty(
                trap,
                new[] { "Passive", "PassivelyTriggered" },
                GetBool(node, "passive", false).ToString(),
                context);

            int reset = GetInt(node, "reset", 0);

            if (reset > 0)
            {
                SetFirstProperty(
                    trap,
                    new[] { "ResetDelay", "Reset" },
                    reset.ToString(),
                    context);
            }

            Place(trap, context);

            Set(context, node, 1, trap);
            context.Current = trap;

            return 0;
        }

        //
        // Fire Field: a line of unsaved hazard tiles. The item is CrucibleFireField,
        // modelled on StygianDragon's lava floor but able to hurt whatever the
        // owner can harm: that class only touches players and their pets, which
        // is right for a boss and wrong for a general hazard. `targets` picks
        // the narrow mode.
        //
        // Each tile burns once a second for its whole duration, and once more
        // for every step onto it. A tile is never saved; a restored field
        // deletes itself rather than burning forever with no timer.
        //
        private int? RunFireField(GraphNode node, GraphContext context)
        {
            Mobile owner = context.Creature ?? context.Subject;

            Map map = owner?.Map;

            if (map == null)
            {
                Warn(context, "world.fireField needs a creature standing on a map.");
                return 0;
            }

            int length = Math.Max(1, GetInt(node, "length", 3));
            int duration = Math.Max(1, GetInt(node, "duration", 25));
            int min = Math.Max(1, GetInt(node, "damageMin", 2));
            int max = Math.Max(min, GetInt(node, "damageMax", 4));
            bool playersOnly = !Same(GetString(node, "targets"), "all");
            bool south = !Same(GetString(node, "direction"), "east");

            int x = owner.X;
            int y = owner.Y;

            var fields = new List<Item>();

            for (int i = 0; i < length; i++)
            {
                var point = new Point3D(
                    south ? x : x + i,
                    south ? y + i : y,
                    owner.Z);

                SpellHelper.AdjustField(ref point, map, 16, false);

                var field = new CrucibleFireField(
                    owner,
                    duration,
                    min,
                    max,
                    playersOnly,
                    south);

                field.MoveToWorld(point, map);
                fields.Add(field);
            }

            Set(context, node, 1, fields);
            context.Current = fields;

            CrucibleLog.Detail(
                $"[Definition] Fire Field: {fields.Count} tile(s) for {duration} s.");

            return 0;
        }

        //
        // Fire Column: the Stygian Dragon's lava line as a node. It aims at
        // whatever the creature is fighting, or the way it faces, steps off its
        // own tile first so it never burns itself, and lays `length` tiles of
        // the same hazard `world.fireField` uses. `flash` sends the screen
        // flash the boss sends to every client in update range.
        //
        private int? RunFireColumn(GraphNode node, GraphContext context)
        {
            Mobile owner = context.Creature ?? context.Subject;

            Map map = owner?.Map;

            if (map == null)
            {
                Warn(context, "ability.fireColumn needs a creature standing on a map.");
                return 0;
            }

            int cooldown = Math.Max(0, GetInt(node, "cooldown", 30));

            if (context.Attachment != null &&
                !context.Attachment.TryCooldown(node.Id, cooldown))
            {
                return 0;
            }

            int length = Math.Max(1, GetInt(node, "length", 8));
            int duration = Math.Max(1, GetInt(node, "duration", 28));
            int min = Math.Max(1, GetInt(node, "damageMin", 2));
            int max = Math.Max(min, GetInt(node, "damageMax", 4));
            bool playersOnly = !Same(GetString(node, "targets"), "all");

            Direction direction = owner.Direction;

            if (owner.Combatant is Mobile combatant && combatant.Map == map)
            {
                direction = Utility.GetDirection(owner, combatant);
            }

            bool south = direction == Direction.East || direction == Direction.West;

            int x = owner.X;
            int y = owner.Y;

            var fields = new List<Item>();

            for (int i = 0; i < length; i++)
            {
                global::Server.Movement.Movement.Offset(direction, ref x, ref y);

                var point = new Point3D(x, y, owner.Z);

                SpellHelper.AdjustField(ref point, map, 16, false);

                var field = new CrucibleFireField(
                    owner,
                    duration,
                    min,
                    max,
                    playersOnly,
                    south);

                field.MoveToWorld(point, map);
                fields.Add(field);
            }

            if (GetBool(node, "flash", true))
            {
                IPooledEnumerable clients = map.GetClientsInRange(owner.Location, Core.GlobalUpdateRange);

                foreach (NetState state in clients)
                {
                    if (state.Mobile != null)
                    {
                        state.Mobile.Send(global::Server.Network.Packets.ScreenLightFlash.Instance);
                    }
                }

                clients.Free();
            }

            Set(context, node, 1, fields);
            context.Current = fields;

            CrucibleLog.Detail(
                $"[Definition] Fire Column: {fields.Count} tile(s) towards {direction}.");

            return 0;
        }

        //
        // Teleport: moves a mobile to a fixed point, the node version of the
        // teleporters the shard already runs. The point is authored, not
        // checked, so it is the author's job to give it a floor; the facet
        // falls back to the one the mobile is already on.
        //
        private int? RunTeleport(GraphNode node, GraphContext context)
        {
            Mobile subject = Input<Mobile>(node, 1, context) ??
                             context.Current as Mobile ??
                             context.Creature ??
                             context.Subject;

            if (subject == null)
            {
                Warn(context, "world.teleport needs a creature to move.");
                return 0;
            }

            string mapName = GetString(node, "map");

            Map map = mapName.Length == 0 ? subject.Map : Map.Parse(mapName);

            if (map == null)
            {
                Warn(context, $"world.teleport does not know the facet '{mapName}'.");
                return 0;
            }

            int x = GetInt(node, "x", subject.X);
            int y = GetInt(node, "y", subject.Y);
            int z = GetInt(node, "z", subject.Z);

            subject.MoveToWorld(new Point3D(x, y, z), map);

            context.Current = subject;

            CrucibleLog.Detail(
                $"[Definition] Teleport: {subject.Name ?? "a mobile"} to {map.Name} {x},{y},{z}.");

            return 0;
        }

        //
        // Gaze: Medusa's petrifying look as a node. It needs a target on a wire
        // - the Target pin of event.onGaveMelee is the usual source - and it
        // checks line of sight before anything else. The victim is frozen and
        // tinted for `duration` seconds, and a player or pet is the default so a
        // wandering NPC does not turn to stone.
        //
        private int? RunGaze(GraphNode node, GraphContext context)
        {
            Mobile owner = context.Creature ?? context.Subject;

            Mobile target = Input<Mobile>(node, 1, context);

            if (target == null || target == owner)
            {
                target = context.Current as Mobile;
            }

            if (target == null || target == owner)
            {
                target = owner?.Combatant as Mobile;
            }

            if (owner == null || target == null || target == owner)
            {
                Warn(context, "ability.gaze needs a creature and a target.");
                return 0;
            }

            if (target.Deleted || !target.Alive || target.Map != owner.Map)
            {
                return 0;
            }

            if (!owner.InLOS(target) || !owner.CanSee(target))
            {
                return 0;
            }

            if (target.AccessLevel > AccessLevel.Player)
            {
                return 0;
            }

            bool playersOnly = !Same(GetString(node, "targets"), "all");

            if (playersOnly &&
                !(target is PlayerMobile ||
                  (target is BaseCreature pet && pet.GetMaster() is PlayerMobile)))
            {
                return 0;
            }

            if (!owner.CanBeHarmful(target, false))
            {
                return 0;
            }

            if (TryDeflectGaze(target))
            {
                CrucibleLog.Detail(
                    $"[Definition] Gaze: {target.Name ?? "a mobile"} deflected it with gorgon lenses.");

                return 0;
            }

            int cooldown = Math.Max(0, GetInt(node, "cooldown", 45));

            if (context.Attachment != null &&
                !context.Attachment.TryCooldown(node.Id, cooldown))
            {
                return 0;
            }

            int chance = Math.Max(0, Math.Min(100, GetInt(node, "chance", 50)));

            if (chance < 100 && Utility.Random(100) >= chance)
            {
                return 0;
            }

            int seconds = Math.Max(1, GetInt(node, "duration", 8));

            owner.DoHarmful(target);

            if (target is BaseCreature creature)
            {
                creature.Frozen = true;
                creature.Blessed = true;
                creature.HueMod = 0x2E1;
            }
            else
            {
                target.SolidHueOverride = 0x961;
                target.Frozen = true;
                target.SendLocalizedMessage(1112768); // You have been turned to stone!!!
            }

            BuffInfo.AddBuff(target, new BuffInfo(BuffIcon.MedusaStone, 1153790, 1153825));

            Timer.DelayCall(TimeSpan.FromSeconds(seconds), () => Thaw(target));

            CrucibleLog.Detail($"[Definition] Gaze: {target.Name ?? "a mobile"} frozen for {seconds} s.");

            return 0;
        }

        //
        // Puts a petrified mobile back the way it was. Medusa's own thaw does the
        // same three things; the guard keeps a deleted or already-thawed mobile
        // from throwing.
        //
        private static void Thaw(Mobile m)
        {
            if (m == null || m.Deleted)
            {
                return;
            }

            m.Frozen = false;
            m.SolidHueOverride = -1;

            if (m is BaseCreature creature)
            {
                creature.Blessed = false;
                creature.HueMod = -1;
            }

            BuffInfo.RemoveBuff(m, BuffIcon.MedusaStone);

            if (m.Alive)
            {
                m.SendLocalizedMessage(1005603); // You can move again!
            }
        }

        //
        // Gorgon lenses: Medusa's deflection, kept as its own step so the gaze
        // node spends a lens charge and stops. Only a worn helm, shield, neck or
        // ear item with charges counts, at the grade's effectiveness (enhanced
        // 100 %, regular 50 %, limited 15 %), and one charge is spent each time
        // it works. Medusa sends the "your lenses crumble" line to everyone with
        // no lenses left, even a player who never had one; this sends it only
        // when a lens was in play.
        //
        private static bool TryDeflectGaze(Mobile m)
        {
            bool failed = false;

            bool deflected =
                TryLens(m.FindItemOnLayer(Layer.Helm), ref failed) ||
                TryLens(m.FindItemOnLayer(Layer.TwoHanded), ref failed) ||
                TryLens(m.FindItemOnLayer(Layer.Neck), ref failed) ||
                TryLens(m.FindItemOnLayer(Layer.Earrings), ref failed);

            if (deflected)
            {
                m.SendLocalizedMessage(1112599); // Your Gorgon Lens deflect Medusa's petrifying gaze!
            }
            else if (failed)
            {
                m.SendLocalizedMessage(1112621); // Your lenses fail to deflect Medusa's gaze!!
            }
            else
            {
                return false;
            }

            if (GorgonLense.TotalCharges(m) == 0)
            {
                m.SendLocalizedMessage(1112600); // Your lenses crumble. You are no longer protected from Medusa's gaze!
            }

            return deflected;
        }

        private static bool TryLens(Item item, ref bool failed)
        {
            int charges;
            LenseType type;

            switch (item)
            {
                case BaseArmor armor:
                    charges = armor.GorgonLenseCharges;
                    type = armor.GorgonLenseType;
                    break;

                // A shield is a BaseArmor in this tree, so the case above
                // already covers a lens on the TwoHanded layer.
                case BaseJewel jewel:
                    charges = jewel.GorgonLenseCharges;
                    type = jewel.GorgonLenseType;
                    break;

                case BaseClothing clothing:
                    charges = clothing.GorgonLenseCharges;
                    type = clothing.GorgonLenseType;
                    break;

                default:
                    return false;
            }

            if (charges <= 0)
            {
                return false;
            }

            int percent = type switch
            {
                LenseType.Enhanced => 100,
                LenseType.Regular => 50,
                LenseType.Limited => 15,
                _ => 0,
            };

            if (percent <= 0 || percent <= Utility.Random(100))
            {
                failed = true;
                return false;
            }

            switch (item)
            {
                case BaseArmor armor:
                    armor.GorgonLenseCharges = charges - 1;
                    break;

                case BaseJewel jewel:
                    jewel.GorgonLenseCharges = charges - 1;
                    break;

                case BaseClothing clothing:
                    clothing.GorgonLenseCharges = charges - 1;
                    break;
            }

            return true;
        }

        //
        // Status effect: the timed conditions the bosses and the fields already
        // apply, without the spell system. Paralyze is the spell's own call,
        // freeze only stops movement, and poison takes a level.
        //
        private int? RunStatusEffect(GraphNode node, GraphContext context)
        {
            Mobile owner = context.Creature ?? context.Subject;

            Mobile target = Input<Mobile>(node, 1, context) ??
                            context.Current as Mobile ??
                            owner?.Combatant as Mobile;

            if (target == null || target.Deleted || !target.Alive)
            {
                Warn(context, "ability.statusEffect needs a living target.");
                return 0;
            }

            if (target.AccessLevel > AccessLevel.Player)
            {
                return 0;
            }

            if (owner != null && owner != target && !owner.CanBeHarmful(target, false))
            {
                return 0;
            }

            int chance = Math.Max(0, Math.Min(100, GetInt(node, "chance", 100)));

            if (chance < 100 && Utility.Random(100) >= chance)
            {
                return 0;
            }

            int cooldown = Math.Max(0, GetInt(node, "cooldown", 0));

            if (context.Attachment != null &&
                !context.Attachment.TryCooldown(node.Id, cooldown))
            {
                return 0;
            }

            int seconds = Math.Max(1, GetInt(node, "duration", 5));
            string effect = GetString(node, "effect").ToLowerInvariant();

            switch (effect)
            {
                case "freeze":
                    target.Freeze(TimeSpan.FromSeconds(seconds));
                    target.FixedEffect(0x37B9, 10, 5);
                    target.PlaySound(0x204);
                    break;

                case "poison":
                {
                    Poison poison = GetString(node, "poison").ToLowerInvariant() switch
                    {
                        "lesser" => Poison.Lesser,
                        "greater" => Poison.Greater,
                        "deadly" => Poison.Deadly,
                        "lethal" => Poison.Lethal,
                        _ => Poison.Regular,
                    };

                    target.ApplyPoison(owner ?? target, poison);
                    break;
                }

                default:
                    target.Paralyze(TimeSpan.FromSeconds(seconds));
                    target.FixedEffect(0x376A, 6, 1);
                    target.PlaySound(0x204);
                    break;
            }

            if (owner != null && owner != target)
            {
                owner.DoHarmful(target);
            }

            CrucibleLog.Detail(
                $"[Definition] Status effect: {effect} on {target.Name ?? "a mobile"} for {seconds} s.");

            return 0;
        }

        //
        // Meteor shower: starts the boss's crimson meteor over the target, or
        // over the creature itself when nothing is wired. The effect owns its
        // timer and its victim list, so the chain does not wait for it.
        //
        private int? RunMeteorShower(GraphNode node, GraphContext context)
        {
            Mobile owner = context.Creature ?? context.Subject;

            Map map = owner?.Map;

            if (map == null)
            {
                Warn(context, "ability.meteorShower needs a creature standing on a map.");
                return 0;
            }

            Mobile target = Input<Mobile>(node, 1, context) ??
                            context.Current as Mobile ??
                            owner.Combatant as Mobile;

            Point3D center = target != null && target.Map == map ? target.Location : owner.Location;

            int cooldown = Math.Max(0, GetInt(node, "cooldown", 60));

            if (context.Attachment != null &&
                !context.Attachment.TryCooldown(node.Id, cooldown))
            {
                return 0;
            }

            int radius = Math.Max(1, GetInt(node, "radius", 2));
            int ticks = Math.Max(1, GetInt(node, "ticks", 25));
            int min = Math.Max(1, GetInt(node, "damageMin", 70));
            int max = Math.Max(min, GetInt(node, "damageMax", 125));
            int chance = Math.Max(0, Math.Min(100, GetInt(node, "fieldChance", 33)));
            int life = Math.Max(1, GetInt(node, "fieldDuration", 25));
            bool playersOnly = !Same(GetString(node, "targets"), "all");

            new CrucibleMeteorShower(
                owner,
                center,
                radius,
                ticks,
                min,
                max,
                chance,
                life,
                playersOnly);

            CrucibleLog.Detail(
                $"[Definition] Meteor shower: {ticks} ticks over {center}.");

            return 0;
        }

        //
        // Damage region: a rectangle of per-tick damage, built as a real Region
        // so the engine's enter/exit hooks drive it, and unregistered when the
        // duration runs out. Runtime regions are not saved, so nothing of it is
        // left after a restart.
        //
        private int? RunDamageRegion(GraphNode node, GraphContext context)
        {
            Mobile owner = context.Creature ?? context.Subject;

            Map map = owner?.Map;

            if (map == null)
            {
                Warn(context, "region.damage needs a creature standing on a map.");
                return 0;
            }

            int width = Math.Max(1, GetInt(node, "width", 4));
            int height = Math.Max(1, GetInt(node, "height", 4));
            int duration = Math.Max(1, GetInt(node, "duration", 60));
            int interval = Math.Max(1, GetInt(node, "interval", 1));
            int min = Math.Max(1, GetInt(node, "damageMin", 2));
            int max = Math.Max(min, GetInt(node, "damageMax", 4));
            bool playersOnly = !Same(GetString(node, "targets"), "all");
            string message = GetString(node, "message");

            var area = new Rectangle2D(
                owner.X - width / 2,
                owner.Y - height / 2,
                width,
                height);

            new CrucibleDamageRegion(
                map,
                area,
                owner,
                min,
                max,
                playersOnly,
                duration,
                interval,
                message);

            CrucibleLog.Detail(
                $"[Definition] Damage region: {width}x{height} at {owner.Location} for {duration} s.");

            return 0;
        }

        private int? RunSign(GraphNode node, GraphContext context)
        {
            string type = GetString(node, "type");

            if (type.Length == 0)
            {
                type = "Sign";
            }

            Item item = CreateItem(type, context);

            if (item == null)
            {
                Set(context, node, 1, null);
                return 0;
            }

            string text = GetString(node, "text");

            if (text.Length > 0)
            {
                if (HasWritableProperty(item, "Title"))
                {
                    SetProperty(item, "Title", text, context);
                }
                else
                {
                    item.Name = text;
                }
            }

            Place(item, context);

            Set(context, node, 1, item);
            context.Current = item;

            return 0;
        }

        // ------------------------------------------------------------
        //  Flow
        // ------------------------------------------------------------

        private int? RunForEach(GraphNode node, GraphContext context)
        {
            object list = ReadInput(node, 1, context);

            if (list is IEnumerable enumerable && !(list is string))
            {
                foreach (object entry in enumerable)
                {
                    context.Current = entry;

                    if (++context.Steps > MaxChainSteps)
                    {
                        Warn(context, "flow.foreach stopped: too many steps.");
                        break;
                    }

                    Continue(node, 0, context);
                }
            }
            else if (list != null)
            {
                context.Current = list;
                Continue(node, 0, context);
            }
            else
            {
                Warn(context, "flow.foreach has no list; nothing to iterate.");
            }

            context.Current = list;
            return 1;
        }

        // ============================================================
        //  ENTITY CREATION
        // ============================================================

        //
        // Definition ids and compiled class names are both valid here,
        // matching what a spawn node accepts. Nesting is capped so a
        // definition whose graph spawns itself fails loudly instead of
        // recursing forever.
        //
        private static object CreateEntity(string type, GraphContext context)
        {
            if (string.IsNullOrWhiteSpace(type))
            {
                Warn(context, "A creation node has no type.");
                return null;
            }

            if (_nesting > 6)
            {
                Warn(
                    context,
                    $"Nested spawn of '{type}' refused: definitions are " +
                    "spawning definitions more than six levels deep.");

                return null;
            }

            _nesting++;

            try
            {
                if (DefinitionSpawner.TryCreateDefinitionEntity(
                        type,
                        out object entity,
                        out string error))
                {
                    if (entity == null)
                    {
                        Warn(context, $"Definition '{type}': {error}");
                    }

                    return entity;
                }

                Type t = ScriptCompiler.FindTypeByName(type);

                if (t == null)
                {
                    Warn(context, $"Unknown template '{type}'.");
                    return null;
                }

                if (t.IsAbstract || t.GetConstructor(Type.EmptyTypes) == null)
                {
                    Warn(context, $"'{type}' cannot be created.");
                    return null;
                }

                return Activator.CreateInstance(t);
            }
            catch (Exception ex)
            {
                Warn(context, $"'{type}' failed to create: {ex.Message}");
                return null;
            }
            finally
            {
                _nesting--;
            }
        }

        private static Item CreateItem(string type, GraphContext context)
        {
            object created = CreateEntity(type, context);

            if (created is Item item)
            {
                return item;
            }

            if (created is Mobile mobile)
            {
                Warn(context, $"'{type}' is a creature, not an item.");
                mobile.Delete();
            }

            return null;
        }

        private static void Place(object entity, GraphContext context)
        {
            Mobile origin = context.Creature ??
                             context.Subject ??
                             context.Current as Mobile;

            //
            // On death the creature is already deleted, so it has no map
            // and its old location says nothing. The corpse does, and it
            // is where a death drop belongs.
            //
            Map map = context.Corpse?.Map ?? origin?.Map ?? Map.Felucca;

            Point3D center = context.Corpse?.Location ??
                             origin?.Location ??
                             new Point3D(0, 0, 0);

            if (map == null)
            {
                map = Map.Felucca;
            }

            for (int attempt = 0; attempt < 16; attempt++)
            {
                int x = center.X + Utility.RandomMinMax(-3, 3);
                int y = center.Y + Utility.RandomMinMax(-3, 3);

                if (entity is Mobile mobile)
                {
                    mobile.MoveToWorld(new Point3D(x, y, map.GetAverageZ(x, y)), map);
                    return;
                }

                if (entity is Item item)
                {
                    item.MoveToWorld(new Point3D(x, y, map.GetAverageZ(x, y)), map);
                    return;
                }
            }

            Warn(context, "Could not find a place for a spawned entity.");
        }

        // ============================================================
        //  HELPERS
        // ============================================================

        //
        // Stocking a PrototypeVendor from the graph. Both tables live on
        // one node - a whole catalogue instead of one node per line - so
        // the merchant arrives stocked and the graph stays readable.
        //
        private int? RunVendorCatalogue(GraphNode node, GraphContext context)
        {
            PrototypeVendor vendor = VendorIn(node, 1, context);

            if (vendor == null)
            {
                Warn(
                    context,
                    "Vendor catalogue: the target is not a PrototypeVendor.");
                return 0;
            }

            int rows = AddStockRows(node, vendor, context);
            rows += AddSellRows(node, vendor, context);

            if (rows < 1)
            {
                Warn(context, "Vendor catalogue: the node has no rows.");
                return 0;
            }

            //
            // One rebuild for the whole table: AddStock and AddSell would
            // otherwise reload the SBInfo once per line.
            //
            vendor.Rebuild();

            CrucibleLog.Detail(
                $"[PrototypeGraph] Vendor catalogue on '{vendor.Name}': " +
                $"{vendor.StockLines} sells, {vendor.SellLines} buys.");

            return 0;
        }

        private int AddStockRows(
            GraphNode node,
            PrototypeVendor vendor,
            GraphContext context)
        {
            int count = 0;

            foreach (Row row in Rows(node, "buy"))
            {
                count++;

                string name = row.Text("type");
                Type type = ScriptCompiler.FindTypeByName(name);

                if (type == null || !typeof(Item).IsAssignableFrom(type))
                {
                    Warn(
                        context,
                        $"Vendor catalogue: '{name}' is not an item type.");
                    continue;
                }

                if (!vendor.AddStock(
                        type,
                        row.Int("price", 10),
                        row.Int("amount", 10),
                        IsYes(row.Text("stack")),
                        out string error,
                        false))
                {
                    Warn(context, "Vendor catalogue: " + error);
                }
            }

            return count;
        }

        private int AddSellRows(
            GraphNode node,
            PrototypeVendor vendor,
            GraphContext context)
        {
            int count = 0;

            foreach (Row row in Rows(node, "sell"))
            {
                count++;

                string name = row.Text("type");
                Type type = ScriptCompiler.FindTypeByName(name);

                if (type == null || !typeof(Item).IsAssignableFrom(type))
                {
                    Warn(
                        context,
                        $"Vendor catalogue: '{name}' is not an item type.");
                    continue;
                }

                if (!vendor.AddSell(
                        type,
                        row.Int("price", 3),
                        out string error,
                        false))
                {
                    Warn(context, "Vendor catalogue: " + error);
                }
            }

            return count;
        }

        //
        // The stack column is free text so the row editor stays a plain
        // table; anything that reads as yes turns stacking on.
        //
        private static bool IsYes(string text)
        {
            switch ((text ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "y":
                case "yes":
                case "true":
                case "1":
                case "stack":
                case "stackable":
                    return true;

                default:
                    return false;
            }
        }

        private Mobile MobileIn(GraphNode node, int pin, GraphContext context)
        {
            return Input<Mobile>(node, pin, context) ??
                   context.Current as Mobile ??
                   context.Creature ??
                   context.Subject;
        }

        private BaseCreature CreatureIn(GraphNode node, int pin, GraphContext context)
        {
            return Input<Mobile>(node, pin, context) as BaseCreature ??
                   context.Current as BaseCreature ??
                   context.Creature;
        }

        private PrototypeVendor VendorIn(
            GraphNode node,
            int pin,
            GraphContext context)
        {
            return Input<Mobile>(node, pin, context) as PrototypeVendor ??
                   context.Current as PrototypeVendor ??
                   context.Creature as PrototypeVendor;
        }

        private bool TryRange(
            GraphNode node,
            string name,
            out int min,
            out int max)
        {
            min = 0;
            max = 0;

            bool hasMin = TryNumber(node, name + "min", out int rawMin);
            bool hasMax = TryNumber(node, name + "max", out int rawMax);

            if (!hasMin && !hasMax)
            {
                return false;
            }

            min = hasMin ? rawMin : rawMax;
            max = hasMax ? rawMax : rawMin;

            if (max < 1 || min < 0)
            {
                min = 0;
                max = 0;
                return false;
            }

            if (min < 1)
            {
                min = 1;
            }

            if (max < min)
            {
                max = min;
            }

            return true;
        }

        //
        // Strict: a declared property that the target type does not have is
        // reported, not skipped. A dotted name reaches an item's attribute
        // sets the same way an override does.
        //
        private static bool SetProperty(
            object target,
            string name,
            string raw,
            GraphContext context)
        {
            if (target == null || String.IsNullOrWhiteSpace(name))
            {
                Warn(context, $"Property '{name}' has no target.");
                return false;
            }

            if (!PrototypeApi.TryFindProperty(
                    target.GetType(),
                    name,
                    out _,
                    out _))
            {
                Warn(
                    context,
                    $"Property '{name}': '{target.GetType().Name}' has no " +
                    "such property.");
                return false;
            }

            if (!PrototypeApi.TrySetProperty(
                    target,
                    name,
                    raw,
                    out string error))
            {
                Warn(context, $"Property '{name}': {error}");
                return false;
            }

            return true;
        }

        //
        // Some item families spell one setting with different property
        // names (ArtifactRarity or Rarity). Tries each quietly and reports
        // once when none exists or none is writable.
        //
        private static bool SetFirstProperty(
            object target,
            string[] names,
            string raw,
            GraphContext context)
        {
            if (target == null)
            {
                Warn(context, "Property target is missing.");
                return false;
            }

            string failure = null;

            foreach (string name in names)
            {
                if (!PrototypeApi.TryFindProperty(
                        target.GetType(),
                        name,
                        out _,
                        out _))
                {
                    continue;
                }

                if (PrototypeApi.TrySetProperty(
                        target,
                        name,
                        raw,
                        out string error))
                {
                    return true;
                }

                if (failure == null)
                {
                    failure = $"Property '{name}': {error}";
                }
            }

            Warn(
                context,
                failure ??
                $"'{target.GetType().Name}' has none of the properties " +
                string.Join(", ", names) + ".");

            return false;
        }

        private static bool HasWritableProperty(object target, string name)
        {
            return target != null &&
                   PrototypeApi.TryFindProperty(
                       target.GetType(),
                       name,
                       out PropertyInfo property,
                       out _) &&
                   property.CanWrite;
        }

        private static Container BackpackOf(BaseCreature creature)
        {
            Container backpack = creature.Backpack;

            if (backpack == null)
            {
                backpack = new Backpack { Movable = false };
                creature.AddItem(backpack);
            }

            return backpack;
        }

        private static LootPack LootPackOf(string name)
        {
            switch ((name ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "poor":
                    return LootPack.Poor;

                case "meager":
                    return LootPack.Meager;

                case "average":
                    return LootPack.Average;

                case "rich":
                    return LootPack.Rich;

                case "filthyrich":
                    return LootPack.FilthyRich;

                case "ultrarich":
                    return LootPack.UltraRich;

                case "superboss":
                    return LootPack.SuperBoss;

                default:
                    return null;
            }
        }

        private static double Clamp(double percent)
        {
            return Math.Max(0.0, Math.Min(100.0, percent));
        }

        private static bool TryEnum<T>(string raw, out T value)
            where T : struct, Enum
        {
            value = default;

            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            try
            {
                value = (T)Enum.Parse(typeof(T), raw.Trim(), true);
                return Enum.IsDefined(typeof(T), value);
            }
            catch
            {
                return false;
            }
        }

        public static void Warn(GraphContext context, string message)
        {
            if (context == null)
            {
                Console.WriteLine("[Definition] " + message);
                return;
            }

            if (context.Result != null)
            {
                context.Result.Warnings.Add(message);
            }

            Console.WriteLine("[Definition] " + message);
        }

        // ------------------------------------------------------------
        //  Props
        // ------------------------------------------------------------

        //
        // Picks one of the node's lines and says it over the subject's
        // head. Public on purpose: everyone standing nearby hears the
        // greeting, which is what makes a proximity NPC feel alive.
        //
        private void SpeakProximity(GraphNode node, GraphContext context)
        {
            Mobile subject = context.Subject;

            if (subject == null || subject.Deleted)
            {
                return;
            }

            List<string> lines = GetLines(node, "lines");

            if (lines.Count == 0)
            {
                Warn(context, "Proximity: the node has no lines to say.");
                return;
            }

            subject.PublicOverheadMessage(
                MessageType.Regular,
                GetHue(node, "hue", 0x35),
                false,
                lines[Utility.Random(lines.Count)]);
        }

        private static readonly string[] LineKeys = { "text", "line", "value" };

        private static readonly char[] LineBreaks = { '\n', '\r' };

        //
        // Lines arrive either as a textarea (one line per entry) or as an
        // array of strings or { text } rows, so a definition survives
        // whichever editor wrote it.
        //
        private static List<string> GetLines(GraphNode node, string key)
        {
            var lines = new List<string>();

            if (!TryGetProp(node, key, out JsonElement value))
            {
                return lines;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                AddLines(lines, value.GetString());
                return lines;
            }

            if (value.ValueKind != JsonValueKind.Array)
            {
                return lines;
            }

            foreach (JsonElement row in value.EnumerateArray())
            {
                if (row.ValueKind == JsonValueKind.String)
                {
                    AddLines(lines, row.GetString());
                    continue;
                }

                if (row.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (string property in LineKeys)
                {
                    if (row.TryGetProperty(property, out JsonElement text) &&
                        text.ValueKind == JsonValueKind.String)
                    {
                        AddLines(lines, text.GetString());
                        break;
                    }
                }
            }

            return lines;
        }

        private static void AddLines(List<string> lines, string block)
        {
            if (string.IsNullOrWhiteSpace(block))
            {
                return;
            }

            foreach (string raw in block.Split(LineBreaks))
            {
                string line = raw.Trim();

                if (line.Length > 0)
                {
                    lines.Add(line);
                }
            }
        }

        private static int GetHue(GraphNode node, string key, int fallback)
        {
            if (!TryGetProp(node, key, out JsonElement value))
            {
                return fallback;
            }

            if (value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out int number))
            {
                return number;
            }

            if (value.ValueKind != JsonValueKind.String)
            {
                return fallback;
            }

            string text = (value.GetString() ?? string.Empty).Trim();

            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(
                    text.Substring(2),
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out int hex))
            {
                return hex;
            }

            return int.TryParse(
                text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int parsed)
                ? parsed
                : fallback;
        }

        private static bool TryGetProp(GraphNode node, string key, out JsonElement value)
        {
            foreach (KeyValuePair<string, JsonElement> pair in node.Props)
            {
                if (Same(pair.Key, key))
                {
                    value = pair.Value;
                    return true;
                }
            }

            value = default;
            return false;
        }

        private static string GetString(GraphNode node, string key)
        {
            if (!TryGetProp(node, key, out JsonElement value))
            {
                return string.Empty;
            }

            return value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : value.ValueKind == JsonValueKind.Number
                    ? value.ToString()
                    : string.Empty;
        }

        private static int GetInt(GraphNode node, string key, int fallback)
        {
            if (!TryGetProp(node, key, out JsonElement value))
            {
                return fallback;
            }

            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number))
            {
                return number;
            }

            if (value.ValueKind == JsonValueKind.String &&
                int.TryParse(
                    value.GetString(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int parsed))
            {
                return parsed;
            }

            return fallback;
        }

        private static bool TryNumber(GraphNode node, string key, out int value)
        {
            bool found = TryGetProp(node, key, out JsonElement element);

            value = 0;

            if (!found)
            {
                return false;
            }

            if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value))
            {
                return true;
            }

            return element.ValueKind == JsonValueKind.String &&
                   int.TryParse(
                       element.GetString(),
                       NumberStyles.Integer,
                       CultureInfo.InvariantCulture,
                       out value);
        }

        private static double GetDouble(GraphNode node, string key, double fallback)
        {
            if (!TryGetProp(node, key, out JsonElement value))
            {
                return fallback;
            }

            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number))
            {
                return number;
            }

            if (value.ValueKind == JsonValueKind.String &&
                double.TryParse(
                    value.GetString(),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double parsed))
            {
                return parsed;
            }

            return fallback;
        }

        private static bool GetBool(GraphNode node, string key, bool fallback)
        {
            if (!TryGetProp(node, key, out JsonElement value))
            {
                return fallback;
            }

            if (value.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (value.ValueKind == JsonValueKind.False)
            {
                return false;
            }

            return value.ValueKind == JsonValueKind.String &&
                   bool.TryParse(value.GetString(), out bool parsed)
                ? parsed
                : fallback;
        }

        private static IEnumerable<Row> Rows(GraphNode node, string key)
        {
            if (!TryGetProp(node, key, out JsonElement rows) ||
                rows.ValueKind != JsonValueKind.Array)
            {
                yield break;
            }

            foreach (JsonElement entry in rows.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object)
                {
                    yield return new Row(entry);
                }
            }
        }

        private static string Str(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }

        private static int Int(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.Number &&
                   value.TryGetInt32(out int number)
                ? number
                : 0;
        }

        private static int Pin(JsonElement root, string side)
        {
            if (!root.TryGetProperty(side, out JsonElement pin) ||
                pin.ValueKind != JsonValueKind.Object)
            {
                return 0;
            }

            return pin.TryGetProperty("pin", out JsonElement value) &&
                   value.ValueKind == JsonValueKind.Number &&
                   value.TryGetInt32(out int number)
                ? number
                : 0;
        }

        private static string PinString(JsonElement root, string side)
        {
            if (!root.TryGetProperty(side, out JsonElement pin) ||
                pin.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            return pin.TryGetProperty("node", out JsonElement node) &&
                   node.ValueKind == JsonValueKind.String
                ? node.GetString() ?? string.Empty
                : string.Empty;
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }

    public sealed class GraphNode
    {
        public string Id { get; set; }

        public string Type { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public Dictionary<string, JsonElement> Props { get; } =
            new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class GraphEdge
    {
        public string FromNode { get; set; }

        public int FromPin { get; set; }

        public string ToNode { get; set; }

        public int ToPin { get; set; }
    }

    //
    // One execution of one chain: the event subject, anything the event
    // carries (corpse, killer, user), the entity a creation node just
    // produced, and the data already computed for wired pins.
    //
    public sealed class GraphContext
    {
        public GraphContext(SpawnResult result)
        {
            Result = result ?? new SpawnResult();
        }

        public SpawnResult Result { get; }

        public Mobile Subject { get; set; }

        public BaseCreature Creature { get; set; }

        public Item Corpse { get; set; }

        public Mobile Killer { get; set; }

        public Mobile User { get; set; }

        //
        // The other mobile a damage event names: the one who dealt it.
        // event.onGaveMelee puts the defender in User instead, because the
        // subject of that graph is the attacker.
        //
        public Mobile Attacker { get; set; }

        //
        // The damage a damage event reports. Pre-modifier, so it is the
        // number the engine raised, not the hit points the mobile lost.
        //
        public int Amount { get; set; }

        //
        // Set by the event attachment that started this run, so an action
        // node can keep per-creature state (ability cooldowns). Null in the
        // build pass, which happens before any attachment exists.
        //
        public PrototypeGraphAttachment Attachment { get; set; }

        public object Current { get; set; }

        public int Steps { get; set; }

        public Dictionary<string, object> Values { get; } =
            new Dictionary<string, object>(StringComparer.Ordinal);
    }

    //
    // A props row from a "rows" field (skills, resistances).
    //
    public readonly struct Row
    {
        private readonly JsonElement _row;

        public Row(JsonElement row)
        {
            _row = row;
        }

        public string Text(string key)
        {
            if (_row.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            foreach (JsonProperty property in _row.EnumerateObject())
            {
                if (!string.Equals(
                        property.Name,
                        key,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString() ?? string.Empty
                    : property.Value.ValueKind == JsonValueKind.Number
                        ? property.Value.ToString()
                        : property.Value.ValueKind == JsonValueKind.True
                            ? "true"
                        : string.Empty;
            }

            return string.Empty;
        }

        public int Int(string key, int fallback)
        {
            if (_row.ValueKind != JsonValueKind.Object)
            {
                return fallback;
            }

            foreach (JsonProperty property in _row.EnumerateObject())
            {
                if (!string.Equals(
                        property.Name,
                        key,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (property.Value.ValueKind == JsonValueKind.Number &&
                    property.Value.TryGetInt32(out int number))
                {
                    return number;
                }

                if (property.Value.ValueKind == JsonValueKind.String &&
                    int.TryParse(
                        property.Value.GetString(),
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int parsed))
                {
                    return parsed;
                }
            }

            return fallback;
        }
    }
}
