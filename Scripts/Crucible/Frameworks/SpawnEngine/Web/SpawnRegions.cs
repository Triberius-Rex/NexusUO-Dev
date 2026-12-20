// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

using Server.Engines.JsonSpawner;

namespace Server.Crucible.Frameworks.Spawn.Web
{
    //
    // The shard's own region geometry, and the regional split of the spawn
    // database.
    //
    // NexusUO has no server lines to read a region off, so the only honest
    // answer to "where does this spawn belong?" is the Region the shard
    // itself would report for that point: Region.Find, which walks the same
    // parent chain a quest's region check and a collection's drop region use.
    // Reading it from there is what keeps the map, the spawn files and the
    // rest of the content surfaces agreeing instead of each guessing.
    //
    // The split is a derived mirror, not a second database. The engine keeps
    // reading and writing Spawns/all_spawns.json, and [BuildWorld and
    // [MigrateSpawns keep regenerating it, so a hand-made regional file can
    // never be silently loaded as authority - it is a view an author can
    // read, diff and hand to another content creator, and it is rewritten in
    // full each time it is exported.
    //
    public static class SpawnRegions
    {
        // Where nodes that are in no named region (Region.Find answered the
        // map's default region, or nothing at all) end up.
        public const string WildernessKey = "_wilderness";

        public sealed class Shape
        {
            public string Name { get; set; } = string.Empty;

            public string Parent { get; set; } = string.Empty;

            public int Priority { get; set; }

            public bool IsDefault { get; set; }

            // How many of this map's nodes report this region.
            public int Nodes { get; set; }

            // Bounding box of every rectangle, in world coordinates.
            public int X { get; set; }

            public int Y { get; set; }

            public int Width { get; set; }

            public int Height { get; set; }

            // [ x, y, width, height ] per rectangle the region declares.
            public List<int[]> Rects { get; } = new List<int[]>();
        }

        public sealed class Snapshot
        {
            public List<Shape> Regions { get; } = new List<Shape>();

            public int Wilderness { get; set; }

            public string DefaultRegion { get; set; } = string.Empty;

            // Regions that declare an area but no name (29 under Trammel):
            // real geometry, but nothing to label it with and nothing to
            // file a node under.
            public int Unnamed { get; set; }

            // True when this snapshot came from the per-map cache instead of
            // a fresh walk of Region.Regions. Serialized by nothing - the
            // handler builds its own response - so it only drives the console
            // line.
            public bool Cached { get; set; }
        }

        public sealed class ExportFile
        {
            public string Region { get; set; } = string.Empty;

            public string File { get; set; } = string.Empty;

            public int Nodes { get; set; }
        }

        public sealed class ExportResult
        {
            public string Map { get; set; } = string.Empty;

            public string Directory { get; set; } = string.Empty;

            public int Nodes { get; set; }

            public List<ExportFile> Files { get; } = new List<ExportFile>();
        }

        //
        // The cached answer for one map: the shapes it drew last time and the
        // inputs those shapes were built from. Region.Regions is the
        // shard-wide registry - a few thousand entries once houses, quest
        // regions and event regions register - so a fresh walk per request is
        // milliseconds of game-thread time for geometry that only changes when
        // a region registers.
        //
        private sealed class CacheEntry
        {
            public Snapshot Snapshot { get; set; }

            // Region.Regions.Count when the shapes were built. A house, a
            // quest region or an event region registering changes it, which
            // retires the entry without needing a hook in each of them.
            public int RegistryCount { get; set; }

            // Signature of the map's node positions when the counts were
            // assigned (see Signature). A save, move, create or delete changes
            // it, so a node that moved to another region cannot leave a stale
            // count behind.
            public int Signature { get; set; }
        }

        private static readonly Dictionary<string, CacheEntry> Cache =
            new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        private static readonly object CacheLock = new object();

