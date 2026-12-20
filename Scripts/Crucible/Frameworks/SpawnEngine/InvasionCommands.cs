// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

using Server.Commands;
using Server.Items;
using Server.Mobiles;
using Server.Targeting;

namespace Server.Engines.JsonSpawner
{
    //
    // In-game management for an invasion spawn node.
    //
    // An invasion is a spawn node with Kind = "invasion" and a route: the
    // same entries, delays, ownership and cleanup a normal node has, plus
    // the destination its creatures march to. That means the operations
    // here are thin - start is RespawnNode, stop is DespawnNode - and the
    // rest is route editing, which has no other in-game surface.
    //
    // The gump calls the same methods the command does, so there is one
    // implementation of every action.
    //
    public static class InvasionCommands
    {
        private static readonly Regex IdPattern =
            new Regex("^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.Compiled);

        public static void Initialize()
        {
            CommandSystem.Register(
                "Invasion",
                AccessLevel.GameMaster,
                Invasion_OnCommand);
        }

        [Usage("Invasion <list|show|create|add|point|undo|march|patrol|start|stop|gump> [id] [args]")]
        [Description(
            "Manages invasion spawn nodes: their creatures, their route and " +
            "whether the force is in the world.")]
        private static void Invasion_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from == null)
            {
                return;
            }

            string action = e.Length > 0
                ? e.GetString(0).Trim().ToLowerInvariant()
                : "list";

            string id = e.Length > 1
                ? e.GetString(1).Trim().ToLowerInvariant()
                : string.Empty;

            switch (action)
            {
                case "list":
                    ListNodes(from);
                    return;

                case "show":
                    Show(from, id);
                    return;

                case "create":
                    if (RequireId(from, id))
                    {
                        Create(from, id);
                    }

                    return;

                case "add":
                {
                    if (!RequireId(from, id))
                    {
                        return;
                    }

                    if (e.Length < 3)
                    {
                        from.SendMessage(
                            33,
                            $"Usage: [Invasion add {id} <template> [count]");
                        return;
                    }

                    int count = e.Length > 3 ? e.GetInt32(3) : 1;

                    AddEntry(from, id, e.GetString(2).Trim(), count);
                    return;
                }

                case "point":
                    if (RequireId(from, id))
                    {
                        BeginPoint(from, id);
                    }

                    return;

                case "undo":
                    if (RequireId(from, id))
                    {
                        UndoPoint(from, id);
                    }

                    return;

                case "march":
                    if (RequireId(from, id))
                    {
                        BeginMarch(from, id);
                    }

                    return;

                case "patrol":
                    if (RequireId(from, id))
                    {
                        TogglePatrol(from, id);
                    }

                    return;

                case "start":
                    if (RequireId(from, id))
                    {
                        Start(from, id);
                    }

                    return;

                case "stop":
                    if (RequireId(from, id))
                    {
                        Stop(from, id);
                    }

                    return;

                case "gump":
                    if (RequireId(from, id))
                    {
                        from.SendGump(new InvasionGump(from, id));
                    }

                    return;

                default:
                    from.SendMessage(
                        33,
                        "Usage: [Invasion <list|show|create|add|point|undo|" +
                        "march|patrol|start|stop|gump> [id] [args]");
                    return;
            }
        }

        // ============================================================
        //  NODE
        // ============================================================

        public static void ListNodes(Mobile from)
        {
            int shown = 0;

            foreach (SpawnDefinition definition in JsonSpawnerEngine.Definitions.Values)
            {
                bool invasion = InvasionRoute.IsInvasion(definition) ||
                                string.Equals(
                                    definition.Kind ?? string.Empty,
                                    InvasionRoute.InvasionKind,
                                    StringComparison.OrdinalIgnoreCase);

                if (!invasion)
                {
                    continue;
                }

                shown++;

                int live = JsonSpawnerEngine.ActiveStates.TryGetValue(
                        definition.Id,
                        out ActiveSpawnState state) &&
                    state != null
                    ? state.LiveEntities.Count
                    : 0;

                from.SendMessage(
                    live > 0 ? 0x40 : 0x35,
                    $"{definition.Id} - {definition.Map?.Name} " +
                    $"{definition.Location.X},{definition.Location.Y} " +
                    $"[{live} live, {definition.Route?.Count ?? 0} point(s)" +
                    (definition.RoutePatrol ? ", patrol" : string.Empty) +
                    "]");
            }

            if (shown == 0)
            {
                from.SendMessage(0x35, "No invasion nodes. Create one with [Invasion create <id>.");
            }
        }

