// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

#pragma warning disable CA1416 // Ultima.dll is a Windows GDI+ library

namespace Server.Crucible.Frameworks.Spawn.Web
{
    //
    // Renders world maps from the local UO client files with
    // Ultima.dll (the same library UOFiddler uses) and caches the
    // result as a PNG at one pixel per world tile.
    //
    public static class SpawnMapRenderer
    {
        private static readonly object _sync = new object();

        //
        // Paper doll rendering shares the same Ultima client files; both
        // renderers take this lock while initializing or using them.
        //
        internal static object SyncRoot => _sync;

        //
        // Call under SyncRoot on first use. Both renderers share the same
        // Ultima path and must not replace it while the other is reading art.
        //
        internal static void EnsureUltimaFiles(string clientDirectory)
        {
            if (_ultimaInitialized)
            {
                return;
            }

            Ultima.Files.SetMulPath(clientDirectory);
            _ultimaInitialized = true;
        }

        private static string _clientDirectory;
        private static bool _clientResolved;

        private static bool _ultimaInitialized;

        //
        // Ultima.dll renders through GDI+, which the runtime only
        // provides on Windows. Everywhere else the web map is simply
        // unavailable and the API answers 503 instead of throwing.
        //
        public static bool IsSupported => OperatingSystem.IsWindows();

        public static string CacheDirectory =>
            Path.Combine(
                Core.BaseDirectory,
                "Saves",
                "Crucible",
                "maps");

        public static string ClientDirectory
        {
            get
            {
                lock (_sync)
                {
                    return ResolveClientDirectory();
                }
            }
        }

        public static string ResolveClientDirectory()
        {
            if (_clientResolved)
            {
                return _clientDirectory;
            }

            _clientResolved = true;
            _clientDirectory = FindClientDirectory();

            if (_clientDirectory == null)
            {
                Console.WriteLine(
                    "[SpawnMapRenderer] No Ultima Online client data found. " +
                    "Set CustomPath in Config/DataPath.cfg.");
            }

            return _clientDirectory;
        }

