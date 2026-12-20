// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Linq;

using Server.Crucible.Frameworks.Events;
using Server.Engines.XmlSpawner2;
using Server.Mobiles;

namespace Server.Engines.JsonSpawner
{
    //
    // The route an invasion node's creatures march.
    //
    // The movement itself is the engine's, not a second AI: a spawned
    // BaseCreature already has a waypoint mechanism (Mobile.NavPoints plus
    // CurrentNavPoint), and BaseAI.DoActionWander walks it before it ever
    // wanders home. Nav points also make a creature range-insensitive, so a
    // column keeps marching with no player near it. BaseAI falls back to
    // MoveTo - and therefore to a PathFollower - when a step is blocked, so
    // a route is not limited to open ground.
    //
    // What this class owns is the part the engine does not:
    //
    //   Apply       hand a routed creature its waypoints, resuming a saved
    //               waypoint index after a restart or starting at the
    //               nearest point for a fresh spawn,
    //   ApplyAll    the same for every live creature of every routed node,
    //               which is what a restart needs because NavPoints are not
    //               serialized,
    //   the watcher what to do once the last waypoint is reached: hold the
    //               destination (move Home there) or patrol back,
    //   patrol      walk the route in reverse at the end and forward again.
    //
    public static class InvasionRoute
    {
        public const string InvasionKind = "invasion";

        private const int WatchSeconds = 2;
        private const int SettleRange = 8;
        internal const int DefaultFailureTimeoutSeconds = 300;

        private static Timer _watcher;
        private static bool _started;

        //
        // A contiguous stretch of waypoints on one facet. A single-facet route
        // has one leg; a route with points on another facet has one leg per run
        // of same-map points.
        //
        public sealed class RouteLegPlan
        {
            public RouteLegPlan(string mapName, int startIndex, List<Point3D> points)
            {
                MapName = mapName;
                StartIndex = startIndex;
                Points = points;
            }

            public string MapName { get; }

            public int StartIndex { get; }

            public int Count => Points.Count;

            public List<Point3D> Points { get; }
        }

        //
        // The waypoints and patrol flag in effect for one node: either a
        // route named by SpawnDefinition.RouteId or the legacy inline
        // invasion route. Points hold their own facet when it differs from
        // the route's start facet.
        //
        public sealed class RoutePlan
        {
            public RoutePlan(
                List<SpawnRoutePoint> points,
                string defaultMap,
                bool patrol,
                string routeId)
            {
                string fallback =
                    SpawnRouteStore.NormalizeMapName(defaultMap) ??
                    defaultMap ??
                    "Trammel";
                var normalized = new List<SpawnRoutePoint>();

                foreach (SpawnRoutePoint point in points ?? new List<SpawnRoutePoint>())
                {
                    if (point == null)
                    {
                        continue;
                    }

                    string pointMap =
                        SpawnRouteStore.NormalizeMapName(point.MapName) ??
                        fallback;

                    normalized.Add(
                        new SpawnRoutePoint(
                            new Point3D(point.X, point.Y, point.Z),
                            pointMap));
                }

                Points = normalized;
                Legs = BuildLegs(normalized);
                Patrol = patrol;
                RouteId = routeId;
            }

            public RoutePlan(
                List<Point3D> points,
                string mapName,
                bool patrol,
                string routeId)
                : this(
                    (points ?? new List<Point3D>())
                        .Select(point => new SpawnRoutePoint(point, mapName))
                        .ToList(),
                    mapName,
                    patrol,
                    routeId)
            {
            }

            public List<SpawnRoutePoint> Points { get; }

            public List<RouteLegPlan> Legs { get; }

            public bool Patrol { get; }

            // The stored route id in use, or null for an inline invasion route.
            public string RouteId { get; }

            public bool IsMultiFacet => Legs.Count > 1;

            public string StartMapName => Points.Count > 0 ? Points[0].MapName : null;

