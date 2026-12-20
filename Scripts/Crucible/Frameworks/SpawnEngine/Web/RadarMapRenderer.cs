// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

#region References
using System;
using System.Diagnostics;
using System.IO;
#endregion

namespace Server.Crucible.Frameworks.Spawn.Web
{
    //
    // The same picture the Windows map tab produces, without GDI+.
    //
    // Ultima's art render never samples the art bitmaps either: it
    // takes one 16 bit colour per tile out of radarcol.mul - one entry
    // per land tile, then one per static - and lets whichever thing
    // sits highest on the tile choose the colour. That is a plain file
    // read, so the exact same picture can be drawn on Linux and macOS.
    //
    // Hued statics are the one difference: a hue needs the hue tables
    // and the shard's statics are almost never hued, so they keep
    // their base radar colour instead of the recoloured one.
    //
    public static class RadarMapRenderer
    {
        private const int StaticColorOffset = 0x4000;

        private static ushort[] s_Colors;
        private static bool s_Loaded;

        //
        // radarcol.mul is the only file this needs, so a shard without
        // a client install falls back to the flat colour renderer.
        //
        public static bool IsAvailable
        {
            get { return LoadColors() != null; }
        }

        //
        // Writes the PNG for a facet to cachePath and returns it, or
        // null when radarcol.mul is unavailable.
        //
        public static string RenderPng(string mapName, global::Server.Map world, string cachePath)
        {
            if (world == null || string.IsNullOrEmpty(cachePath))
            {
                return null;
            }

            ushort[] colors = LoadColors();

            if (colors == null)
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
                            int color = Expand(GetTileColor(world, x, y, colors));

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
                Console.WriteLine($"[RadarMapRenderer] {mapName} failed: {e.Message}");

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

        //
        // Mirrors Ultima's map render: the static whose top sits
        // highest wins the tile, and the land wins when its own Z is
        // above that.
        //
        private static ushort GetTileColor(
            global::Server.Map world,
            int x,
            int y,
            ushort[] colors)
        {
            LandTile land = world.Tiles.GetLandTile(x, y);

            int highTop = -255;
            int highZ = -255;
            int highId = 0;

            bool highStatic = false;

            StaticTile[] statics = world.Tiles.GetStaticTiles(x, y);

            if (statics != null)
            {
                for (int i = 0; i < statics.Length; i++)
                {
                    StaticTile tile = statics[i];

                    int z = tile.Z;
                    int top = z + GetStaticHeight(tile.ID);

                    if (top > highTop || (z > highZ && top >= highTop))
                    {
                        highTop = top;
                        highZ = z;
                        highId = tile.ID;
                        highStatic = true;
                    }
                }
            }

            if (land.Z > highTop)
            {
                highId = land.ID & TileData.MaxLandValue;
                highStatic = false;
            }
            else if (highStatic)
            {
                highId += StaticColorOffset;
            }

            if (highId < 0 || highId >= colors.Length)
            {
                return 0;
            }

            return colors[highId];
        }

        private static int GetStaticHeight(int id)
        {
            return TileData.ItemTable[id & TileData.MaxItemValue].Height;
        }

        //
        // radarcol stores 5 bit per channel; replicate the top bits the
        // way GDI+ does when it widens the same colour to 24 bit.
        //
        private static int Expand(ushort color)
        {
            return (Expand5((color >> 10) & 0x1F) << 16) |
                   (Expand5((color >> 5) & 0x1F) << 8) |
                   Expand5(color & 0x1F);
        }

        private static int Expand5(int value)
        {
            return (value << 3) | (value >> 2);
        }

        private static ushort[] LoadColors()
        {
            if (s_Loaded)
            {
                return s_Colors;
            }

            s_Loaded = true;

            try
            {
                string path = Core.FindDataFile("radarcol.mul");

                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    Console.WriteLine(
                        "[RadarMapRenderer] radarcol.mul not found in " +
                        string.Join(", ", Core.DataDirectories) +
                        "; the map falls back to flat colours.");

                    return null;
                }

                byte[] bytes = File.ReadAllBytes(path);

                var colors = new ushort[bytes.Length / 2];

                Buffer.BlockCopy(bytes, 0, colors, 0, colors.Length * 2);

                s_Colors = colors;
            }
            catch (Exception e)
            {
                Console.WriteLine($"[RadarMapRenderer] radarcol.mul failed: {e.Message}");
            }

            return s_Colors;
        }
    }
}
