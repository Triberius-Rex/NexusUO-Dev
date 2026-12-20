// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using Server;
using Server.Crucible.Frameworks.Prototyping;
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

            if (TryCachedTile(map, surface, center, radius, out Point3D cached))
                return cached;

            for (int i = 0; i < 50; i++)
            {
                int x = center.X + Utility.RandomMinMax(-radius, radius);
                int y = center.Y + Utility.RandomMinMax(-radius, radius);

                if (TrySurfaceTile(map, surface, center, x, y, out Point3D candidate))
                {
                    MarkPosition(map, surface, candidate);

                    return candidate;
                }
            }

            //
            // 50 random draws miss a small pond or a thin shoreline, and the
            // old answer when they did was the node's own point - so a node
            // whose whole population failed validation piled every creature
            // on one tile. Walk outward before giving up, so the radius is
            // respected either way.
            //
            if (TryScanSurface(map, surface, center, radius, out Point3D scanned))
            {
                MarkPosition(map, surface, scanned);

                return scanned;
            }

            SpawnTrace.Write(
                $"[JsonSpawner] No {surface} tile within {radius} of {center} on " +
                $"{map.Name} for '{templateName}'; using the node point.");

            return center;
        }

        //
        // One candidate. Water is validated by its own rules on purpose: a
        // water land tile is Impassable, so CanSpawnMobile (CanFit with
        // requireSurface) is false on every water tile, and a water creature
        // checked that way could never leave its node.
        //
        private static bool TrySurfaceTile(
            Map map,
            SpawnSurface surface,
            Point3D center,
            int x,
            int y,
            out Point3D location)
        {
            location = Point3D.Zero;

            bool isWater = IsWaterTile(map, x, y);

            if (surface == SpawnSurface.Water && !isWater)
                return false;

            if (surface == SpawnSurface.Land && isWater)
                return false;

            if (isWater)
            {
                //
                // Water and amphibious creatures on a water tile: the tile's
                // own average height is the surface to stand on.
                //
                int waterZ = map.GetAverageZ(x, y);

                if (!IsSameSurface(center.Z, waterZ))
                    return false;

                location = new Point3D(x, y, waterZ);

                return true;
            }

            int z = ResolveSurfaceZ(map, x, y, center.Z);

            if (z == int.MinValue)
                return false;

            if (!IsSameSurface(center.Z, z))
                return false;

            if (!map.CanSpawnMobile(x, y, z))
                return false;

            location = new Point3D(x, y, z);

            return true;
        }

        private const int ScanTileLimit = 4096;

        private const int ScanRingCandidates = 4;

        //
        // Deterministic rings, but the tile is picked at random out of the
        // valid ones on the first ring that has any: a fixed answer would
        // move the clump from the node point to one scanned tile.
        //
        private static bool TryScanSurface(
            Map map,
            SpawnSurface surface,
            Point3D center,
            int radius,
            out Point3D location)
        {
            location = Point3D.Zero;

            Point3D[] ring = new Point3D[ScanRingCandidates];

            int checkedTiles = 0;

            for (int r = 1; r <= radius; r++)
            {
                int found = 0;

                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                            continue;

                        if (++checkedTiles > ScanTileLimit)
                            return false;

                        if (!TrySurfaceTile(
                                map,
                                surface,
                                center,
                                center.X + dx,
                                center.Y + dy,
                                out Point3D candidate))
                        {
                            continue;
                        }

                        ring[found++] = candidate;

                        if (found == ScanRingCandidates)
                            break;
                    }

                    if (found == ScanRingCandidates)
                        break;
                }

                if (found > 0)
                {
                    location = ring[Utility.Random(found)];

                    return true;
                }
            }

            return false;
        }

        //
        // Items do not need a mobile-sized footprint: a tile that fits
        // the item's own height on the surface is enough.
        //
        // The centre is the fallback, not the first answer. Returning it
        // as soon as the middle tile fit - which it almost always does -
        // put every item on the node's own point and left Radius with no
        // effect on items at all.
        //
        public static Point3D FindValidItemTile(
            Map map,
            Point3D center,
            int radius,
            Item item)
        {
            if (map == null || map == Map.Internal || item == null)
                return center;

            int height = Math.Max(1, item.ItemData.CalcHeight);

            for (int i = 0; i < 50; i++)
            {
                int x = center.X + Utility.RandomMinMax(-radius, radius);
                int y = center.Y + Utility.RandomMinMax(-radius, radius);

                int z = ResolveSurfaceZ(map, x, y, center.Z);

                if (z == int.MinValue)
                    continue;

                if (!IsSameSurface(center.Z, z))
                    continue;

                if (!map.CanFit(x, y, z, height, false, false))
                    continue;

                return new Point3D(x, y, z);
            }

            return center;
        }

        //
        // Resolve the walkable surface height of a single tile.
        //
        // The preferred height wins when something can stand there;
        // otherwise the first walkable static or the terrain height
        // is used, so a node is never placed below the surface.
        //
        public static int ResolveSurfaceHeight(
            Map map,
            int x,
            int y,
            int preferredZ)
        {
            if (map == null || map == Map.Internal)
                return preferredZ;

            int resolved = ResolveSurfaceZ(map, x, y, preferredZ);

            if (resolved != int.MinValue)
                return resolved;

            return map.GetAverageZ(x, y);
        }

        private static bool IsSameSurface(int sourceZ, int candidateZ)
        {
            return Math.Abs(candidateZ - sourceZ) <= MaxZVariance;
        }

        //
        // Surface is a property of the template, not of the attempt: the
        // answer cannot change between two spawns of the same name, and a
        // node refills that name for years. Caching also means the probe
        // below runs once per template per boot instead of once per spawn.
        //
        private static readonly Dictionary<string, SpawnSurface> SurfaceCache =
            new Dictionary<string, SpawnSurface>(StringComparer.OrdinalIgnoreCase);

        public static void ClearSurfaceCache()
        {
            SurfaceCache.Clear();
            PositionCache.Clear();
        }

        //
        // Positions that have already answered the questions
        // TrySurfaceTile asks: right surface, same height band, spawnable.
        //
        // A sector is Map.SectorSize squared tiles (16x16 = 256), so two
        // sets of 256 bits cover land and water per sector. This is the
        // part the surface cache cannot answer: it remembers what a
        // template *is*, not where it worked.
        //
        // A stored position is a candidate, never an answer: TrySurfaceTile
        // re-checks it before it is used, which is also how a house built
        // over an old spawn point invalidates itself - the check fails, the
        // bit is cleared, and the node falls back to a random draw.
        //
        private const int SectorTileBits = Map.SectorSize * Map.SectorSize;

        private const int PositionCacheSectorLimit = 50000;

        private static readonly Dictionary<(int Map, int X, int Y), bool[]> PositionCache =
            new Dictionary<(int, int, int), bool[]>();

        private static (int Map, int X, int Y) SectorKey(Map map, int x, int y)
        {
            return (
                map.MapID,
                x >> Map.SectorShift,
                y >> Map.SectorShift);
        }

        private static bool TryCachedTile(
            Map map,
            SpawnSurface surface,
            Point3D center,
            int radius,
            out Point3D location)
        {
            location = Point3D.Zero;

            if (radius < 1 ||
                !PositionCache.TryGetValue(
                    SectorKey(map, center.X, center.Y),
                    out bool[] bits) ||
                bits == null)
            {
                return false;
            }

            int offset = surface == SpawnSurface.Water ? SectorTileBits : 0;
            int originX = (center.X >> Map.SectorShift) << Map.SectorShift;
            int originY = (center.Y >> Map.SectorShift) << Map.SectorShift;

            int found = 0;
            int pick = -1;

            for (int bit = 0; bit < SectorTileBits; bit++)
            {
                if (!bits[offset + bit])
                    continue;

                int x = originX + (bit % Map.SectorSize);
                int y = originY + (bit / Map.SectorSize);

                if (Math.Abs(x - center.X) > radius ||
                    Math.Abs(y - center.Y) > radius)
                {
                    continue;
                }

                found++;

                //
                // Reservoir sampling: one pass, one visited candidate,
                // uniform without building a list per spawn.
                //
                if (Utility.Random(found) == 0)
                {
                    pick = bit;
                }
            }

            if (pick < 0)
            {
                return false;
            }

            int px = originX + (pick % Map.SectorSize);
            int py = originY + (pick / Map.SectorSize);

            if (TrySurfaceTile(map, surface, center, px, py, out Point3D validated))
            {
                location = validated;

                return true;
            }

            bits[offset + pick] = false;

            return false;
        }

        private static void MarkPosition(
            Map map,
            SpawnSurface surface,
            Point3D location)
        {
            var key = SectorKey(map, location.X, location.Y);

            if (!PositionCache.TryGetValue(key, out bool[] bits) || bits == null)
            {
                if (PositionCache.Count >= PositionCacheSectorLimit)
                {
                    PositionCache.Clear();
                }

                bits = new bool[SectorTileBits * 2];

                PositionCache[key] = bits;
            }

            int bit =
                (location.X & (Map.SectorSize - 1)) +
                ((location.Y & (Map.SectorSize - 1)) * Map.SectorSize);

            int offset = surface == SpawnSurface.Water ? SectorTileBits : 0;

            bits[offset + bit] = true;
        }

        private static SpawnSurface GetSpawnSurface(string templateName)
        {
            if (String.IsNullOrWhiteSpace(templateName))
                return SpawnSurface.Land;

            if (SurfaceCache.TryGetValue(templateName, out SpawnSurface cached))
                return cached;

            SpawnSurface surface = ProbeSpawnSurface(templateName, out bool resolved);

            //
            // Only a name that resolved is cached. An unknown template stays
            // unresolved until its definition or class exists, and caching
            // "land" for it would outlive the fix.
            //
            if (resolved)
                SurfaceCache[templateName] = surface;

            return surface;
        }

        //
        // CanSwim and CantWalk are instance properties, so answering the
        // question means building one creature. That creature is real: the
        // Mobile constructor calls World.AddMobile and DefaultMobileInit
        // parks it at Map.Internal, 0,0,0. Left alive it stays in the world
        // forever, unowned and unplaced - one per spawn attempt, which is
        // the unattached population the audit reports.
        //
        private static SpawnSurface ProbeSpawnSurface(
            string templateName,
            out bool resolved)
        {
            resolved = false;

            object probe = null;

            try
            {
                //
                // A definition's base type decides its surface, so a
                // water definition is placed on water like its ancestor.
                //
                if (DefinitionSpawner.TryCreateDefinitionEntity(
                        templateName,
                        out probe,
                        out _))
                {
                    resolved = probe != null;

                    return SurfaceOf(probe);
                }

                Type t = ScriptCompiler.FindTypeByName(templateName);

                if (t == null)
                    return SpawnSurface.Land;

                resolved = true;

                probe = Activator.CreateInstance(t);

                return SurfaceOf(probe);
            }
            catch
            {
                return SpawnSurface.Land;
            }
            finally
            {
                //
                // In the world the moment it is constructed, so it has to
                // be taken out again whatever happened above.
                //
                if (probe is Mobile mobile)
                    mobile.Delete();
                else if (probe is Item item)
                    item.Delete();
            }
        }

        private static SpawnSurface SurfaceOf(object entity)
        {
            BaseCreature creature = entity as BaseCreature;

            if (creature == null)
                return SpawnSurface.Land;

            // Sea Serpent, Dolphin, Kraken, etc.
            if (creature.CanSwim && creature.CantWalk)
                return SpawnSurface.Water;

            // Water Elementals and similar creatures
            if (creature.CanSwim)
                return SpawnSurface.Amphibious;

            return SpawnSurface.Land;
        }

        //
        // TileData is the authority here, not a range of ids: a water tile
        // carries TileFlag.Wet, which is the same flag Map.CanFit reads when
        // it decides whether a swimming creature may stand there. The id
        // ranges this replaced missed most deep water.
        //
        private static bool IsWaterTile(Map map, int x, int y)
        {
            LandTile land = map.Tiles.GetLandTile(x, y);

            if ((TileData.LandTable[land.ID & TileData.MaxLandValue].Flags & TileFlag.Wet) != 0)
                return true;

            foreach (StaticTile s in map.Tiles.GetStaticTiles(x, y))
            {
                if ((TileData.ItemTable[s.ID & TileData.MaxItemValue].Flags & TileFlag.Wet) != 0)
                    return true;
            }

            return false;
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
