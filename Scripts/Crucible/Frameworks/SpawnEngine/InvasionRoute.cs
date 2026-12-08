using System;
using System.Collections.Generic;
using System.Linq;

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
    //   Apply       hand a routed creature its waypoints, starting from the
    //               nearest point so a creature that has already walked
    //               half the route does not turn around,
    //   ApplyAll    the same for every live creature of every invasion node,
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

        private static Timer _watcher;
        private static bool _started;

        public static void Initialize()
        {
            if (_started)
            {
                return;
            }

            _started = true;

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
        // Gives one creature its route. Called as it spawns; also called
        // again after a restart or after a route is edited, which is why it
        // can be applied to a creature that is already walking.
        //
        public static bool Apply(BaseCreature creature, SpawnDefinition definition)
        {
            if (creature == null || creature.Deleted || !creature.Alive)
            {
                return false;
            }

            if (creature.Controlled || !IsInvasion(definition))
            {
                return false;
            }

            Map map = definition.Map;

            if (map == null || map == Map.Internal || creature.Map != map)
            {
                return false;
            }

            List<Point2D> points = new List<Point2D>();

            foreach (Point3D point in definition.Route)
            {
                points.Add(new Point2D(point));
            }

            //
            // Pathfinding and stuck handling are opt-in on a creature: a
            // lane walker written against direct steps keeps them.
            //
            creature.NavPathfinding = true;
            creature.NavPoints[map] = points;
            creature.CurrentNavPoint = NearestIndex(definition.Route, creature.Location);

            creature.AIObject?.Activate();

            return true;
        }

        //
        // Every owned creature of every invasion node. Run once the spawn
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

                if (Apply(creature, definition))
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
                long distance = dx * dx + dy * dy;

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            return best;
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

                if (!IsInvasion(definition) || state.LiveEntities.Count == 0)
                {
                    continue;
                }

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

                    if (!creature.NavPoints.ContainsKey(creature.Map))
                    {
                        continue;
                    }

                    if (creature.CurrentNavPoint >= 0)
                    {
                        continue;
                    }

                    if (definition.RoutePatrol)
                    {
                        creature.CurrentNavPoint = 0;
                        continue;
                    }

                    creature.NavPoints.Remove(creature.Map);
                    creature.CurrentNavPoint = -1;
                    creature.NavPathfinding = false;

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
                }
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