        private static string FindClientDirectory()
        {
            //
            // Whatever the shard itself uses for client data.
            //
            try
            {
                string mapFile =
                    Core.FindDataFile("map0LegacyMUL.uop");

                if (!String.IsNullOrEmpty(mapFile))
                {
                    return Path.GetDirectoryName(mapFile);
                }
            }
            catch
            {
                // DataDirectories may not be populated yet.
            }

            foreach (string candidate in EnumerateCandidates())
            {
                if (HasMapData(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static IEnumerable<string> EnumerateCandidates()
        {
            var configured = new List<string>();

            try
            {
                string configPath =
                    Path.Combine(
                        Core.BaseDirectory,
                        "Config",
                        "DataPath.cfg");

                if (File.Exists(configPath))
                {
                    foreach (string line in File.ReadAllLines(configPath))
                    {
                        string trimmed = line.Trim();

                        if (trimmed.StartsWith("#") ||
                            !trimmed.StartsWith(
                                "CustomPath",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        int separator = trimmed.IndexOf('=');

                        if (separator < 0)
                        {
                            continue;
                        }

                        string value =
                            trimmed.Substring(separator + 1).Trim();

                        if (value.Length > 0)
                        {
                            configured.Add(value);
                        }
                    }
                }
            }
            catch
            {
                // Ignore malformed configuration.
            }

            foreach (string value in configured)
            {
                yield return value;
            }

            yield return
                @"C:\Program Files (x86)\Electronic Arts\Ultima Online Classic";

            yield return
                @"C:\Program Files\Electronic Arts\Ultima Online Classic";

            yield return Core.BaseDirectory;
        }

        private static bool HasMapData(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory) ||
                !Directory.Exists(directory))
            {
                return false;
            }

            return
                File.Exists(
                    Path.Combine(
                        directory,
                        "map0LegacyMUL.uop")) ||
                File.Exists(
                    Path.Combine(
                        directory,
                        "map0.mul"));
        }

        //
        // The shard's own map size. The client art is the same size:
        // modern clients ship Felucca and Trammel as 7168x4096, while
        // Ultima's built-in Felucca/Trammel constants are still the
        // old 6144x4096, which would cut off everything east of
        // column 6144.
        //
        private static int GetWorldWidth(string mapName)
        {
            global::Server.Map world = ResolveWorldMap(mapName);

            return world == null ? 0 : world.Width;
        }

        private static int GetWorldHeight(string mapName)
        {
            global::Server.Map world = ResolveWorldMap(mapName);

            return world == null ? 0 : world.Height;
        }

        private static global::Server.Map ResolveWorldMap(string mapName)
        {
            if (String.IsNullOrWhiteSpace(mapName))
            {
                return null;
            }

            foreach (global::Server.Map world in global::Server.Map.AllMaps)
            {
                if (String.Equals(
                    world.Name,
                    mapName,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return world;
                }
            }

            return null;
        }

        //
        // Build every facet from the shard's own map definition, so the
        // render uses the same file index and the same width/height the
        // world uses. Ultima's built-in constants (Felucca/Trammel at
        // 6144 wide, Trammel on file index 0) disagree with this shard
        // and drop the easternmost 1024 columns of art.
        //
        private static readonly Dictionary<string, Ultima.Map> _maps =
            new Dictionary<string, Ultima.Map>(StringComparer.OrdinalIgnoreCase);

        public static Ultima.Map ResolveMap(string name)
        {
            global::Server.Map world = ResolveWorldMap(name);

            if (world == null)
            {
                return null;
            }

            lock (_sync)
            {
                if (_maps.TryGetValue(world.Name, out Ultima.Map cached))
                {
                    return cached;
                }

                var map = new Ultima.Map(
                    world.FileIndex,
                    world.MapID,
                    world.Width,
                    world.Height);

                _maps[world.Name] = map;

                return map;
            }
        }

        //
        // Returns the PNG path for a rendered map, or null when
        // client data is unavailable.
        //
        // The image is drawn by Ultima from the real land and static
        // art at one pixel per world tile, which is the same render
        // UOFiddler's map tab produces.
        //
        //
        // Bumped whenever the render itself changes, so previously
        // cached images (for example the ones cut off at column 6144)
        // are rebuilt instead of being served forever.
        //
        private const string CacheVersion = "v2";

        //
        // Windows, and anything else with GDI+, draws the map through
        // Ultima.dll. Elsewhere the same picture comes out of
        // radarcol.mul (see RadarMapRenderer), and only a shard without
        // client files falls back to the flat colour render, so the
        // editor works on the same cheap Linux host as the shard.
        //
        public static string RenderPng(string mapName)
        {
            if (ResolveWorldMap(mapName) == null)
            {
                return null;
            }

            switch (SelectedRenderer)
            {
                case RendererKind.Art:
                    {
                        string artCache = ArtCachePath(mapName);

                        if (File.Exists(artCache))
                        {
                            return Report(mapName, ArtLabel, artCache);
                        }

                        string art = RenderArtPng(mapName);

                        if (art != null)
                        {
                            return Report(mapName, ArtLabel, art);
                        }

                        break;
                    }
                case RendererKind.Radar:
                    {
                        string radarCache = RadarCachePath(mapName);

                        if (File.Exists(radarCache))
                        {
                            return Report(mapName, RadarLabel, radarCache);
                        }

                        string radar = RenderRadarPng(mapName);

                        if (radar != null)
                        {
                            return Report(mapName, RadarLabel, radar);
                        }

                        break;
                    }
            }

            string cachedTerrain = TerrainCachePath(mapName);

            if (File.Exists(cachedTerrain))
            {
                return Report(mapName, TerrainLabel, cachedTerrain);
            }

            string terrain = RenderTerrainPng(mapName);

            if (terrain == null && _failed.Add(mapName))
            {
                Console.WriteLine(
                    $"[SpawnMapRenderer] {mapName}: no image could be rendered " +
                    "(no client data); the editor map stays blank.");
            }

            return Report(mapName, TerrainLabel, terrain);
        }

        private const string ArtLabel = "radar-coloured art render (GDI+)";
        private const string RadarLabel = "radar-coloured render (portable)";
        private const string TerrainLabel = "flat colour render (no client colours)";

        private static readonly HashSet<string> _reported =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> _failed =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        //
        // Says which renderer actually produced a facet's image, once
        // per file, so a log can tell a portable render from the flat
        // fallback without opening the picture.
        //
        private static string Report(string mapName, string label, string path)
        {
            if (path == null)
            {
                return null;
            }

            if (_reported.Add(path))
            {
                if (_reported.Count == 1)
                {
                    Console.WriteLine(
                        $"[SpawnMapRenderer] Map cache directory: {CacheDirectory}");
                }

                Console.WriteLine(
                    $"[SpawnMapRenderer] {mapName}: {label} -> {path}");
            }

            return path;
        }

        private enum RendererKind
        {
            Art,
            Radar,
            Terrain
        }

        //
        // NEXUSUO_MAP_RENDERER=art|radar|terrain forces a renderer,
        // which is how the radar render is compared against the GDI+
        // one on a Windows box.
        //
        private static RendererKind SelectedRenderer
        {
            get
            {
                string mode = Environment.GetEnvironmentVariable("NEXUSUO_MAP_RENDERER");

                if (!String.IsNullOrEmpty(mode))
                {
                    if (mode.Equals("terrain", StringComparison.OrdinalIgnoreCase))
                    {
                        return RendererKind.Terrain;
                    }

                    if (mode.Equals("radar", StringComparison.OrdinalIgnoreCase))
                    {
                        return RendererKind.Radar;
                    }

                    if (mode.Equals("art", StringComparison.OrdinalIgnoreCase))
                    {
                        return RendererKind.Art;
                    }
                }

                //
                // The art render needs GDI+ and the client files; the
                // radar render only needs radarcol.mul.
                //
                if (IsSupported && ResolveClientDirectory() != null)
                {
                    return RendererKind.Art;
                }

                return RendererKind.Radar;
            }
        }

        private static string ArtCachePath(string mapName)
        {
            return Path.Combine(
                CacheDirectory,
                mapName + "." + CacheVersion + ".png");
        }

        private static string TerrainCachePath(string mapName)
        {
            return Path.Combine(
                CacheDirectory,
                mapName + "." + CacheVersion + ".terrain.png");
        }

        private static string RadarCachePath(string mapName)
        {
            return Path.Combine(
                CacheDirectory,
                mapName + ".v1.radar.png");
        }

        private static string RenderRadarPng(string mapName)
        {
            global::Server.Map world = ResolveWorldMap(mapName);

            if (world == null)
            {
                return null;
            }

            lock (_sync)
            {
                string cachePath = RadarCachePath(mapName);

                if (File.Exists(cachePath))
                {
                    return cachePath;
                }

                var stopwatch = Stopwatch.StartNew();

                string result = RadarMapRenderer.RenderPng(mapName, world, cachePath);

                if (result != null)
                {
                    Console.WriteLine(
                        $"[SpawnMapRenderer] Rendered {mapName} radar " +
                        $"({world.Width}x{world.Height}) in " +
                        $"{stopwatch.ElapsedMilliseconds}ms");
                }

                return result;
            }
        }

        private static string RenderTerrainPng(string mapName)
        {
            global::Server.Map world = ResolveWorldMap(mapName);

            if (world == null)
            {
                return null;
            }

            lock (_sync)
            {
                string cachePath = TerrainCachePath(mapName);

                if (File.Exists(cachePath))
                {
                    return cachePath;
                }

                var stopwatch = Stopwatch.StartNew();

                string result = TerrainMapRenderer.RenderPng(mapName, world, cachePath);

                if (result != null)
                {
                    Console.WriteLine(
                        $"[SpawnMapRenderer] Rendered {mapName} terrain " +
                        $"({world.Width}x{world.Height}) in " +
                        $"{stopwatch.ElapsedMilliseconds}ms");
                }

                return result;
            }
        }

        private static string RenderArtPng(string mapName)
        {
            string clientDirectory = ResolveClientDirectory();

            if (clientDirectory == null)
            {
                return null;
            }

            string cachePath = ArtCachePath(mapName);

            if (File.Exists(cachePath))
            {
                return cachePath;
            }

            lock (_sync)
            {
                if (File.Exists(cachePath))
                {
                    return cachePath;
                }

                EnsureUltimaFiles(clientDirectory);

                Ultima.Map map = ResolveMap(mapName);

                if (map == null)
                {
                    return null;
                }

                Directory.CreateDirectory(CacheDirectory);

                //
                // Ultima addresses the map in 8x8 tile blocks, so the
                // block count produces one pixel per tile.
                //
                int blocksWide = map.Width / 8;
                int blocksHigh = map.Height / 8;

                if (blocksWide <= 0 || blocksHigh <= 0)
                {
                    return null;
                }

                var stopwatch = Stopwatch.StartNew();

                using (Bitmap art =
                    map.GetImage(0, 0, blocksWide, blocksHigh, true))
                {
                    //
                    // Spawn nodes are recorded against the shard's map
                    // size, so pad if the art ever comes back smaller
                    // than the world to keep every node aligned.
                    //
                    int width = Math.Max(art.Width, GetWorldWidth(mapName));
                    int height = Math.Max(art.Height, GetWorldHeight(mapName));

                    if (width == art.Width && height == art.Height)
                    {
                        art.Save(cachePath, ImageFormat.Png);
                    }
                    else
                    {
                        using (var canvas = new Bitmap(
                            width,
                            height,
                            PixelFormat.Format16bppRgb555))
                        {
                            using (Graphics graphics = Graphics.FromImage(canvas))
                            {
                                graphics.Clear(Color.Black);
                                graphics.DrawImageUnscaled(art, 0, 0);
                            }

                            canvas.Save(cachePath, ImageFormat.Png);
                        }
                    }

                    Console.WriteLine(
                        $"[SpawnMapRenderer] Rendered {mapName} " +
                        $"({width}x{height}, art {art.Width}x{art.Height}, statics) " +
                        $"in {stopwatch.ElapsedMilliseconds}ms");
                }

                return cachePath;
            }
        }
    }
}
