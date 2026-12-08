namespace Server.Engines.EchoOfMondain
{
    //
    // The encounter's arenas are twelve identical circular stone chambers in the
    // void south-east of the maps, one per group. This is the first of them, read
    // off the shard's map at (6502, 3107) with its floor at z = -20, confirmed by
    // a player readout of "6498 3102 -20" inside it.
    //
    // Only instance 0 is wired up: the offsets of the other eleven arenas are not
    // recorded yet, so the encounter always uses this one.
    //
    public static class MondainArenaLayout
    {
        public static readonly Map Facet = Map.Trammel;
        public static readonly Point3D FirstArenaCenter = new Point3D(6502, 3107, -20);

        public const int ArenaSize = 31;
        public const int HoldingDepth = 6;

        public static Rectangle2D BoundsFor(Point3D center)
        {
            return new Rectangle2D(
                center.X - ((ArenaSize - 1) / 2),
                center.Y - (ArenaSize - 1) - HoldingDepth,
                ArenaSize,
                ArenaSize + HoldingDepth);
        }
    }
}