        //
        // Region outlines for the map, with each region's node count. The
        // map's default region is reported separately: its area covers the
        // whole facet, so drawing it as a boundary would only put a border
        // around the map.
        //
        // The answer is cached per map, because the page asks again on every map
        // select and page load, and the event editor asks per facet, while the
        // geometry only changes when a region registers or unregisters. The
        // cache is only read when both inputs still match: the registry size and
        // the node signature.
        //
        public static Snapshot Describe(
            Map map,
            IEnumerable<SpawnDefinition> definitions)
        {
            if (map == null)
            {
                return new Snapshot();
            }

            int registryCount = Region.Regions.Count;
            int signature = Signature(map, definitions);

            lock (CacheLock)
            {
                if (Cache.TryGetValue(map.Name, out CacheEntry cached) &&
                    cached.RegistryCount == registryCount &&
                    cached.Signature == signature)
                {
                    cached.Snapshot.Cached = true;

                    return cached.Snapshot;
                }
            }

            Snapshot built = Build(map, definitions);

            //
            // A build that ran while a region was registering can be one
            // entry short; the registry count above retires it on the next
            // call instead of serving it again.
            //
            lock (CacheLock)
            {
                Cache[map.Name] = new CacheEntry
                {
                    Snapshot = built,
                    RegistryCount = registryCount,
                    Signature = signature
                };
            }

            return built;
        }

        //
        // Walks the registry and assigns the node counts. Only called on a
        // cache miss.
        //
        private static Snapshot Build(
            Map map,
            IEnumerable<SpawnDefinition> definitions)
        {
            var snapshot = new Snapshot();
            var byName = new Dictionary<string, Shape>(
                StringComparer.OrdinalIgnoreCase);

            if (map == null)
            {
                return snapshot;
            }

            //
            // Region.Regions is the registry every Region adds itself to in
            // Register(); a map's own dictionary only holds the named ones
            // and is not guaranteed to be filled for a facet. Filtering the
            // registry by Map gives this facet's geometry either way.
            //
            foreach (Region region in Region.Regions)
            {
                if (region == null || region.Map != map)
                {
                    continue;
                }

                if (region.IsDefault)
                {
                    snapshot.DefaultRegion = region.Name ?? string.Empty;
                    continue;
                }

                //
                // Data/Regions.xml carries regions with no name attribute -
                // 29 of them under Trammel, e.g. <region type="CrystalField">.
                // They have geometry but no name, so they cannot be labelled
                // or filed; using region.Name here as a dictionary key threw
                // ArgumentNullException and failed the whole request.
                //
                if (string.IsNullOrWhiteSpace(region.Name))
                {
                    snapshot.Unnamed++;
                    continue;
                }

                Shape shape = ToShape(region);

                // A region with no rectangle has no boundary to draw and no
                // point can resolve into it, so it is not part of the split.
                if (shape.Rects.Count == 0)
                {
                    continue;
                }

                snapshot.Regions.Add(shape);
                byName[region.Name] = shape;
            }

            snapshot.Regions.Sort(
                (left, right) => string.Compare(
                    left.Name,
                    right.Name,
                    StringComparison.OrdinalIgnoreCase));

            foreach (SpawnDefinition definition in definitions ?? Enumerable.Empty<SpawnDefinition>())
            {
                if (!BelongsTo(definition, map))
                {
                    continue;
                }

                Region region = Region.Find(definition.Location, map);

                //
                // The name is checked before the lookup: a dictionary key
                // may not be null, so TryGetValue would throw on a region
                // whose XML has no name attribute.
                //
                if (region == null ||
                    region.IsDefault ||
                    string.IsNullOrWhiteSpace(region.Name) ||
                    !byName.TryGetValue(region.Name, out Shape shape))
                {
                    snapshot.Wilderness++;
                    continue;
                }

                shape.Nodes++;
            }

            return snapshot;
        }

        //
        // Writes one file per region under Spawns/regions/<map>/, in the
        // same JSON shape and indentation the database uses, plus an index
        // that names every file. A node is filed under the region its centre
        // reports, which is the same answer /api/spawn/regions gives, so the
        // file and the label on the map cannot disagree.
        //
        public static ExportResult Export(
            Map map,
            IEnumerable<SpawnDefinition> definitions,
            string root)
        {
            var result = new ExportResult();

            if (map == null || string.IsNullOrWhiteSpace(root))
            {
                return result;
            }

            result.Map = map.Name;

            string directory = Path.Combine(
                root,
                "Spawns",
                "regions",
                map.Name.ToLowerInvariant());

            result.Directory = directory;

            Directory.CreateDirectory(directory);

            //
            // The split is regenerated, not merged: a region that no longer
            // exists must not leave yesterday's file behind looking current.
            //
            foreach (string stale in Directory.GetFiles(directory, "*.json"))
            {
                File.Delete(stale);
            }

            var groups = new Dictionary<string, List<SpawnDefinition>>(
                StringComparer.OrdinalIgnoreCase);

            var names = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);

