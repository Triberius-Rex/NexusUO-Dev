using System;
using Server.Mobiles;
using Server.Regions;

namespace Server.Multis
{
    /// <summary>
    /// A region that holds a collapsed plot while the raffle runs. While the
    /// region has no account, nobody can place a house there. When it names an
    /// account, only that account can place.
    ///
    /// While the barrel fence stands it also keeps pets, summons and familiars
    /// out, and it takes a rider off a mount and puts the mount back outside.
    /// </summary>
    public class IdocPlotRegion : BaseRegion
    {
        private readonly string m_Account;
        private readonly DateTime m_FenceUntil;

        public IdocPlotRegion(Map map, Rectangle3D[] area, string account, DateTime fenceUntil)
            : base("IDOC plot", map, DefaultPriority, area)
        {
            m_Account = account;
            m_FenceUntil = fenceUntil;

            Register();
        }

        public string Account => m_Account;

        /// <summary>
        /// The moment the fence barrels remove themselves. Before it, followers
        /// stay out and a rider is dismounted.
        /// </summary>
        public DateTime FenceUntil => m_FenceUntil;

        public override bool AllowHousing(Mobile from, Point3D p)
        {
            if (m_Account == null)
                return false;

            return from != null && from.Account != null &&
                   Insensitive.Equals(from.Account.Username, m_Account);
        }

        public override bool OnMoveInto(Mobile m, Direction d, Point3D newLocation, Point3D oldLocation)
        {
            if (!base.OnMoveInto(m, d, newLocation, oldLocation))
                return false;

            if (m == null)
                return true;

            if (DateTime.UtcNow >= m_FenceUntil)
                return true;

            // Staff may bring a pet in to look at the plot, but a rider is
            // taken off the mount like anyone else.
            if (m.AccessLevel <= AccessLevel.Player && IsFollower(m))
                return false;

            if (m.Mount != null)
                SendMountOut(m, oldLocation);

            return true;
        }

        /// <summary>
        /// True for a pet, a summon, a familiar, or any other controlled mobile.
        /// </summary>
        private static bool IsFollower(Mobile m)
        {
            return m is BaseCreature creature &&
                   (creature.ControlMaster != null || creature.Controlled || creature.Summoned);
        }

        /// <summary>
        /// How long the rider stays off a mount. It is the block the dismount
        /// special applies to the mobile it knocks down.
        /// </summary>
        private const int DismountSeconds = 10;

        /// <summary>
        /// Takes the rider off, blocks the mount the way the dismount special
        /// does, and puts the mount outside the fence: on the tile the rider
        /// came from, or on the ring of tiles just outside the plot.
        /// </summary>
        private void SendMountOut(Mobile m, Point3D oldLocation)
        {
            IMount mount = m.Mount;

            if (mount == null)
                return;

            BaseMount.Dismount(m, m, BlockMountType.DismountRecovery, TimeSpan.FromSeconds(DismountSeconds), false);

            if (mount is Mobile pet && !pet.Deleted)
                pet.MoveToWorld(MountSpot(oldLocation), m.Map);

            m.SendMessage("The barrels are too tight for a mount. You have been dismounted.");
        }

        /// <summary>
        /// The plot's own rectangle, taken from the region area.
        /// </summary>
        private Rectangle2D PlotBounds
        {
            get
            {
                Rectangle3D[] area = Area;

                if (area == null || area.Length == 0)
                    return new Rectangle2D(0, 0, 0, 0);

                return new Rectangle2D(area[0].Start, area[0].End);
            }
        }

        /// <summary>
        /// A free tile outside the fence for the mount. A rider who steps in
        /// from the plot side has no outside tile behind him, so the mount is
        /// put on the ring just outside the plot instead.
        /// </summary>
        private Point3D MountSpot(Point3D preferred)
        {
            Rectangle2D bounds = PlotBounds;

            if (!bounds.Contains(new Point2D(preferred.X, preferred.Y)))
                return preferred;

            int width = Math.Max(1, bounds.Width);
            int height = Math.Max(1, bounds.Height);

            for (int attempt = 0; attempt < 25; attempt++)
            {
                Point2D p;

                switch (Utility.Random(4))
                {
                    case 0:
                        p = new Point2D(bounds.X + Utility.Random(width), bounds.Y - 1);
                        break;
                    case 1:
                        p = new Point2D(bounds.X + Utility.Random(width), bounds.Y + bounds.Height);
                        break;
                    case 2:
                        p = new Point2D(bounds.X - 1, bounds.Y + Utility.Random(height));
                        break;
                    default:
                        p = new Point2D(bounds.X + bounds.Width, bounds.Y + Utility.Random(height));
                        break;
                }

                if (bounds.Contains(p))
                    continue;

                Point3D spot = new Point3D(p.X, p.Y, Map.GetAverageZ(p.X, p.Y));

                if (Map.CanSpawnMobile(spot))
                    return spot;
            }

            return preferred;
        }

        /// <summary>
        /// Blocks the plot for a fixed time. The window is carried by an
        /// IdocPlotCooldown item on Map.Internal so a restart keeps the time
        /// that is left instead of the plot opening early.
        /// </summary>
        public static void Cooldown(Map map, Rectangle3D[] area, int hours)
        {
            if (map == null || map == Map.Internal || area == null || area.Length == 0)
                return;

            IdocPlotCooldown.Create(
                map,
                new Rectangle2D(area[0].Start, area[0].End),
                DateTime.UtcNow.AddHours(Math.Max(0, hours)));
        }
    }
}