        public static void Show(Mobile from, string id)
        {
            if (!TryGet(from, id, out SpawnDefinition definition))
            {
                return;
            }

            int live = JsonSpawnerEngine.ActiveStates.TryGetValue(id, out ActiveSpawnState state) &&
                state != null
                ? state.LiveEntities.Count
                : 0;

            from.SendMessage(0x35, $"{id} - kind: {definition.Kind}");
            from.SendMessage(
                0x35,
                $"map: {definition.Map?.Name}, node: {definition.Location}, " +
                $"radius: {definition.Radius}");

            from.SendMessage(
                0x35,
                $"entries: {definition.SpawnEntries.Count}, live: {live}, " +
                $"patrol: {(definition.RoutePatrol ? "on" : "off")}");

            string arrivalEvent = string.IsNullOrWhiteSpace(definition.ArrivalEvent)
                ? "none"
                : definition.ArrivalEvent.Trim();

            from.SendMessage(0x35, $"arrival event: {arrivalEvent}");

            string failureEvent = string.IsNullOrWhiteSpace(definition.FailureEvent)
                ? "none"
                : definition.FailureEvent.Trim();
            int failureTimeout = (int)InvasionRoute.FailureTimeoutFor(definition).TotalSeconds;

            from.SendMessage(
                0x35,
                $"failure event: {failureEvent} (timeout {failureTimeout}s)");

            InvasionRoute.RoutePlan route = InvasionRoute.ResolveRoute(definition);

            if (route == null || route.Points.Count == 0)
            {
                from.SendMessage(0x35, "route: empty (creatures will wander normally)");
                return;
            }

            if (!String.IsNullOrWhiteSpace(route.RouteId))
            {
                from.SendMessage(
                    0x35,
                    $"route: {route.RouteId} ({route.Points.Count} point(s), " +
                    $"{route.Legs.Count} leg(s))");
            }

            for (int i = 0; i < route.Points.Count; i++)
            {
                SpawnRoutePoint point = route.Points[i];
                string mapSuffix = route.IsMultiFacet
                    ? $" on {point.MapName}"
                    : String.Empty;

                from.SendMessage(
                    0x35,
                    $"  {i + 1}: ({point.X}, {point.Y}, {point.Z}){mapSuffix}");
            }
        }

        public static void Create(Mobile from, string id)
        {
            if (!IdPattern.IsMatch(id ?? string.Empty))
            {
                from.SendMessage(
                    33,
                    "id must be 2-64 characters of a-z, 0-9, '-' or '_'.");
                return;
            }

            if (JsonSpawnerEngine.Definitions.ContainsKey(id))
            {
                from.SendMessage(33, $"A spawn node named '{id}' already exists.");
                return;
            }

            if (from.Map == null || from.Map == Map.Internal)
            {
                from.SendMessage(33, "You must be in the world to create a spawn node.");
                return;
            }

            Point3D location = from.Location;

            //
            // The proxy has to be in the world before the definition, the
            // same order [AddJsonSpawn uses, or OnLocationChange creates a
            // second definition for the same id.
            //
            var proxy = new JsonSpawnerProxy(id, "Invasion:" + id);

            proxy.MoveToWorld(location, from.Map);

            JsonSpawnerEngine.CreateManualSpawnDefinition(id, location, from.Map);
            JsonSpawnerEngine.RegisterProxyObject(proxy);

            if (!JsonSpawnerEngine.Definitions.TryGetValue(id, out SpawnDefinition definition))
            {
                from.SendMessage(33, $"Node '{id}' was created but could not be read back.");
                return;
            }

            definition.Kind = InvasionRoute.InvasionKind;
            definition.Radius = 6;
            definition.HomeRange = 25;
            definition.HomeRangeIsRelative = false;

            Save(definition);

            from.SendMessage(0x40, $"Invasion node '{id}' created here.");
            from.SendMessage(
                0x35,
                $"Add creatures: [Invasion add {id} <template> <count>. " +
                $"Add a waypoint: [Invasion point {id}.");
        }

        public static void AddEntry(Mobile from, string id, string template, int count)
        {
            if (!TryGet(from, id, out SpawnDefinition definition))
            {
                return;
            }

            if (!InvasionRoute.IsInvasion(definition))
            {
                definition.Kind = InvasionRoute.InvasionKind;
            }

            if (count < 1)
            {
                count = 1;
            }

            definition.SpawnEntries.Add(new SpawnEntry(template, count, count, 1));

            Save(definition);

            from.SendMessage(
                0x40,
                $"'{id}': {count} x {template} " +
                $"({definition.SpawnEntries.Count} entry/entries, " +
                "the node owns them as it spawns).");
        }

        // ============================================================
        //  ROUTE
        // ============================================================

        public static void BeginPoint(Mobile from, string id)
        {
            if (!TryGet(from, id, out _))
            {
                return;
            }

            from.SendMessage(0x35, "Target the next waypoint of the route.");

            from.BeginTarget(
                -1,
                true,
                TargetFlags.None,
                (mobile, targeted) =>
                {
                    if (targeted is not IPoint3D point)
                    {
                        return;
                    }

                    AddPoint(mobile, id, new Point3D(point));
                });
        }

