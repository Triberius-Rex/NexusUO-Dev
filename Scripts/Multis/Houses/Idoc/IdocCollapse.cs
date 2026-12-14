using System;
using System.Collections.Generic;
using Server.Items;
using Server.Mobiles;

namespace Server.Multis
{
    /// <summary>
    /// Runs when a condemned house collapses. Removes the item kinds listed in
    /// Config/Idoc.cfg, packs the rest into barrels, raises the barrel fence and
    /// opens the plot raffle.
    /// </summary>
    public static class IdocCollapse
    {
        public static void Collapse(BaseHouse house, Rectangle3D[] recs, Map map)
        {
            if (house == null || map == null || recs == null || recs.Length == 0)
                return;

            List<Rectangle2D> areas = new List<Rectangle2D>(recs.Length);
            List<Item> packed = new List<Item>();
            Rectangle2D bounds = new Rectangle2D(recs[0].Start, recs[0].End);

            for (int i = 0; i < recs.Length; i++)
            {
                Rectangle2D area = new Rectangle2D(recs[i].Start, recs[i].End);

                // The one-tile step strips of a house are not part of the box,
                // so the plot size in the ledger stays the size of the house,
                // but they are fenced with the rest of the floor.
                if (i > 0 && area.Width > 1 && area.Height > 1)
                    bounds = Union(bounds, area);

                areas.Add(area);

                CollectItems(area, map, packed);
                RemoveAttendants(area, map);
            }

            // The house floor, so an irregular house is fenced along its own
            // outline instead of along a box drawn around it. A tile on the
            // outline takes a fence barrel; the rest is open for the loot
            // barrels and the ledger.
            HashSet<Point2D> plot = PlotTiles(areas);
            List<Point2D> fence = new List<Point2D>();
            List<Point2D> inner = new List<Point2D>();

            foreach (Point2D tile in plot)
            {
                if (OnOutline(plot, tile))
                    fence.Add(tile);
                else
                    inner.Add(tile);
            }

            Point2D center = LedgerTile(inner, bounds);

            PlaceBarrels(inner, center, map, packed);
            PlaceFence(fence, map);

            string previous = house.Sign != null ? house.Sign.GetName() : "a house";
            IdocPlotLedger ledger = IdocPlotLedger.Create(map, bounds, $"{previous} ({bounds.Width} x {bounds.Height})");

            // The middle of a box drawn around an irregular house can fall in
            // the grass outside the fence, so the ledger moves to the free plot
            // tile nearest that middle.
            if (inner.Count > 0)
                ledger.MoveToWorld(new Point3D(center.X, center.Y, map.GetAverageZ(center.X, center.Y)), map);
        }

        private static void CollectItems(Rectangle2D area, Map map, List<Item> packed)
        {
            List<Item> found = new List<Item>();
            IPooledEnumerable<Item> eable = map.GetItemsInBounds(area);

            foreach (Item item in eable)
            {
                if (item != null && !item.Deleted && item.RootParent == null)
                    found.Add(item);
            }

            eable.Free();

            foreach (Item item in found)
            {
                if (item.Deleted)
                    continue;

                // The house structure goes with the house. The sign, addons and
                // doors are not packed into barrels.
                if (item is BaseHouse || item is HouseSign || item is BaseAddon ||
                    item is BaseDoor || item is HouseTeleporter || item is IdocBarrel ||
                    item is IdocFenceBarrel || item is IdocPlotLedger ||
                    item is IdocPlotLock)
                    continue;

                if (IdocSettings.ShouldDelete(item))
                {
                    item.Delete();
                    continue;
                }

                packed.Add(item);
            }
        }

        private static void RemoveAttendants(Rectangle2D area, Map map)
        {
            if (!IdocSettings.DeleteLinkedAttendants)
                return;

            List<Mobile> found = new List<Mobile>();
            IPooledEnumerable<Mobile> eable = map.GetMobilesInBounds(area);

            foreach (Mobile m in eable)
            {
                if (m is PersonalAttendant)
                    found.Add(m);
            }

            eable.Free();

            foreach (Mobile m in found)
                m.Delete();
        }

