// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

#region References
using System;
using System.IO;
#endregion

namespace Server.Crucible.Frameworks.Spawn.Web
{
    //
    // GDI+ free map render for the spawn editor.
    //
    // One pixel per world tile: the shard's own land grid gives the
    // colour (water by tile flag, everything else by terrain family)
    // and the height for relief shading; static items darken their
    // tile so towns, roads and dungeon entrances stay readable.
    //
    public static class TerrainMapRenderer
    {
        private static readonly int[] s_LandColors = new int[TileData.MaxLandValue + 1];

        static TerrainMapRenderer()
        {
            for (int i = 0; i < s_LandColors.Length; i++)
            {
                s_LandColors[i] = -1;
            }
        }

        //
        // Writes the PNG for a facet to cachePath and returns it, or
        // null when the map data is unavailable.
        //
        public static string RenderPng(string mapName, global::Server.Map world, string cachePath)
        {
            if (world == null || string.IsNullOrEmpty(cachePath))
            {
                return null;
            }

            string directory = Path.GetDirectoryName(cachePath);

            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tempPath = cachePath + ".tmp";

            try
            {
                using (var file = new FileStream(
                    tempPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    1 << 16))
                using (var png = new PngWriter(file, world.Width, world.Height))
                {
                    byte[] row = png.Row;

                    for (int y = 0; y < world.Height; y++)
                    {
                        int offset = 0;

                        for (int x = 0; x < world.Width; x++)
                        {
                            int color = GetTileColor(world, x, y);

                            row[offset++] = (byte)(color >> 16);
                            row[offset++] = (byte)(color >> 8);
                            row[offset++] = (byte)color;
                        }

                        png.CommitRow();
                    }
                }

                //
                // Move into place last, so a half written image is never
                // served from the cache.
                //
                File.Move(tempPath, cachePath, true);

                return cachePath;
            }
            catch (Exception e)
            {
                Console.WriteLine($"[TerrainMapRenderer] {mapName} failed: {e.Message}");

                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                }

                return null;
            }
        }

        private static int GetTileColor(global::Server.Map world, int x, int y)
        {
            int color = GetLandColor(world.Tiles.GetLandTile(x, y));

            StaticTile[] statics = world.Tiles.GetStaticTiles(x, y);

            if (statics != null && statics.Length > 0)
            {
                color = Blend(color, 0x707070, 0.55);
            }

            return color;
        }

        private static int GetLandColor(LandTile land)
        {
            int id = land.ID & TileData.MaxLandValue;
            int color = s_LandColors[id];

            if (color < 0)
            {
                color = ComputeLandColor(id);
                s_LandColors[id] = color;
            }

            return Shade(color, land.Z);
        }

        private static int ComputeLandColor(int id)
        {
            if ((TileData.LandTable[id].Flags & TileFlag.Wet) != 0)
            {
                //
                // Water: deeper tiles read as darker blue.
                //
                double depth = (id % 7) / 7.0;

                return FromHsl(208 - depth * 12, 0.55, 0.20 + depth * 0.18);
            }

            //
            // Land tiles come in families of sixteen with one terrain
            // type per family, so hashing the family keeps every patch
            // of the same ground a single, stable colour.
            //
            int family = id >> 4;

            double hue = 26 + (family * 53) % 108;         // brown to green
            double saturation = 0.20 + (family % 5) * 0.05;
            double lightness = 0.32 + (family % 7) * 0.035;

            return FromHsl(hue, saturation, lightness);
        }

        private static int Shade(int color, int elevation)
        {
            double factor = 1.0 + Math.Clamp(elevation, -40, 60) / 150.0;

            return Pack(
                (int)Math.Clamp(((color >> 16) & 0xFF) * factor, 0, 255),
                (int)Math.Clamp(((color >> 8) & 0xFF) * factor, 0, 255),
                (int)Math.Clamp((color & 0xFF) * factor, 0, 255));
        }

        private static int Blend(int color, int other, double amount)
        {
            double inverse = 1.0 - amount;

            return Pack(
                (int)(((color >> 16) & 0xFF) * inverse + ((other >> 16) & 0xFF) * amount),
                (int)(((color >> 8) & 0xFF) * inverse + ((other >> 8) & 0xFF) * amount),
                (int)((color & 0xFF) * inverse + (other & 0xFF) * amount));
        }

        private static int Pack(int red, int green, int blue)
        {
            return (red << 16) | (green << 8) | blue;
        }

        private static int FromHsl(double hue, double saturation, double lightness)
        {
            hue = (hue % 360 + 360) % 360 / 360.0;

            double q = lightness < 0.5
                ? lightness * (1 + saturation)
                : lightness + saturation - lightness * saturation;

            double p = 2 * lightness - q;

            return Pack(
                (int)Math.Round(HueToRgb(p, q, hue + 1.0 / 3) * 255),
                (int)Math.Round(HueToRgb(p, q, hue) * 255),
                (int)Math.Round(HueToRgb(p, q, hue - 1.0 / 3) * 255));
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;

            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 1.0 / 2) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;

            return p;
        }
    }
}
