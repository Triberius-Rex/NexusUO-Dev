using System;
using Server;
using Server.Items;
using Server.Mobiles;

namespace Server.Engines.JsonSpawner
{
    public static class TileValidator
    {
        private const int MaxZVariance = 16;

        private enum SpawnSurface
        {
            Land,
            Water,
            Amphibious
        }

        public static Point3D FindValidSpawnTile(
            Map map,
            Point3D center,
            int radius,
            string templateName)
        {
            if (map == null || map == Map.Internal)
                return center;

            SpawnSurface surface = GetSpawnSurface(templateName);

            for (int i = 0; i < 50; i++)
            {
                int x = center.X + Utility.RandomMinMax(-radius, radius);
                int y = center.Y + Utility.RandomMinMax(-radius, radius);

                bool isWater = IsWaterTile(map, x, y);

                switch (surface)
                {
                    case SpawnSurface.Water:
                        {
                            if (!isWater)
                                continue;

                            int z = ResolveSurfaceZ(map, x, y, center.Z);

                            if (z == int.MinValue)
                                continue;

                            if (!IsSameSurface(center.Z, z))
                                continue;

                            return new Point3D(x, y, z);
                        }

                    case SpawnSurface.Land:
                        {
                            if (isWater)
                                continue;

                            int z = ResolveSurfaceZ(map, x, y, center.Z);

                            if (z == int.MinValue)
                                continue;

                            if (!IsSameSurface(center.Z, z))
                                continue;

                            if (!map.CanSpawnMobile(x, y, z))
                                continue;

                            return new Point3D(x, y, z);
                        }

                    case SpawnSurface.Amphibious:
                        {
                            int z = ResolveSurfaceZ(map, x, y, center.Z);

                            if (z == int.MinValue)
                                continue;

                            if (!IsSameSurface(center.Z, z))
                                continue;

                            return new Point3D(x, y, z);
                        }
                }
            }

            return center;
        }

        private static bool IsSameSurface(int sourceZ, int candidateZ)
        {
            return Math.Abs(candidateZ - sourceZ) <= MaxZVariance;
        }

        private static SpawnSurface GetSpawnSurface(string templateName)
        {
            try
            {
                Type t = ScriptCompiler.FindTypeByName(templateName);

                if (t == null)
                    return SpawnSurface.Land;

                BaseCreature bc =
                    Activator.CreateInstance(t) as BaseCreature;

                if (bc == null)
                    return SpawnSurface.Land;

                // Sea Serpent, Dolphin, Kraken, etc.
                if (bc.CanSwim && bc.CantWalk)
                    return SpawnSurface.Water;

                // Water Elementals and similar creatures
                if (bc.CanSwim)
                    return SpawnSurface.Amphibious;

                return SpawnSurface.Land;
            }
            catch
            {
                return SpawnSurface.Land;
            }
        }

        private static bool IsWaterTile(Map map, int x, int y)
        {
            var land = map.Tiles.GetLandTile(x, y);

            if (IsWaterID(land.ID))
                return true;

            foreach (StaticTile s in map.Tiles.GetStaticTiles(x, y))
            {
                if (IsWaterID(s.ID))
                    return true;
            }

            return false;
        }

        private static bool IsWaterID(int id)
        {
            return
                (id >= 168 && id <= 171) ||
                (id >= 301 && id <= 311) ||
                (id >= 16368 && id <= 16371);
        }

        private static int ResolveSurfaceZ(
            Map map,
            int x,
            int y,
            int fallbackZ)
        {
            if (map.CanSpawnMobile(x, y, fallbackZ))
                return fallbackZ;

            foreach (StaticTile s in map.Tiles.GetStaticTiles(x, y))
            {
                if (map.CanSpawnMobile(x, y, s.Z))
                    return s.Z;
            }

            int landZ = map.GetAverageZ(x, y);

            if (map.CanSpawnMobile(x, y, landZ))
                return landZ;

            return int.MinValue;
        }
    }
}