        public static void AddPoint(Mobile from, string id, Point3D location)
        {
            if (!TryGet(from, id, out SpawnDefinition definition))
            {
                return;
            }

            definition.Kind = InvasionRoute.InvasionKind;
            definition.Route ??= new List<Point3D>();
            definition.Route.Add(location);

            Save(definition);

            int marching = InvasionRoute.ApplyNode(id);

            from.SendMessage(
                0x40,
                $"'{id}': waypoint {definition.Route.Count} at {location}." +
                (marching > 0
                    ? $" {marching} creature(s) now follow it."
                    : string.Empty));
        }

        public static void UndoPoint(Mobile from, string id)
        {
            if (!TryGet(from, id, out SpawnDefinition definition))
            {
                return;
            }

            if (definition.Route == null || definition.Route.Count == 0)
            {
                from.SendMessage(33, $"'{id}' has no waypoints to remove.");
                return;
            }

            Point3D removed = definition.Route[definition.Route.Count - 1];

            definition.Route.RemoveAt(definition.Route.Count - 1);

            Save(definition);

            int marching = InvasionRoute.ApplyNode(id);

            from.SendMessage(
                0x40,
                $"'{id}': removed {removed} ({definition.Route.Count} left)" +
                (marching > 0 ? $", {marching} creature(s) updated." : "."));
        }

        public static void BeginMarch(Mobile from, string id)
        {
            if (!TryGet(from, id, out _))
            {
                return;
            }

            from.SendMessage(
                0x35,
                "Target where the force should march. This replaces the route.");

            from.BeginTarget(
                -1,
                true,
                TargetFlags.None,
                (mobile, targeted) =>
                {
                    if (targeted is not IPoint3D point)
                    {
                        return;
                    }

                    March(mobile, id, new Point3D(point));
                });
        }

        public static void March(Mobile from, string id, Point3D location)
        {
            if (!TryGet(from, id, out SpawnDefinition definition))
            {
                return;
            }

            definition.Kind = InvasionRoute.InvasionKind;
            definition.Route ??= new List<Point3D>();
            definition.Route.Clear();
            definition.Route.Add(location);
            definition.RoutePatrol = false;

            Save(definition);

            int marching = InvasionRoute.ApplyNode(id);

            from.SendMessage(
                0x40,
                $"'{id}' marches to {location}: {marching} creature(s) redirected.");

            if (marching == 0)
            {
                from.SendMessage(
                    0x35,
                    "Nothing is spawned; [Invasion start " + id +
                    " to bring the force in.");
            }
        }

        public static void TogglePatrol(Mobile from, string id)
        {
            if (!TryGet(from, id, out SpawnDefinition definition))
            {
                return;
            }

            definition.RoutePatrol = !definition.RoutePatrol;

            Save(definition);

            int marching = InvasionRoute.ApplyNode(id);

            from.SendMessage(
                0x40,
                $"'{id}': patrol {(definition.RoutePatrol ? "on" : "off")}" +
                (marching > 0 ? $" ({marching} creature(s) updated)." : "."));
        }

        // ============================================================
        //  RUN
        // ============================================================

        public static void Start(Mobile from, string id)
        {
            if (!TryGet(from, id, out SpawnDefinition definition))
            {
                return;
            }

            if (definition.SpawnEntries.Count == 0)
            {
                from.SendMessage(
                    33,
                    $"'{id}' has no entries, so there is nothing to spawn.");
                return;
            }

            int removed = JsonSpawnerEngine.RespawnNode(id);

            from.SendMessage(
                0x40,
                $"'{id}' spawned ({removed} old creature(s) removed, " +
                $"{definition.SpawnEntries.Count} entry/entries).");

            if (!InvasionRoute.HasRoute(definition))
            {
                from.SendMessage(
                    0x35,
                    "The route is empty, so the force will wander around the node.");
            }
        }

        public static void Stop(Mobile from, string id)
        {
            if (!TryGet(from, id, out _))
            {
                return;
            }

            int removed = JsonSpawnerEngine.DespawnNode(id);

            from.SendMessage(0x40, $"'{id}' stopped: {removed} creature(s) removed.");
        }

        // ============================================================
        //  HELPERS
        // ============================================================

        public static void Save(SpawnDefinition definition)
        {
            if (definition == null)
            {
                return;
            }

            JsonSpawnerEngine.UpdateSpawnDefinition(definition.Id, definition);
            JsonSpawnerEngine.ForceSaveDatabase();
        }

        public static bool TryGet(
            Mobile from,
            string id,
            out SpawnDefinition definition)
        {
            definition = null;

            if (string.IsNullOrWhiteSpace(id))
            {
                from.SendMessage(33, "An invasion id is required.");
                return false;
            }

            if (!JsonSpawnerEngine.Definitions.TryGetValue(id, out definition) ||
                definition == null)
            {
                from.SendMessage(33, $"No spawn node named '{id}'.");
                return false;
            }

            return true;
        }

        private static bool RequireId(Mobile from, string id)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                return true;
            }

            from.SendMessage(33, "An invasion id is required.");
            return false;
        }
    }
}
