using Server.Commands;
using Server.Items;
using Server.Mobiles;
using Server.PathAlgorithms;
using Server.PathAlgorithms.FastAStar;
using Server.PathAlgorithms.SlowAStar;
using Server.Targeting;
using System;

namespace Server
{
    public sealed class MovementPath
    {
        private static PathAlgorithm m_OverrideAlgorithm;
        private readonly Map m_Map;
        private readonly Point3D m_Start;
        private readonly Point3D m_Goal;
        private readonly Direction[] m_Directions;
        private readonly bool m_AwaitsTeleport;

        public MovementPath(Mobile m, Point3D goal)
            : this(m, goal, m.Map)
        {
        }

        public MovementPath(IPoint3D p, Point3D goal, Map map)
        {
            Point3D start = new Point3D(p);

            m_Map = map;
            m_Start = start;
            m_Goal = goal;

            if (map == null || map == Map.Internal)
                return;

            if (IsSameSpot(start, goal))
                return;

            try
            {
                PathAlgorithm alg = m_OverrideAlgorithm;

                if (alg == null)
                {
                    alg = FastAStarAlgorithm.Instance;
                    //if ( !alg.CheckCondition( m, map, start, goal ) )	// SlowAstar is still broken
                    //	alg = SlowAStarAlgorithm.Instance;		// TODO: Fix SlowAstar
                }

                if (alg != null && alg.CheckCondition(p, map, start, goal))
                    m_Directions = alg.Find(p, map, start, goal);

                //
                // A routed creature can use a creature teleporter as a path
                // hop. A* is local, so the hop is a separate leg: the path
                // ends on the teleporter tile, PathFollower waits there for
                // the teleport, and OnTeleported repaths from the landing.
                //
                if (p is BaseCreature creature && creature.NavPathfinding)
                {
                    Direction[] viaTeleporter =
                        FindTeleporterPath(creature, map, start, goal, m_Directions);

                    if (viaTeleporter != null)
                    {
                        m_Directions = viaTeleporter;
                        m_AwaitsTeleport = true;
                    }
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("Warning: {0}: Pathing error from {1} to {2}", e.GetType().Name, start, goal);
                Diagnostics.ExceptionLogging.LogException(e);
            }
        }

        internal static bool IsSameSpot(Point3D start, Point3D goal)
        {
            return Utility.InRange(start, goal, 1) &&
                   Math.Abs(start.Z - goal.Z) < PathFollower.FloorZRange;
        }

        //
        // A teleporter edge only pays when the landing is nearer to the goal
        // than the tile the creature stands on. The strict check also stops
        // two linked teleporters from choosing each other forever.
        //
        internal static bool TeleportMovesCloser(Point3D start, Point3D destination, Point3D goal)
        {
            long startX = start.X - goal.X;
            long startY = start.Y - goal.Y;
            long destX = destination.X - goal.X;
            long destY = destination.Y - goal.Y;

            return destX * destX + destY * destY < startX * startX + startY * startY;
        }

        internal static int TeleportEstimateSteps(Point3D from, Point3D to)
        {
            return Math.Max(Math.Abs(from.X - to.X), Math.Abs(from.Y - to.Y));
        }

        private static Direction[] FindTeleporterPath(
            Mobile mobile,
            Map map,
            Point3D start,
            Point3D goal,
            Direction[] direct)
        {
            const int searchRange = 38;

            if (direct != null && direct.Length <= 2)
                return null;

            Direction[] bestPath = null;
            int bestCost = direct != null ? direct.Length : int.MaxValue;

            IPooledEnumerable eable = map.GetItemsInRange(start, searchRange);

            try
            {
                foreach (Item item in eable)
                {
                    if (!(item is Teleporter teleporter))
                        continue;

                    Point3D source = teleporter.GetWorldLocation();

                    if (IsSameSpot(start, source))
                        continue;

                    if (!teleporter.TryGetCreaturePathDestination(
                            mobile,
                            map,
                            out Point3D destination))
                    {
                        continue;
                    }

                    if (!TeleportMovesCloser(start, destination, goal))
                        continue;

                    Direction[] toSource =
                        FastAStarAlgorithm.Instance.Find(mobile, map, start, source);

                    if (toSource == null || toSource.Length == 0)
                        continue;

                    int tail;

                    if (IsSameSpot(destination, goal))
                    {
                        tail = 0;
                    }
                    else if (Utility.InRange(destination, goal, searchRange))
                    {
                        Direction[] fromDestination =
                            FastAStarAlgorithm.Instance.Find(mobile, map, destination, goal);

                        if (fromDestination == null || fromDestination.Length == 0)
                            continue;

                        tail = fromDestination.Length;
                    }
                    else
                    {
                        tail = TeleportEstimateSteps(destination, goal);
                    }

                    int cost = toSource.Length + 1 + tail;

                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        bestPath = toSource;
                    }
                }
            }
            finally
            {
                eable.Free();
            }

            return bestPath;
        }