        /// <summary>
        /// The number of items a barrel may hold. It is the client's limit for
        /// a container, not the shard's.
        /// </summary>
        private const int ItemsPerBarrel = 125;

        private static void PlaceBarrels(List<Point2D> inner, Point2D center, Map map, List<Item> packed)
        {
            if (packed.Count == 0)
                return;

            // A container counts as itself plus everything it holds, so a chest
            // of 125 items takes 126 places. It keeps the barrel it lands in and
            // gives random items up to the barrels after it.
            int slots = 0;

            foreach (Item item in packed)
                slots += Slots(item);

            int barrels = Math.Max(1, (slots + ItemsPerBarrel - 1) / ItemsPerBarrel);
            List<Point3D> spots = Spots(inner, center, map, barrels);
            List<IdocBarrel> list = new List<IdocBarrel>();

            // A plot too small for one free tile per barrel reuses tiles, so the
            // count matches and no barrel goes over its 125 items.
            while (spots.Count < barrels)
                spots.Add(spots[Utility.Random(spots.Count)]);

            foreach (Point3D spot in spots)
                list.Add(NewBarrel(spot, map));

            int index = 0;
            int used = 0;
            Queue<Item> spill = new Queue<Item>();

            foreach (Item item in packed)
            {
                if (item == null || item.Deleted)
                    continue;

                Place(item, list, spots, map, ref index, ref used, spill);
            }

            // Items that a container gave up go into the barrels that still
            // have room, in the order they were taken out.
            while (spill.Count > 0)
            {
                Item item = spill.Dequeue();

                if (item == null || item.Deleted)
                    continue;

                Place(item, list, spots, map, ref index, ref used, spill);
            }
        }

        private static IdocBarrel NewBarrel(Point3D spot, Map map)
        {
            IdocBarrel barrel = new IdocBarrel();
            barrel.MoveToWorld(spot, map);

            return barrel;
        }

        /// <summary>
        /// How many of the 125 places an item takes: one for itself, and one for
        /// each item it holds, at any depth.
        /// </summary>
        private static int Slots(Item item)
        {
            if (item == null || item.Deleted)
                return 0;

            return 1 + item.TotalItems;
        }

        private static void Place(Item item, List<IdocBarrel> barrels, List<Point3D> spots, Map map,
            ref int index, ref int used, Queue<Item> spill)
        {
            int slots = Slots(item);

            if (used > 0 && used + slots > ItemsPerBarrel)
                Next(barrels, spots, map, ref index, ref used);

            barrels[index].DropItem(item);
            used += slots;

            // A container that does not fit on its own stays in the barrel and
            // gives random items up, one at a time, until the barrel is back at
            // 125 places. Those items go to the barrels after this one.
            while (used > ItemsPerBarrel && item is Container container && container.Items.Count > 0)
            {
                Item pulled = container.Items[Utility.Random(container.Items.Count)];

                container.RemoveItem(pulled);

                used -= Slots(pulled);
                spill.Enqueue(pulled);
            }
        }

        private static void Next(List<IdocBarrel> barrels, List<Point3D> spots, Map map,
            ref int index, ref int used)
        {
            used = 0;

            if (index + 1 < barrels.Count)
            {
                index++;
                return;
            }

            // The spill needed more barrels than the estimate, which a container
            // that gives items to several barrels can cause. Reuse a tile.
            index = barrels.Count;
            barrels.Add(NewBarrel(spots[Utility.Random(spots.Count)], map));
        }

        /// <summary>
        /// One barrel per outline tile, so no gap lets a player step through.
        /// The wood barrel graphic is impassable, which makes the line a wall.
        /// The line follows the house floor, so a house with a wing gets a fence
        /// with a wing.
        /// </summary>
        private static void PlaceFence(List<Point2D> tiles, Map map)
        {
            HashSet<Point2D> placed = new HashSet<Point2D>();

            foreach (Point2D tile in tiles)
                Fence(tile.X, tile.Y, map, placed);
        }

