// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

namespace Server.Multis
{
    /// <summary>
    /// The no-entry window after a collapsed plot is released. It is an
    /// invisible item on Map.Internal, so the world save keeps it: after a
    /// restart the plot region is rebuilt with the time that is left instead
    /// of the plot opening early. See Documentation/Engineering/idoc.md.
    /// </summary>
    public class IdocPlotCooldown : Item
    {
        public const string CooldownName = "IDOC plot cooldown";

        public static List<IdocPlotCooldown> All { get; } = new List<IdocPlotCooldown>();

        private static bool m_ClockStarted;

        private Rectangle2D m_Plot;
        private Map m_Map;
        private DateTime m_Until;
        private IdocPlotRegion m_Region;

        [CommandProperty(AccessLevel.GameMaster)]
        public Rectangle2D Plot => m_Plot;

        /// <summary>
        /// The moment the plot opens for regular placement.
        /// </summary>
        [CommandProperty(AccessLevel.GameMaster)]
        public DateTime Until => m_Until;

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
        public IdocPlotCooldown()
            : base(0x1)
        {
            Visible = false;
            Movable = false;
            Name = CooldownName;
            Weight = 255.0;
        }

        public IdocPlotCooldown(Serial serial)
            : base(serial)
        {
        }

        public static IdocPlotCooldown Create(Map map, Rectangle2D plot, DateTime until)
        {
            IdocPlotCooldown cooldown = new IdocPlotCooldown
            {
                m_Map = map,
                m_Plot = plot,
                m_Until = until
            };

            // On Map.Internal, so the item cannot stand in the way of a house
            // placed on the plot once the window ends.
            cooldown.MoveToWorld(new Point3D(0, 0, 0), Map.Internal);
            cooldown.RegisterRegion();

            All.Add(cooldown);

            EnsureClock();

            return cooldown;
        }

        private static void EnsureClock()
        {
            if (m_ClockStarted)
                return;

            m_ClockStarted = true;

            new CooldownClock().Start();
        }

        private class CooldownClock : Timer
        {
            public CooldownClock()
                : base(TimeSpan.FromMinutes(1.0), TimeSpan.FromMinutes(1.0))
            {
            }

            protected override void OnTick()
            {
                foreach (IdocPlotCooldown cooldown in All.ToArray())
                    cooldown.Tick();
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

            // A house on the plot ends the window: there is nothing left to
            // block, and the region must not block the house it holds.
            if (BaseHouse.FindHouseAt(Center, m_Map, 16) != null)
            {
                Delete();
                return;
            }

            if (DateTime.UtcNow < m_Until)
                return;

            Delete();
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

            if (DateTime.UtcNow >= m_Until)
                return;

            m_Region = new IdocPlotRegion(m_Map, Area(), null, DateTime.MinValue);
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
            writer.Write(m_Until);
        }

        public override void Deserialize(GenericReader reader)
        {
            base.Deserialize(reader);

            reader.ReadInt(); // version

            m_Plot = reader.ReadRect2D();
            m_Map = reader.ReadMap();
            m_Until = reader.ReadDateTime();

            Visible = false;
            Movable = false;

            if (string.IsNullOrEmpty(Name))
                Name = CooldownName;

            if (DateTime.UtcNow >= m_Until)
            {
                Delete();
                return;
            }

            RegisterRegion();

            All.Add(this);
            EnsureClock();
        }
    }
}
