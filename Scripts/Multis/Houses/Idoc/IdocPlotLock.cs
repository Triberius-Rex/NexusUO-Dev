using System;
using System.Collections.Generic;

namespace Server.Multis
{
    /// <summary>
    /// The claim a raffle winner holds after the Plot Broker's Ledger removes
    /// itself. It is an invisible item, so the world save keeps it: its region
    /// lets only the winner's account place on the plot until <see cref="Until"/>,
    /// and then it blocks the plot for `Idoc.Raffle.NoEntryHours` and deletes
    /// itself. See Documentation/Engineering/idoc.md.
    /// </summary>
    public class IdocPlotLock : Item
    {
        public static List<IdocPlotLock> All { get; } = new List<IdocPlotLock>();

        private static bool m_ClockStarted;

        private Rectangle2D m_Plot;
        private Map m_Map;
        private string m_Account;
        private DateTime m_Until;
        private int m_Number;

        private IdocPlotRegion m_Region;

        [CommandProperty(AccessLevel.GameMaster)]
        public Rectangle2D Plot => m_Plot;

        /// <summary>
        /// The one account that may place on the plot.
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public string Account => m_Account;

        /// <summary>
        /// The moment the claim ends. It is three days from the draw, not from
        /// the claim, so a late claim gets the time that is left.
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public DateTime Until => m_Until;

        [CommandProperty(AccessLevel.GameMaster)]
        public int Number => m_Number;

        private Point3D Center
        {
            get
            {
                int x = m_Plot.X + m_Plot.Width / 2;
                int y = m_Plot.Y + m_Plot.Height / 2;

                return new Point3D(x, y, m_Map == null ? 0 : m_Map.GetAverageZ(x, y));
            }
        }

        [Constructable]
        public IdocPlotLock()
            : base(0x1)
        {
            Visible = false;
            Movable = false;
            Name = LockName;
            Weight = 255.0;
        }

        public const string LockName = "IDOC plot claim";

        public IdocPlotLock(Serial serial)
            : base(serial)
        {
        }

        public static IdocPlotLock Create(Map map, Rectangle2D plot, int number, string account, DateTime until)
        {
            IdocPlotLock hold = new IdocPlotLock
            {
                m_Map = map,
                m_Plot = plot,
                m_Number = number,
                m_Account = account,
                m_Until = until
            };

            // On Map.Internal, so the item cannot stand in the way of the
            // winner's house the way an item on the plot could.
            hold.MoveToWorld(new Point3D(0, 0, 0), Map.Internal);
            hold.RegisterRegion();

            All.Add(hold);

            EnsureClock();

            return hold;
        }

        private static void EnsureClock()
        {
            if (m_ClockStarted)
                return;

            m_ClockStarted = true;

            new LockClock().Start();
        }

        private class LockClock : Timer
        {
            public LockClock()
                : base(TimeSpan.FromMinutes(1.0), TimeSpan.FromMinutes(1.0))
            {
            }

            protected override void OnTick()
            {
                foreach (IdocPlotLock hold in All.ToArray())
                    hold.Tick();
            }
        }

        public void Tick()
        {
            if (Deleted)
                return;

            if (m_Map == null || m_Map == Map.Internal)
            {
                Delete();
                return;
            }

            // A house on the plot ends the claim: there is nothing left to hold,
            // and the plot must not block its own house.
            if (BaseHouse.FindHouseAt(Center, m_Map, 16) != null)
            {
                Delete();
                return;
            }

            if (DateTime.UtcNow < m_Until)
                return;

            string account = m_Account;
            int number = m_Number;
            int hours = IdocSettings.NoEntryHours;

            IdocPlotRegion.Cooldown(m_Map, Area(), hours);
            Delete();

            // The lock is gone, so the winner learns the window closed here.
            IdocPlotLedger.Notify(
                account,
                $"The claim time for plot #{number} has ended. The plot stays closed for {hours} hour(s), then it opens for anyone to place.");
        }

        private Rectangle3D[] Area()
        {
            return new[]
            {
                new Rectangle3D(
                    new Point3D(m_Plot.X, m_Plot.Y, sbyte.MinValue),
                    new Point3D(m_Plot.X + m_Plot.Width - 1, m_Plot.Y + m_Plot.Height - 1, sbyte.MaxValue))
            };
        }

        private void RegisterRegion()
        {
            UnregisterRegion();

            if (m_Map == null || m_Map == Map.Internal)
                return;

            m_Region = new IdocPlotRegion(m_Map, Area(), m_Account, DateTime.MinValue);
        }

        private void UnregisterRegion()
        {
            if (m_Region != null)
                m_Region.Unregister();

            m_Region = null;
        }

        public override void OnAfterDelete()
        {
            base.OnAfterDelete();

            All.Remove(this);
            UnregisterRegion();
        }

        public override void Serialize(GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(0); // version

            writer.Write(m_Plot);
            writer.Write(m_Map);
            writer.Write(m_Account);
            writer.Write(m_Until);
            writer.Write(m_Number);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            reader.ReadInt(); // version

            m_Plot = reader.ReadRect2D();
            m_Map = reader.ReadMap();
            m_Account = reader.ReadString();
            m_Until = reader.ReadDateTime();
            m_Number = reader.ReadInt();

            Visible = false;
            Movable = false;

            if (string.IsNullOrEmpty(Name))
                Name = LockName;

            RegisterRegion();

            All.Add(this);
            EnsureClock();
        }
    }
}
