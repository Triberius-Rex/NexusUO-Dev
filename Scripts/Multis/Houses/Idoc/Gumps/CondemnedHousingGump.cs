using System;
using System.Collections.Generic;
using Server.Gumps;
using Server.Items;
using Server.Network;
using Server.Regions;

namespace Server.Multis
{
    /// <summary>
    /// The Condemned Housing Ledger: every house that is in danger of
    /// collapsing, and every collapsed plot whose raffle still sells tickets,
    /// as "&lt;town&gt; near &lt;sextant coords&gt;, &lt;facet&gt;".
    /// The layout follows the OSI window: a title, the red warning, the list
    /// between two rules, and page arrows at the bottom.
    /// </summary>
    public class CondemnedHousingGump : Gump
    {
        private const int Width = 520;
        private const int PerPage = 12;

        private const string Warning = "Warning! Structures near the following locations are in danger of collapsing!";

        private readonly int m_Page;

        private sealed class Row
        {
            public Map Map { get; }
            public Point3D Point { get; }

            public Row(Map map, Point3D point)
            {
                Map = map;
                Point = point;
            }
        }

        public CondemnedHousingGump(Mobile from, int page = 0)
            : base(120, 60)
        {
            List<Row> rows = new List<Row>();

            foreach (BaseHouse house in BaseHouse.AllHouses)
            {
                if (house == null || house.Deleted || house.Map == null || house.Map == Map.Internal)
                    continue;

                if (house.DecayLevel != DecayLevel.IDOC)
                    continue;

                rows.Add(new Row(house.Map, house.Location));
            }

            // A collapsed plot keeps its place on the list while the raffle
            // still sells tickets, so players can walk to it and buy one.
            foreach (IdocPlotLedger ledger in IdocPlotLedger.All)
            {
                if (ledger == null || ledger.Deleted || ledger.Map == null || ledger.Map == Map.Internal)
                    continue;

                if (!ledger.SignupsOpen)
                    continue;

                Rectangle2D plot = ledger.Plot;

                rows.Add(new Row(ledger.Map, new Point3D(plot.X + plot.Width / 2, plot.Y + plot.Height / 2, ledger.Z)));
            }

            rows.Sort(Compare);

            int pages = Math.Max(1, (rows.Count + PerPage - 1) / PerPage);

            m_Page = Math.Clamp(page, 0, pages - 1);

            Closable = true;
            Disposable = true;
            Dragable = true;
            Resizable = false;

            AddPage(0);
            AddBackground(0, 0, Width, 440, 0x13BE);

            AddLabel(Centered("Condemned Housing Ledger"), 25, 0x481, "Condemned Housing Ledger");

            // Plain text: the client has no cliloc for this warning.
            AddLabel(Centered(Warning), 55, 0x25, Warning);

            Rule(100);

            int y = 115;

            if (rows.Count == 0)
            {
                AddLabel(Centered("No structures are in danger of collapsing."), y, 0x0, "No structures are in danger of collapsing.");
            }
            else
            {
                for (int i = m_Page * PerPage; i < rows.Count && i < (m_Page + 1) * PerPage; i++)
                {
                    AddLabel(35, y, 0x0, "o");
                    AddLabel(50, y, 0x0, Describe(rows[i]));

                    y += 22;
                }
            }

            Rule(380);

            if (m_Page > 0)
                AddButton(215, 395, 0x25E3, 0x25E5, 1, GumpButtonType.Reply, 0);

            AddLabel(255, 395, 0x0, $"{m_Page + 1}");

            if (m_Page + 1 < pages)
                AddButton(280, 395, 0x25E4, 0x25E6, 2, GumpButtonType.Reply, 0);
        }

        private void Rule(int y)
        {
            AddLabel(30, y, 0x3E, new string('~', 64));
        }

        private static string Describe(Row row)
        {
            string coords = Sextant.GetCoords(row.Point, row.Map);
            string where = NearestTown(row) ?? row.Map.Name;

            if (string.IsNullOrEmpty(coords))
                return $"{where}, {row.Map.Name}";

            return $"{where} near {coords}, {row.Map.Name}";
        }

        /// <summary>
        /// The town whose ground is closest to the point, or null when the map
        /// has no town region.
        /// </summary>
        private static string NearestTown(Row row)
        {
            string best = null;
            int bestDistance = int.MaxValue;

            foreach (Region region in Region.Regions)
            {
                if (!(region is TownRegion) || region.Map != row.Map || string.IsNullOrEmpty(region.Name))
                    continue;

                int distance = Distance(region, row.Point);

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = region.Name;
                }
            }

            return best;
        }

        private static int Distance(Region region, Point3D p)
        {
            int best = int.MaxValue;

            foreach (Rectangle3D rect in region.Area)
            {
                int dx = p.X < rect.Start.X ? rect.Start.X - p.X : p.X > rect.End.X ? p.X - rect.End.X : 0;
                int dy = p.Y < rect.Start.Y ? rect.Start.Y - p.Y : p.Y > rect.End.Y ? p.Y - rect.End.Y : 0;

                if (dx * dx + dy * dy < best)
                    best = dx * dx + dy * dy;
            }

            return best;
        }

        private static int Compare(Row a, Row b)
        {
            int cmp = a.Map.MapID.CompareTo(b.Map.MapID);

            if (cmp != 0)
                return cmp;

            cmp = a.Point.Y.CompareTo(b.Point.Y);

            return cmp != 0 ? cmp : a.Point.X.CompareTo(b.Point.X);
        }

        private static int Centered(string text)
        {
            return Math.Max(10, Width / 2 - text.Length * 3);
        }

        public override void OnResponse(NetState sender, RelayInfo info)
        {
            Mobile from = sender.Mobile;

            if (from == null)
                return;

            if (info.ButtonID == 1)
                from.SendGump(new CondemnedHousingGump(from, m_Page - 1));
            else if (info.ButtonID == 2)
                from.SendGump(new CondemnedHousingGump(from, m_Page + 1));
        }
    }
}