        /// <summary>
        /// Every floor tile of the house, taken from the area rectangles the
        /// house region uses.
        /// </summary>
        private static HashSet<Point2D> PlotTiles(List<Rectangle2D> areas)
        {
            HashSet<Point2D> tiles = new HashSet<Point2D>();

            foreach (Rectangle2D area in areas)
            {
                for (int y = area.Y; y < area.Y + area.Height; y++)
                {
                    for (int x = area.X; x < area.X + area.Width; x++)
                        tiles.Add(new Point2D(x, y));
                }
            }

            return tiles;
        }

        /// <summary>
        /// True for a floor tile with a neighbour that is not floor, that is, a
        /// tile on the edge of the house.
        /// </summary>
        private static bool OnOutline(HashSet<Point2D> plot, Point2D tile)
        {
            return !plot.Contains(new Point2D(tile.X - 1, tile.Y)) ||
                   !plot.Contains(new Point2D(tile.X + 1, tile.Y)) ||
                   !plot.Contains(new Point2D(tile.X, tile.Y - 1)) ||
                   !plot.Contains(new Point2D(tile.X, tile.Y + 1));
        }

        private static Rectangle2D Union(Rectangle2D a, Rectangle2D b)
        {
            int x = Math.Min(a.X, b.X);
            int y = Math.Min(a.Y, b.Y);
            int right = Math.Max(a.X + a.Width, b.X + b.Width);
            int bottom = Math.Max(a.Y + a.Height, b.Y + b.Height);

            return new Rectangle2D(x, y, right - x, bottom - y);
        }

        /// <summary>
        /// The free floor tile nearest the middle of the plot box. A rectangle
        /// house gets its middle tile; an irregular one gets the nearest tile to
        /// it that the fence does not use.
        /// </summary>
        private static Point2D LedgerTile(List<Point2D> inner, Rectangle2D bounds)
        {
            int x = bounds.X + bounds.Width / 2;
            int y = bounds.Y + bounds.Height / 2;

            if (inner.Count == 0)
                return new Point2D(x, y);

            Point2D best = inner[0];
            int bestDistance = int.MaxValue;

            foreach (Point2D tile in inner)
            {
                int dx = tile.X - x;
                int dy = tile.Y - y;
                int distance = dx * dx + dy * dy;

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = tile;
                }
            }

            return best;
        }

        private static void Fence(int x, int y, Map map, HashSet<Point2D> placed)
        {
            if (!placed.Add(new Point2D(x, y)))
                return;

            IdocFenceBarrel barrel = new IdocFenceBarrel();
            barrel.MoveToWorld(new Point3D(x, y, map.GetAverageZ(x, y)), map);
            barrel.StartLife();
        }

        private static List<Point3D> Spots(List<Point2D> inner, Point2D center, Map map, int count)
        {
            List<Point3D> list = new List<Point3D>();
            HashSet<Point2D> used = new HashSet<Point2D>();

            if (inner.Count == 0)
            {
                list.Add(new Point3D(center.X, center.Y, map.GetAverageZ(center.X, center.Y)));
                return list;
            }

            // Random floor tiles inside the fence, never the ledger's own tile.
            for (int attempt = 0; attempt < count * 50 && list.Count < count; attempt++)
            {
                Point2D tile = inner[Utility.Random(inner.Count)];

                if (tile == center || !used.Add(tile))
                    continue;

                list.Add(new Point3D(tile.X, tile.Y, map.GetAverageZ(tile.X, tile.Y)));
            }

            // A plot too small for that many free tiles takes the rest of the
            // floor, so no barrel is lost.
            foreach (Point2D tile in inner)
            {
                if (list.Count >= count)
                    break;

                if (tile == center || !used.Add(tile))
                    continue;

                list.Add(new Point3D(tile.X, tile.Y, map.GetAverageZ(tile.X, tile.Y)));
            }

            if (list.Count == 0)
                list.Add(new Point3D(center.X, center.Y, map.GetAverageZ(center.X, center.Y)));

            return list;
        }
    }
}