            foreach (SpawnDefinition definition in definitions ?? Enumerable.Empty<SpawnDefinition>())
            {
                if (!BelongsTo(definition, map))
                {
                    continue;
                }

                Region region = Region.Find(definition.Location, map);

                string key = WildernessKey;

                //
                // An unnamed region has no file name to write to; its nodes
                // belong with the unregioned ones rather than in a file
                // called "region.json" that says nothing about where they are.
                //
                if (region != null &&
                    !region.IsDefault &&
                    !string.IsNullOrWhiteSpace(region.Name))
                {
                    key = Slug(region.Name);
                    names[key] = region.Name;
                }

                if (!groups.TryGetValue(key, out List<SpawnDefinition> list))
                {
                    list = new List<SpawnDefinition>();
                    groups[key] = list;
                }

                list.Add(definition);
            }

            var options = new JsonSerializerOptions { WriteIndented = true };

            var index = new List<ExportFile>();

            foreach (KeyValuePair<string, List<SpawnDefinition>> group in
                groups.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            {
                List<SpawnDefinition> nodes = group.Value
                    .OrderBy(node => node.Id, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                string file = group.Key + ".json";
                string region = WildernessKey.Equals(group.Key, StringComparison.OrdinalIgnoreCase)
                    ? "(no region)"
                    : names.TryGetValue(group.Key, out string name) ? name : group.Key;

                File.WriteAllText(
                    Path.Combine(directory, file),
                    JsonSerializer.Serialize(nodes, options));

                var entry = new ExportFile
                {
                    Region = region,
                    File = file,
                    Nodes = nodes.Count
                };

                index.Add(entry);
                result.Files.Add(entry);
                result.Nodes += nodes.Count;
            }

            var manifest = new
            {
                map = map.Name,
                writtenUtc = DateTime.UtcNow.ToString("O"),
                nodes = result.Nodes,
                files = index
            };

            File.WriteAllText(
                Path.Combine(directory, "_index.json"),
                JsonSerializer.Serialize(manifest, options));

            return result;
        }

        //
        // The only fields Describe reads off a node are the map it belongs to
        // and its x,y - Region.Find is asked for the centre, and the map is
        // matched by name. Hashing those is a pass over the database with no
        // lookups, which is cheap enough to run on every request and keeps the
        // cached counts honest without a hook in every write path.
        //
        private static int Signature(
            Map map,
            IEnumerable<SpawnDefinition> definitions)
        {
            const int seed = 17;
            const int factor = 31;

            if (definitions == null)
            {
                return seed;
            }

            unchecked
            {
                int hash = seed;

                foreach (SpawnDefinition definition in definitions)
                {
                    if (!BelongsTo(definition, map))
                    {
                        continue;
                    }

                    hash = (hash * factor) + definition.Location.X;
                    hash = (hash * factor) + definition.Location.Y;
                }

                return hash;
            }
        }

        private static bool BelongsTo(SpawnDefinition definition, Map map)
        {
            return definition != null &&
                   string.Equals(
                       definition.MapName,
                       map.Name,
                       StringComparison.OrdinalIgnoreCase);
        }

        private static Shape ToShape(Region region)
        {
            var shape = new Shape
            {
                Name = region.Name,
                Parent = region.Parent != null ? region.Parent.Name : string.Empty,
                Priority = region.Priority,
                IsDefault = region.IsDefault
            };

            Rectangle3D[] area = region.Area;

            if (area == null || area.Length == 0)
            {
                return shape;
            }

            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = int.MinValue;
            int maxY = int.MinValue;

            foreach (Rectangle3D rect in area)
            {
                int width = rect.Width;
                int height = rect.Height;

                if (width <= 0 || height <= 0)
                {
                    continue;
                }

                int x = rect.Start.X;
                int y = rect.Start.Y;

                shape.Rects.Add(new[] { x, y, width, height });

                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x + width);
                maxY = Math.Max(maxY, y + height);
            }

            if (shape.Rects.Count > 0)
            {
                shape.X = minX;
                shape.Y = minY;
                shape.Width = maxX - minX;
                shape.Height = maxY - minY;
            }

            return shape;
        }

        private static string Slug(string name)
        {
            var builder = new StringBuilder(name.Length);

            foreach (char c in name)
            {
                if (char.IsLetterOrDigit(c))
                {
                    builder.Append(char.ToLowerInvariant(c));
                    continue;
                }

                if (builder.Length > 0 && builder[builder.Length - 1] != '-')
                {
                    builder.Append('-');
                }
            }

            string slug = builder.ToString().Trim('-');

            return slug.Length == 0 ? "region" : slug;
        }
    }
}