        public static PathAlgorithm OverrideAlgorithm
        {
            get => m_OverrideAlgorithm;
            set => m_OverrideAlgorithm = value;
        }

        public Map Map => m_Map;
        public Point3D Start => m_Start;
        public Point3D Goal => m_Goal;
        public Direction[] Directions => m_Directions;
        public bool Success => m_Directions != null && m_Directions.Length > 0;

        //
        // True when the path ends on a teleporter tile and the next step
        // must wait for the teleport instead of walking off the tile.
        //
        public bool AwaitsTeleport => m_AwaitsTeleport;

        public static void Initialize()
        {
            CommandSystem.Register("Path", AccessLevel.GameMaster, Path_OnCommand);
        }

        public static void Path_OnCommand(CommandEventArgs e)
        {
            e.Mobile.BeginTarget(-1, true, TargetFlags.None, Path_OnTarget);
            e.Mobile.SendMessage("Target a location and a path will be drawn there.");
        }

        public static void Path_OnTarget(Mobile from, object obj)
        {
            IPoint3D p = obj as IPoint3D;

            if (p == null)
                return;

            Spells.SpellHelper.GetSurfaceTop(ref p);

            Path(from, p, FastAStarAlgorithm.Instance, "Fast", 0);
            Path(from, p, SlowAStarAlgorithm.Instance, "Slow", 2);
            m_OverrideAlgorithm = null;
        }

        public static void Pathfind(object state)
        {
            object[] states = (object[])state;
            Mobile from = (Mobile)states[0];
            Direction d = (Direction)states[1];

            try
            {
                from.Direction = d;
                from.NetState.BlockAllPackets = true;
                from.Move(d);
                from.NetState.BlockAllPackets = false;
                from.ProcessDelta();
            }
            catch (Exception e)
            {
                Diagnostics.ExceptionLogging.LogException(e);
            }
        }

        private static void Path(Mobile from, IPoint3D p, PathAlgorithm alg, string name, int zOffset)
        {
            m_OverrideAlgorithm = alg;

            long start = DateTime.UtcNow.Ticks;
            MovementPath path = new MovementPath(from, new Point3D(p));
            long end = DateTime.UtcNow.Ticks;
            double len = Math.Round((end - start) / 10000.0, 2);

            if (!path.Success)
            {
                from.SendMessage("{0} path failed: {1}ms", name, len);
            }
            else
            {
                from.SendMessage("{0} path success: {1}ms", name, len);

                int x = from.X;
                int y = from.Y;
                int z = from.Z;

                for (int i = 0; i < path.Directions.Length; ++i)
                {
                    Movement.Movement.Offset(path.Directions[i], ref x, ref y);

                    new Items.RecallRune().MoveToWorld(new Point3D(x, y, z + zOffset), from.Map);
                }
            }
        }
    }
}
