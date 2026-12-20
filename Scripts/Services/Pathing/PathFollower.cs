using System;
using CalcMoves = Server.Movement.Movement;

namespace Server
{
    public class PathFollower
    {
        // A Z difference of 16 or more is another floor.
        internal const int FloorZRange = 16;

        // Should we use pathfinding? 'false' for not
        private static readonly bool Enabled = true;
        private static readonly TimeSpan RepathDelay = TimeSpan.FromSeconds(2.0);
        private readonly Mobile m_From;
        private readonly IPoint3D m_Goal;
        private MovementPath m_Path;
        private int m_Index;
        private Point3D m_Next, m_LastGoalLoc;
        private DateTime m_LastPathTime;
        private MoveMethod m_Mover;
        private bool m_WaitingForTeleport;

        public PathFollower(Mobile from, IPoint3D goal)
        {
            m_From = from;
            m_Goal = goal;
        }

        public MoveMethod Mover
        {
            get => m_Mover;
            set => m_Mover = value;
        }

        public IPoint3D Goal => m_Goal;

        internal Point3D NextPoint => m_Next;

        //
        // True while the creature stands on a chosen teleporter tile and
        // waits for the teleport to fire. Routed AI does not skip a waypoint
        // while this is set.
        //
        public bool WaitingForTeleport => m_WaitingForTeleport;

        public MoveResult Move(Direction d)
        {
            if (m_Mover == null)
                return m_From.Move(d) ? MoveResult.Success : MoveResult.Blocked;

            return m_Mover(d);
        }

        public Point3D GetGoalLocation()
        {
            if (m_Goal is Item item)
                return item.GetWorldLocation();

            return new Point3D(m_Goal);
        }

        public void Advance(ref Point3D p, int index)
        {
            if (m_Path != null && m_Path.Success)
            {
                Direction[] dirs = m_Path.Directions;

                if (index >= 0 && index < dirs.Length)
                {
                    int x = p.X, y = p.Y;

                    CalcMoves.Offset(dirs[index], ref x, ref y);

                    p.X = x;
                    p.Y = y;
                }
            }
        }

        public void ForceRepath()
        {
            m_Path = null;
            m_WaitingForTeleport = false;
        }

        public bool CheckPath()
        {
            if (!Enabled)
                return false;

            bool repath = false;

            Point3D goal = GetGoalLocation();

            if (m_Path == null)
                repath = true;
            else if ((!m_Path.Success || goal != m_LastGoalLoc) && m_LastPathTime + RepathDelay <= DateTime.UtcNow)
                repath = true;
            else if (m_Path.Success && Check(m_From.Location, m_LastGoalLoc, 0))
                repath = true;

            if (!repath)
                return false;

            m_LastPathTime = DateTime.UtcNow;
            m_LastGoalLoc = goal;

            m_Path = new MovementPath(m_From, goal);

            m_WaitingForTeleport = false;
            m_Index = 0;
            m_Next = m_From.Location;

            Advance(ref m_Next, m_Index);

            return true;
        }

        internal static bool Reached(Point3D loc, Point3D goal, int range)
        {
            if (!Utility.InRange(loc, goal, range))
                return false;

            if (range <= 1 && Math.Abs(loc.Z - goal.Z) >= FloorZRange)
                return false;

            return true;
        }

        //
        // Some callers pass a fresh Point3D every tick. A same-coordinate
        // struct goal must keep the active path instead of repathing.
        //
        internal static bool SameGoal(IPoint3D current, IPoint3D next)
        {
            if (ReferenceEquals(current, next))
                return true;

            return current is Point3D currentPoint &&
                   next is Point3D nextPoint &&
                   currentPoint == nextPoint;
        }

        internal static bool IsSameTileOtherFloor(Point3D from, Point3D goal)
        {
            return from.X == goal.X &&
                   from.Y == goal.Y &&
                   Math.Abs(from.Z - goal.Z) >= FloorZRange;
        }

        internal static bool KeepsPathAcrossZ(int fromZ, int nextZ)
        {
            return Math.Abs(fromZ - nextZ) < FloorZRange;
        }

        public bool Check(Point3D loc, Point3D goal, int range)
        {
            return Reached(loc, goal, range);
        }

        public bool Follow(bool run, int range)
        {
            Point3D goal = GetGoalLocation();
            Direction d;

            if (Check(m_From.Location, goal, range))
                return true;

            bool repathed = CheckPath();

            if (Enabled && m_Path.Success && m_Path.AwaitsTeleport &&
                m_Index >= m_Path.Directions.Length)
            {
                m_WaitingForTeleport = true;
                return false;
            }

            m_WaitingForTeleport = false;

            bool sameTileOtherFloor = IsSameTileOtherFloor(m_From.Location, goal);

            if (!Enabled || !m_Path.Success)
            {
                if (sameTileOtherFloor)
                    return false;

                d = m_From.GetDirectionTo(goal);

                if (run)
                    d |= Direction.Running;

                m_From.SetDirection(d);
                Move(d);

                return Check(m_From.Location, goal, range);
            }

            d = m_From.GetDirectionTo(m_Next);

            if (run)
                d |= Direction.Running;

            m_From.SetDirection(d);

            MoveResult res = Move(d);

            if (res == MoveResult.Blocked)
            {
                if (repathed)
                    return false;

                m_Path = null;
                CheckPath();

                if (!m_Path.Success)
                {
                    if (sameTileOtherFloor)
                        return false;

                    d = m_From.GetDirectionTo(goal);

                    if (run)
                        d |= Direction.Running;

                    m_From.SetDirection(d);
                    Move(d);

                    return Check(m_From.Location, goal, range);
                }

                d = m_From.GetDirectionTo(m_Next);

                if (run)
                    d |= Direction.Running;

                m_From.SetDirection(d);

                res = Move(d);

                if (res == MoveResult.Blocked)
                    return false;
            }

                            if (m_From.X == m_Next.X && m_From.Y == m_Next.Y)
                {
                    //
                    // A stair or ramp step changes Z on the way to the next
                    // tile. A jump of 16 or more is a floor change (a teleport)
                    // and still drops the path.
                    //
                    if (KeepsPathAcrossZ(m_From.Z, m_Next.Z))
                    {
                        ++m_Index;
                        Advance(ref m_Next, m_Index);
                        m_Next.Z = m_From.Z;

                        if (m_Path.AwaitsTeleport &&
                            m_Index >= m_Path.Directions.Length)
                        {
                            m_WaitingForTeleport = true;
                        }
                    }
                    else
                    {
                        m_Path = null;
                    }
                }

            return Check(m_From.Location, goal, range);
        }
    }
}