            private static List<RouteLegPlan> BuildLegs(
                List<SpawnRoutePoint> points)
            {
                var legs = new List<RouteLegPlan>();

                if (points == null || points.Count == 0)
                {
                    return legs;
                }

                int start = 0;
                string mapName = points[0].MapName;

                for (int i = 1; i < points.Count; i++)
                {
                    if (String.Equals(
                            points[i].MapName,
                            mapName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    AddLeg(legs, points, start, i, mapName);
                    start = i;
                    mapName = points[i].MapName;
                }

                AddLeg(legs, points, start, points.Count, mapName);

                return legs;
            }

            private static void AddLeg(
                List<RouteLegPlan> legs,
                List<SpawnRoutePoint> points,
                int start,
                int end,
                string mapName)
            {
                var legPoints = new List<Point3D>(end - start);

                for (int i = start; i < end; i++)
                {
                    legPoints.Add(new Point3D(points[i].X, points[i].Y, points[i].Z));
                }

                legs.Add(new RouteLegPlan(mapName, start, legPoints));
            }
        }

        public static void Initialize()
        {
            if (_started)
            {
                return;
            }

            _started = true;

            // A restart keeps route progress in JsonSpawnerAttachment, so
            // no timer is needed for that; Watch still drives patrol and
            // settling.
            _watcher = new RouteWatcher();
            _watcher.Start();
        }

        public static bool IsInvasion(SpawnDefinition definition)
        {
            return definition != null &&
                   string.Equals(
                       definition.Kind ?? string.Empty,
                       InvasionKind,
                       StringComparison.OrdinalIgnoreCase) &&
                   definition.Route != null &&
                   definition.Route.Count > 0;
        }

        //
        // The route a node walks. A named route wins when it exists, has
        // points and matches the node's map; otherwise an inline invasion
        // route is used. A missing named route falls back to a normal
        // spawner only if the node has no inline route either.
        //
        public static RoutePlan ResolveRoute(SpawnDefinition definition)
        {
            return ResolveRoute(definition?.RouteId, definition);
        }

        public static RoutePlan ResolveRoute(string routeId, SpawnDefinition definition)
        {
            if (definition == null)
            {
                return null;
            }

            if (!String.IsNullOrWhiteSpace(routeId) &&
                SpawnRouteStore.TryGet(routeId, out SpawnRoute route) &&
                route != null &&
                route.Points != null &&
                route.Points.Count > 0 &&
                String.Equals(
                    route.MapName,
                    definition.MapName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return new RoutePlan(route.Points, route.MapName, definition.RoutePatrol, route.Id);
            }

            if (IsInvasion(definition))
            {
                return new RoutePlan(
                    definition.Route,
                    definition.MapName,
                    definition.RoutePatrol,
                    null);
            }

            return null;
        }

        public static bool HasRoute(SpawnDefinition definition)
        {
            return ResolveRoute(definition) != null;
        }

        //
        // True for a live creature walking a resolved route. A non-patrol
        // creature settled at its destination is not walking the route, so
        // a gate must leave it where it stands.
        //
        public static bool IsRoutedCreature(BaseCreature creature)
        {
            if (creature == null || creature.Deleted || creature.Controlled)
            {
                return false;
            }

            return IsRoutedAttachment(FindAttachment(creature));
        }

        internal static bool IsRoutedAttachment(JsonSpawnerAttachment attachment)
        {
            if (attachment == null ||
                String.IsNullOrWhiteSpace(attachment.SpawnerId) ||
                !JsonSpawnerEngine.Definitions.TryGetValue(
                    attachment.SpawnerId,
                    out SpawnDefinition definition) ||
                definition == null)
            {
                return false;
            }

            RoutePlan route = ResolveRoute(attachment.RouteId, definition) ??
                              ResolveRoute(definition.RouteId, definition);

            return route != null &&
                   (route.Patrol ||
                    attachment.RouteIndex != JsonSpawnerAttachment.RouteIndexSettled);
        }

        internal static TimeSpan FailureTimeoutFor(SpawnDefinition definition)
        {
            TimeSpan timeout = definition?.FailureTimeout ?? TimeSpan.Zero;

            return timeout > TimeSpan.Zero
                ? timeout
                : TimeSpan.FromSeconds(DefaultFailureTimeoutSeconds);
        }

        //
        // BaseAI calls this when the current waypoint changes, so a save
        // between watcher ticks persists the new index instead of the
        // waypoint the creature already reached. The watcher remains as a
        // safety net for legacy or out-of-band changes.
        //
        internal static void SyncProgress(BaseCreature creature)
        {
            if (creature == null || creature.Deleted)
            {
                return;
            }

            JsonSpawnerAttachment attachment = FindAttachment(creature);

            if (attachment == null || String.IsNullOrWhiteSpace(attachment.SpawnerId) ||
                !JsonSpawnerEngine.Definitions.TryGetValue(
                    attachment.SpawnerId,
                    out SpawnDefinition definition) ||
                definition == null)
            {
                return;
            }

            string routeId = !String.IsNullOrWhiteSpace(attachment.RouteId)
                ? attachment.RouteId
                : definition.RouteId;
            RoutePlan route = ResolveRoute(routeId, definition);

            if (route == null &&
                !String.Equals(
                    routeId,
                    definition.RouteId,
                    StringComparison.OrdinalIgnoreCase))
            {
                route = ResolveRoute(definition.RouteId, definition);
            }

            if (route == null || attachment.RouteLeg == JsonSpawnerAttachment.RouteLegWrap)
            {
                return;
            }

            int legIndex = attachment.RouteLeg;

            if (legIndex < 0 || legIndex >= route.Legs.Count)
            {
                legIndex = FindLegForMap(route, creature.Map, 0);

                if (legIndex < 0)
                {
                    return;
                }
            }

            RouteLegPlan leg = route.Legs[legIndex];

            if (!MapMatches(leg.MapName, creature.Map))
            {
                legIndex = ResolveContinuingLeg(route, attachment, creature.Map);

                if (legIndex < 0)
                {
                    return;
                }

                leg = route.Legs[legIndex];
            }

            if (creature.CurrentNavPoint < 0)
            {
                attachment.RouteProgressSeq++;

                if (legIndex + 1 < route.Legs.Count)
                {
                    attachment.RouteLeg = legIndex + 1;
                    attachment.RouteIndex = 0;
                }
                else if (route.Patrol)
                {
                    attachment.RouteLeg = route.Legs.Count > 1
                        ? JsonSpawnerAttachment.RouteLegWrap
                        : 0;
                    attachment.RouteIndex = 0;
                }
                else
                {
                    attachment.RouteLeg = legIndex;
                    attachment.RouteIndex = JsonSpawnerAttachment.RouteIndexSettled;
                }

                return;
            }

            if (creature.CurrentNavPoint < leg.Count)
            {
                attachment.RouteLeg = legIndex;
                attachment.RouteIndex = creature.CurrentNavPoint;
            }
        }

        internal static int PersistRouteIndex(bool patrol, int currentNavPoint)
        {
            if (currentNavPoint >= 0)
            {
                return currentNavPoint;
            }

            return patrol ? 0 : JsonSpawnerAttachment.RouteIndexSettled;
        }

        private static bool MapMatches(string mapName, Map map)
        {
            return map != null &&
                   String.Equals(
                       mapName ?? String.Empty,
                       map.Name ?? String.Empty,
                       StringComparison.OrdinalIgnoreCase);
        }

        private static int FindLegForMap(RoutePlan route, Map map, int fromLeg)
        {
            if (route == null || map == null)
            {
                return -1;
            }

            int start = Math.Max(0, fromLeg);

            for (int i = start; i < route.Legs.Count; i++)
            {
                if (MapMatches(route.Legs[i].MapName, map))
                {
                    return i;
                }
            }

            return -1;
        }

        //
        // Which leg to use when a saved creature is seen on a facet. A leg
        // boundary wait keeps RouteIndex 0 on the next leg while the creature
        // still stands on the previous leg's facet, so that case resolves back
        // to the previous leg for the watcher to hold.
        //
        private static int ResolveContinuingLeg(
            RoutePlan route,
            JsonSpawnerAttachment attachment,
            Map map)
        {
            if (route == null || map == null)
            {
                return -1;
            }

            if (attachment == null)
            {
                return FindLegForMap(route, map, 0);
            }

            if (attachment.RouteLeg == JsonSpawnerAttachment.RouteLegWrap)
            {
                return route.Legs.Count > 0 && MapMatches(route.Legs[0].MapName, map)
                    ? 0
                    : -1;
            }

            int savedLeg = attachment.RouteLeg;

            if (savedLeg >= 0 && savedLeg < route.Legs.Count)
            {
                if (MapMatches(route.Legs[savedLeg].MapName, map))
                {
                    return savedLeg;
                }

                if (savedLeg > 0 &&
                    attachment.RouteIndex == 0 &&
                    MapMatches(route.Legs[savedLeg - 1].MapName, map))
                {
                    return -1;
                }

                return FindLegForMap(route, map, savedLeg + 1);
            }

            return FindLegForMap(route, map, 0);
        }

        //
        // Gives one creature its route. Called as it spawns; also called
        // again after a restart or after a route is edited. ResumeSaved
        // preserves the waypoint index stored on the creature and leaves a
        // finished non-patrol creature settled instead of walking again.
        //
        public static bool Apply(BaseCreature creature, SpawnDefinition definition)
        {
            return Apply(creature, definition, false);
        }

        private static bool Apply(
            BaseCreature creature,
            SpawnDefinition definition,
            bool resumeSaved)
        {
            if (creature == null || creature.Deleted || !creature.Alive)
            {
                return false;
            }

            RoutePlan route = ResolveRoute(definition);
            JsonSpawnerAttachment attachment = FindAttachment(creature);

            if (attachment != null)
            {
                string expectedRouteId = route != null
                    ? route.RouteId
                    : (String.IsNullOrWhiteSpace(definition?.RouteId)
                        ? null
                        : definition.RouteId.Trim());

                if (!String.Equals(
                        attachment.RouteId,
                        expectedRouteId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    attachment.RouteId = expectedRouteId;
                }
            }

            if (creature.Controlled || route == null)
            {
                return false;
            }

            Map map = creature.Map;

            if (map == null || map == Map.Internal || route.Legs.Count == 0)
            {
                return false;
            }

            if (!MapMatches(route.StartMapName, definition.Map) ||
                !String.Equals(
                    route.StartMapName,
                    definition.MapName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (resumeSaved && attachment != null)
            {
                if (attachment.RouteIndex == JsonSpawnerAttachment.RouteIndexSettled &&
                    !route.Patrol)
                {
                    return false;
                }
            }

            int legIndex = -1;
            bool wrapped = false;

            if (resumeSaved && attachment != null)
            {
                if (attachment.RouteLeg == JsonSpawnerAttachment.RouteLegWrap)
                {
                    if (route.Patrol &&
                        route.Legs.Count > 0 &&
                        MapMatches(route.Legs[0].MapName, map))
                    {
                        legIndex = 0;
                        wrapped = true;
                    }
                }
                else if (attachment.RouteLeg >= 0 &&
                         attachment.RouteLeg < route.Legs.Count &&
                         MapMatches(route.Legs[attachment.RouteLeg].MapName, map))
                {
                    legIndex = attachment.RouteLeg;
                }
            }

            if (legIndex < 0)
            {
                legIndex = FindLegForMap(route, map, 0);
            }

            if (legIndex < 0)
            {
                return false;
            }

            RouteLegPlan leg = route.Legs[legIndex];
            int start = -1;

            if (resumeSaved && attachment != null)
            {
                if (wrapped)
                {
                    start = 0;
                }
                else if (attachment.RouteLeg == legIndex &&
                         attachment.RouteIndex >= 0 &&
                         attachment.RouteIndex < leg.Count)
                {
                    start = attachment.RouteIndex;
                }
            }

            if (start < 0)
            {
                start = NearestIndex(leg.Points, creature.Location);
            }

            //
            // Pathfinding and stuck handling are opt-in on a creature: a
            // lane walker written against direct steps keeps them. The
            // waypoint height is kept too, so the AI does not treat a point
            // on another floor of the same tile as reached.
            //
            creature.NavPathfinding = true;
            creature.NavPoints[map] = new List<Point3D>(leg.Points);
            creature.CurrentNavPoint = start;

            if (attachment != null)
            {
                attachment.RouteLeg = legIndex;
                attachment.RouteIndex = start;
            }

            creature.AIObject?.Activate();

            return true;
        }

        //
        // Every owned creature of every routed node. Run once the spawn
        // engine has rebuilt its ownership after a load: NavPoints live in
        // memory only, so without this a saved invasion stops where it
        // stood and walks its creature home.
        //
        public static int ApplyAll()
        {
            int applied = 0;

            foreach (KeyValuePair<object, (string Id, ActiveSpawnState State, string EntryId)> pair
                     in JsonSpawnerEngine.Ownership.ToList())
            {
                if (pair.Key is not BaseCreature creature)
                {
                    continue;
                }

                if (!JsonSpawnerEngine.Definitions.TryGetValue(
                        pair.Value.Id,
                        out SpawnDefinition definition))
                {
                    continue;
                }

                if (Apply(creature, definition, true))
                {
                    applied++;
                }
            }

            if (applied > 0)
            {
                Console.WriteLine(
                    $"[Invasion] {applied} creature(s) resumed their route.");
            }

            return applied;
        }

        //
        // One node's live creatures. Called after a route is edited so a
        // marching column takes the change without being respawned.
        //
        public static int ApplyNode(string id)
        {
            if (string.IsNullOrWhiteSpace(id) ||
                !JsonSpawnerEngine.ActiveStates.TryGetValue(id, out ActiveSpawnState state) ||
                state?.Definition == null)
            {
                return 0;
            }

            int applied = 0;

            foreach (object entity in state.LiveEntities.ToList())
            {
                if (entity is BaseCreature creature &&
                    Apply(creature, state.Definition))
                {
                    applied++;
                }
            }

            return applied;
        }

        //
        // Keeps live creatures' attachments aligned with a renamed route
        // without resetting their waypoint progress.
        //
        public static int SetRouteIdForNode(string id, string routeId)
        {
            if (string.IsNullOrWhiteSpace(id) ||
                !JsonSpawnerEngine.ActiveStates.TryGetValue(id, out ActiveSpawnState state) ||
                state?.Definition == null)
            {
                return 0;
            }

            string value = string.IsNullOrWhiteSpace(routeId)
                ? null
                : routeId.Trim();
            int updated = 0;

            foreach (object entity in state.LiveEntities.ToList())
            {
                if (entity is not BaseCreature creature)
                {
                    continue;
                }

                JsonSpawnerAttachment attachment = FindAttachment(creature);

                if (attachment == null ||
                    String.Equals(attachment.RouteId, value, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                attachment.RouteId = value;
                updated++;
            }

            return updated;
        }

        //
        // A stuck creature used to skip a waypoint with only a DebugSay line
        // overhead, which an operator watching the shard console could not
        // see. One console line per abandoned point names the node and
        // template from the creature's JsonSpawnerAttachment so a broken
        // route is visible while the event runs.
        //
        public static void ReportAbandoned(
            BaseCreature creature,
            Map map,
            int index,
            Point2D point,
            int stuckSeconds)
        {
            string nodeId = "unknown node";
            string template = creature?.GetType().Name ?? "creature";

            JsonSpawnerAttachment attachment = FindAttachment(creature);

            if (attachment != null)
            {
                if (!string.IsNullOrWhiteSpace(attachment.SpawnerId))
                {
                    nodeId = attachment.SpawnerId;
                }

                if (!string.IsNullOrWhiteSpace(attachment.TemplateName))
                {
                    template = attachment.TemplateName;
                }
            }

            RecordAbandoned(
                nodeId,
                template,
                index,
                point,
                map?.Name,
                stuckSeconds);

            if (attachment != null &&
                !String.IsNullOrWhiteSpace(attachment.SpawnerId) &&
                JsonSpawnerEngine.ActiveStates.TryGetValue(
                    attachment.SpawnerId,
                    out ActiveSpawnState state) &&
                state?.Definition != null &&
                !String.IsNullOrWhiteSpace(state.Definition.FailureEvent))
            {
                TryFailNode(
                    state,
                    state.Definition,
                    $"waypoint {index + 1} abandoned");
            }
        }

        internal static void RecordAbandoned(
            string nodeId,
            string template,
            int index,
            Point2D point,
            string mapName,
            int stuckSeconds)
        {
            Console.WriteLine(
                AbandonedWaypointMessage(
                    nodeId,
                    template,
                    index,
                    point,
                    mapName,
                    stuckSeconds));

            EventEngine.LogActivity(
                nodeId,
                AbandonedWaypointDetail(
                    template,
                    index,
                    point,
                    mapName,
                    stuckSeconds),
                false);
        }

        internal static string AbandonedWaypointMessage(
            string nodeId,
            string template,
            int index,
            Point2D point,
            string mapName,
            int stuckSeconds)
        {
            return
                $"[Invasion] {nodeId}: " +
                AbandonedWaypointDetail(
                    template,
                    index,
                    point,
                    mapName,
                    stuckSeconds);
        }

        internal static string AbandonedWaypointDetail(
            string template,
            int index,
            Point2D point,
            string mapName,
            int stuckSeconds)
        {
            return
                $"{template} abandoned waypoint {index + 1} " +
                $"at {point.X},{point.Y} on {mapName ?? "unknown map"} after " +
                $"{stuckSeconds}s without changing tile.";
        }

        public static int NearestIndex(List<Point3D> route, Point3D from)
        {
            if (route == null || route.Count == 0)
            {
                return -1;
            }

            int best = 0;
            long bestDistance = long.MaxValue;

            for (int i = 0; i < route.Count; i++)
            {
                long dx = route[i].X - from.X;
                long dy = route[i].Y - from.Y;
                long dz = route[i].Z - from.Z;
                long distance = dx * dx + dy * dy + dz * dz;

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            return best;
        }

        private static JsonSpawnerAttachment FindAttachment(BaseCreature creature)
        {
            if (creature == null)
            {
                return null;
            }

            return XmlAttach.FindAttachment(
                creature,
                typeof(JsonSpawnerAttachment)) as JsonSpawnerAttachment;
        }

        //
        // NavPoints has no "finished" flag to read before the AI resets the
        // index to -1 and walks home, so the state is read back the same
        // way the AI leaves it: an index of -1 with waypoints still present
        // means the column reached the end of the route.
        //
        private static void Watch()
        {
            foreach (ActiveSpawnState state in JsonSpawnerEngine.ActiveStates.Values)
            {
                SpawnDefinition definition = state?.Definition;

                if (definition == null || state.LiveEntities.Count == 0)
                {
                    continue;
                }

                bool hasArrival = !String.IsNullOrWhiteSpace(definition.ArrivalEvent);
                bool configuredRoute =
                    !String.IsNullOrWhiteSpace(definition.RouteId) ||
                    (definition.Route != null && definition.Route.Count > 0) ||
                    definition.RoutePatrol;
                bool hasFailure =
                    configuredRoute &&
                    !String.IsNullOrWhiteSpace(definition.FailureEvent);

                if (hasFailure && HasFailureMarker(state))
                {
                    state.FailureFired = true;
                    state.FailureHandled = true;
                    state.ArrivalHandled = true;
                    MarkFailureAttachments(state);
                }

                if (hasArrival &&
                    !state.ArrivalHandled &&
                    !state.FailureFired &&
                    HasArrivalMarker(state))
                {
                    //
                    // A persisted settled column carries its marker on its
                    // attachments, so a shard restart does not fire the same
                    // arrival again. Mark every live creature now: one
                    // attached before this first watch tick may not carry it
                    // yet.
                    //
                    state.ArrivalHandled = true;
                    state.FailureHandled = true;
                    MarkArrivalAttachments(state);
                }

                bool wantsArrival =
                    hasArrival &&
                    !state.ArrivalHandled &&
                    !state.FailureFired;
                bool wantsFailure = hasFailure && !state.FailureHandled;
                int pending = 0;
                bool anySettled = false;
                int progressKey = 0;

                foreach (object entity in state.LiveEntities.ToList())
                {
                    if (entity is not BaseCreature creature ||
                        creature.Deleted ||
                        creature.Alive == false)
                    {
                        continue;
                    }

                    if (creature.Map == null || creature.Map == Map.Internal)
                    {
                        continue;
                    }

                    bool hasNavPoints = creature.NavPoints.ContainsKey(creature.Map);

                    if (!hasNavPoints && !wantsArrival && !wantsFailure)
                    {
                        continue;
                    }

                    JsonSpawnerAttachment attachment = FindAttachment(creature);
                    string routeId =
                        attachment != null && !String.IsNullOrWhiteSpace(attachment.RouteId)
                            ? attachment.RouteId
                            : definition.RouteId;
                    RoutePlan route = ResolveRoute(routeId, definition);

                    if (route == null &&
                        !String.Equals(
                            routeId,
                            definition.RouteId,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        route = ResolveRoute(definition.RouteId, definition);

                        if (route != null && attachment != null)
                        {
                            attachment.RouteId = route.RouteId;
                        }
                    }

                    if (route == null)
                    {
                        continue;
                    }

                    if (!hasNavPoints)
                    {
                        if (!route.Patrol &&
                            attachment != null &&
                            attachment.RouteIndex == JsonSpawnerAttachment.RouteIndexSettled)
                        {
                            anySettled = true;

                            if (wantsFailure)
                            {
                                progressKey ^= ProgressToken(
                                    creature,
                                    attachment.RouteLeg,
                                    attachment.RouteIndex,
                                    attachment.RouteProgressSeq,
                                    creature.Map);
                            }

                            continue;
                        }

                        bool noNavWrapWait =
                            attachment != null &&
                            route.Legs.Count > 1 &&
                            attachment.RouteLeg == JsonSpawnerAttachment.RouteLegWrap &&
                            MapMatches(route.Legs[route.Legs.Count - 1].MapName, creature.Map) &&
                            !MapMatches(route.Legs[0].MapName, creature.Map);
                        bool noNavBoundaryWait =
                            attachment != null &&
                            attachment.RouteLeg > 0 &&
                            attachment.RouteLeg < route.Legs.Count &&
                            attachment.RouteIndex == 0 &&
                            MapMatches(
                                route.Legs[attachment.RouteLeg - 1].MapName,
                                creature.Map) &&
                            !MapMatches(route.Legs[attachment.RouteLeg].MapName, creature.Map);

                        if (noNavWrapWait || noNavBoundaryWait)
                        {
                            HoldForNextLeg(creature);
                            pending++;

                            if (wantsFailure)
                            {
                                progressKey ^= ProgressToken(
                                    creature,
                                    attachment.RouteLeg,
                                    attachment.RouteIndex,
                                    attachment.RouteProgressSeq,
                                    creature.Map);
                            }

                            continue;
                        }

                        if (FindLegForMap(route, creature.Map, 0) >= 0 &&
                            Apply(creature, definition, true))
                        {
                            attachment = FindAttachment(creature);
                            hasNavPoints = creature.NavPoints.ContainsKey(creature.Map);
                        }

                        if (!hasNavPoints)
                        {
                            if (wantsFailure && attachment != null)
                            {
                                progressKey ^= ProgressToken(
                                    creature,
                                    attachment.RouteLeg,
                                    attachment.RouteIndex,
                                    attachment.RouteProgressSeq,
                                    creature.Map);
                            }

                            continue;
                        }
                    }

                    int legIndex = -1;
                    bool wrapWait = false;
                    bool boundaryWait = false;

                    if (attachment != null)
                    {
                        if (route.Legs.Count > 1 &&
                            attachment.RouteLeg == JsonSpawnerAttachment.RouteLegWrap &&
                            MapMatches(route.Legs[route.Legs.Count - 1].MapName, creature.Map))
                        {
                            wrapWait = true;
                            legIndex = route.Legs.Count - 1;
                        }
                        else if (attachment.RouteLeg >= 0 &&
                                 attachment.RouteLeg < route.Legs.Count)
                        {
                            if (MapMatches(route.Legs[attachment.RouteLeg].MapName, creature.Map))
                            {
                                legIndex = attachment.RouteLeg;
                            }
                            else if (attachment.RouteLeg > 0 &&
                                     attachment.RouteIndex == 0 &&
                                     MapMatches(
                                         route.Legs[attachment.RouteLeg - 1].MapName,
                                         creature.Map))
                            {
                                legIndex = attachment.RouteLeg - 1;
                                boundaryWait = true;
                            }
                        }
                    }

                    if (legIndex < 0)
                    {
                        legIndex = FindLegForMap(route, creature.Map, 0);
                    }

                    if (legIndex < 0)
                    {
                        if (wantsFailure && attachment != null)
                        {
                            progressKey ^= ProgressToken(
                                creature,
                                attachment.RouteLeg,
                                attachment.RouteIndex,
                                attachment.RouteProgressSeq,
                                creature.Map);
                        }

                        continue;
                    }

                    RouteLegPlan leg = route.Legs[legIndex];

                    if (wrapWait || boundaryWait)
                    {
                        HoldForNextLeg(creature);

                        if (wrapWait)
                        {
                            //
                            // A multi-facet patrol finished its last leg and
                            // waits on the last map for the start facet
                            // again. The attachment already carries RouteLegWrap.
                            //
                        }

                        pending++;

                        if (wantsFailure)
                        {
                            progressKey ^= ProgressToken(
                                creature,
                                attachment != null
                                    ? attachment.RouteLeg
                                    : legIndex,
                                attachment != null ? attachment.RouteIndex : 0,
                                attachment != null ? attachment.RouteProgressSeq : 0,
                                creature.Map);
                        }

                        continue;
                    }

                    if (creature.CurrentNavPoint >= 0)
                    {
                        int current = creature.CurrentNavPoint;

                        if (attachment != null &&
                            (attachment.RouteLeg != legIndex ||
                             attachment.RouteIndex != current))
                        {
                            attachment.RouteLeg = legIndex;
                            attachment.RouteIndex = current;
                        }

                        pending++;

                        if (wantsFailure)
                        {
                            progressKey ^= ProgressToken(
                                creature,
                                legIndex,
                                current,
                                attachment != null ? attachment.RouteProgressSeq : 0,
                                creature.Map);
                        }

                        continue;
                    }

                    if (route.Patrol)
                    {
                        if (legIndex + 1 < route.Legs.Count)
                        {
                            //
                            // The leg ended on this facet. Move to the next
                            // leg's first waypoint and hold here until the
                            // creature reaches that facet.
                            //
                            HoldForNextLeg(creature);

                            if (attachment != null)
                            {
                                attachment.RouteLeg = legIndex + 1;
                                attachment.RouteIndex = 0;
                            }

                            pending++;

                            if (wantsFailure)
                            {
                                progressKey ^= ProgressToken(
                                    creature,
                                    legIndex + 1,
                                    0,
                                    attachment != null ? attachment.RouteProgressSeq : 0,
                                    creature.Map);
                            }

                            continue;
                        }

                        if (route.Legs.Count > 1)
                        {
                            HoldForNextLeg(creature);

                            if (attachment != null)
                            {
                                attachment.RouteLeg = JsonSpawnerAttachment.RouteLegWrap;
                                attachment.RouteIndex = 0;
                            }

                            pending++;

                            if (wantsFailure)
                            {
                                progressKey ^= ProgressToken(
                                    creature,
                                    JsonSpawnerAttachment.RouteLegWrap,
                                    0,
                                    attachment != null ? attachment.RouteProgressSeq : 0,
                                    creature.Map);
                            }

                            continue;
                        }

                        creature.CurrentNavPoint = 0;

                        if (attachment != null)
                        {
                            attachment.RouteLeg = 0;
                            attachment.RouteIndex = 0;
                            attachment.RouteProgressSeq++;
                        }

                        pending++;

                        if (wantsFailure)
                        {
                            progressKey ^= ProgressToken(
                                creature,
                                0,
                                0,
                                attachment != null ? attachment.RouteProgressSeq : 0,
                                creature.Map);
                        }

                        continue;
                    }

                    if (legIndex + 1 < route.Legs.Count)
                    {
                        HoldForNextLeg(creature);

                        if (attachment != null)
                        {
                            attachment.RouteLeg = legIndex + 1;
                            attachment.RouteIndex = 0;
                        }

                        pending++;

                        if (wantsFailure)
                        {
                            progressKey ^= ProgressToken(
                                creature,
                                legIndex + 1,
                                0,
                                attachment != null ? attachment.RouteProgressSeq : 0,
                                creature.Map);
                        }

                        continue;
                    }

                    creature.NavPoints.Remove(creature.Map);
                    creature.CurrentNavPoint = -1;
                    creature.NavPathfinding = false;

                    if (attachment != null)
                    {
                        attachment.RouteLeg = legIndex;
                        attachment.RouteIndex = JsonSpawnerAttachment.RouteIndexSettled;
                    }

                    //
                    // Home is what the AI wanders around once the route is
                    // done. Left where it spawned, the column would walk all
                    // the way back to the camp instead of holding the town.
                    //
                    // Its own position, not the last waypoint: a creature
                    // that reached the end stands there, and one that had a
                    // waypoint abandoned holds the ground it did take rather
                    // than turning around towards a point it cannot reach.
                    //
                    creature.Home = creature.Location;

                    if (creature.RangeHome < SettleRange)
                    {
                        creature.RangeHome = SettleRange;
                    }

                    anySettled = true;

                    if (wantsFailure)
                    {
                        progressKey ^= ProgressToken(
                            creature,
                            legIndex,
                            JsonSpawnerAttachment.RouteIndexSettled,
                            attachment != null ? attachment.RouteProgressSeq : 0,
                            creature.Map);
                    }
                }

                if (wantsArrival &&
                    pending == 0 &&
                    anySettled)
                {
                    state.ArrivalHandled = true;
                    state.FailureHandled = true;
                    MarkArrivalAttachments(state);
                    TriggerArrival(definition);
                    continue;
                }

                if (!wantsFailure)
                {
                    continue;
                }

                if (pending == 0 && anySettled)
                {
                    state.FailureHandled = true;
                    state.ArrivalHandled = true;
                    continue;
                }

                DateTime now = DateTime.UtcNow;

                if (!state.FailureProgressSet)
                {
                    //
                    // Start the window when the watcher first samples a live
                    // force, not when the state object was built. Scheduled
                    // and proximity nodes can be built long before they spawn.
                    //
                    state.FailureProgressSet = true;
                    state.FailureProgressKey = progressKey;
                    state.FailureProgressSinceUtc = now;
                }
                else if (state.FailureProgressKey != progressKey)
                {
                    state.FailureProgressKey = progressKey;
                    state.FailureProgressSinceUtc = now;
                }

                TimeSpan timeout = FailureTimeoutFor(definition);

                if (now - state.FailureProgressSinceUtc >= timeout)
                {
                    TryFailNode(
                        state,
                        definition,
                        $"no route progress for {(int)timeout.TotalSeconds}s");
                }
            }
        }

        private static void HoldForNextLeg(BaseCreature creature)
        {
            if (creature == null || creature.Deleted)
            {
                return;
            }

            creature.NavPoints.Remove(creature.Map);
            creature.CurrentNavPoint = -1;
            creature.NavPathfinding = false;
            creature.Home = creature.Location;

            if (creature.RangeHome < SettleRange)
            {
                creature.RangeHome = SettleRange;
            }
        }

        private static int ProgressToken(
            BaseCreature creature,
            int legIndex,
            int routeIndex,
            int progressSeq,
            Map map)
        {
            int serial = creature?.Serial.Value ?? 0;
            int mapId = map?.MapID ?? 0;
            int hash = serial;

            unchecked
            {
                hash = hash * 397 ^ legIndex;
                hash = hash * 397 ^ routeIndex;
                hash = hash * 397 ^ progressSeq;
                hash = hash * 397 ^ mapId;
            }

            return hash;
        }

        private static void TryFailNode(
            ActiveSpawnState state,
            SpawnDefinition definition,
            string reason)
        {
            if (state == null ||
                definition == null ||
                state.FailureHandled ||
                String.IsNullOrWhiteSpace(definition.FailureEvent))
            {
                return;
            }

            state.FailureFired = true;
            state.FailureHandled = true;
            state.ArrivalHandled = true;
            MarkFailureAttachments(state);
            TriggerFailure(definition, reason);
        }

        private static bool HasFailureMarker(ActiveSpawnState state)
        {
            foreach (object entity in state.LiveEntities.ToList())
            {
                if (entity is BaseCreature creature &&
                    !creature.Deleted &&
                    FindAttachment(creature)?.FailureEventFired == true)
                {
                    return true;
                }
            }

            return false;
        }

        private static void MarkFailureAttachments(ActiveSpawnState state)
        {
            foreach (object entity in state.LiveEntities.ToList())
            {
                if (entity is not BaseCreature creature || creature.Deleted)
                {
                    continue;
                }

                JsonSpawnerAttachment attachment = FindAttachment(creature);

                if (attachment != null)
                {
                    attachment.FailureEventFired = true;
                }
            }
        }

        private static void TriggerFailure(
            SpawnDefinition definition,
            string reason)
        {
            string eventId = definition.FailureEvent?.Trim();

            if (String.IsNullOrWhiteSpace(eventId))
            {
                return;
            }

            if (EventEngine.IsRunning(eventId))
            {
                Console.WriteLine(
                    $"[Invasion] {definition.Id}: failure event '{eventId}' " +
                    "did not start: it is already running.");

                return;
            }

            bool started = EventEngine.TryStartFromHook(
                $"invasion '{definition.Id}' failure",
                eventId,
                out string error);

            if (started)
            {
                Console.WriteLine(
                    $"[Invasion] {definition.Id}: failure event '{eventId}' " +
                    $"started ({reason}).");
            }
            else
            {
                Console.WriteLine(
                    $"[Invasion] {definition.Id}: failure event '{eventId}' " +
                    $"did not start: {error}");
            }
        }

        private static bool HasArrivalMarker(ActiveSpawnState state)
        {
            foreach (object entity in state.LiveEntities.ToList())
            {
                if (entity is BaseCreature creature &&
                    !creature.Deleted &&
                    FindAttachment(creature)?.ArrivalEventFired == true)
                {
                    return true;
                }
            }

            return false;
        }

        private static void MarkArrivalAttachments(ActiveSpawnState state)
        {
            foreach (object entity in state.LiveEntities.ToList())
            {
                if (entity is not BaseCreature creature || creature.Deleted)
                {
                    continue;
                }

                JsonSpawnerAttachment attachment = FindAttachment(creature);

                if (attachment != null)
                {
                    attachment.ArrivalEventFired = true;
                }
            }
        }

        private static void TriggerArrival(SpawnDefinition definition)
        {
            string eventId = definition.ArrivalEvent?.Trim();

            if (String.IsNullOrWhiteSpace(eventId))
            {
                return;
            }

            if (EventEngine.IsRunning(eventId))
            {
                Console.WriteLine(
                    $"[Invasion] {definition.Id}: arrival event '{eventId}' " +
                    "did not start: it is already running.");

                return;
            }

            bool started = EventEngine.TryStartFromHook(
                $"invasion '{definition.Id}' arrival",
                eventId,
                out string error);

            if (started)
            {
                Console.WriteLine(
                    $"[Invasion] {definition.Id}: arrival event '{eventId}' started.");
            }
            else
            {
                Console.WriteLine(
                    $"[Invasion] {definition.Id}: arrival event '{eventId}' " +
                    $"did not start: {error}");
            }
        }

        private sealed class RouteWatcher : Timer
        {
            public RouteWatcher()
                : base(
                    TimeSpan.FromSeconds(WatchSeconds),
                    TimeSpan.FromSeconds(WatchSeconds))
            {
            }

            protected override void OnTick()
            {
                try
                {
                    Watch();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Invasion] route watch failed: {ex.Message}");
                }
            }
        }
    }
}
