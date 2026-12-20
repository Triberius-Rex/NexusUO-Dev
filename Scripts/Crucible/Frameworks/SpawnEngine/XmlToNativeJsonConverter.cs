// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Xml;

namespace Server.Engines.JsonSpawner
{
    public static class XmlToNativeJsonConverter
    {
        //
        // Templates that currently cannot be represented
        // correctly by the JSON spawn system.
        //
        // These usually require custom constructors,
        // constructor arguments, or special runtime setup.
        //
        // Once Prototype Serialization is implemented
        // these can be revisited and migrated properly.
        //
        private static readonly HashSet<string> ExcludedTemplates =
            new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {


            };

        public static bool RunPrioritizedLayeredMigration(
            string stockFolder,
            string destinationJson)
        {
            return RunPrioritizedLayeredMigration(
                stockFolder,
                destinationJson,
                null);
        }

        public static bool RunPrioritizedLayeredMigration(
            string stockFolder,
            string destinationJson,
            IEnumerable<SpawnDefinition> preservedRoutes)
        {
            try
            {
                if (!Directory.Exists(stockFolder))
                {
                    throw new DirectoryNotFoundException(
                        $"Spawn folder not found: {stockFolder}");
                }

                List<SpawnDefinition> definitions =
                    new List<SpawnDefinition>();

                string[] xmlFiles =
                    Directory.GetFiles(
                        stockFolder,
                        "*.xml",
                        SearchOption.AllDirectories);

                Console.WriteLine(
                    $"[JsonSpawner] Found {xmlFiles.Length} XML files.");

                foreach (string file in xmlFiles)
                {
                    ProcessXmlFile(
                        file,
                        definitions);
                }

                if (preservedRoutes != null)
                {
                    PreserveRouteData(
                        definitions,
                        preservedRoutes,
                        out int copied,
                        out int added,
                        out int skippedMapChange);

                    if (copied > 0 || added > 0 || skippedMapChange > 0)
                    {
                        Console.WriteLine(
                            $"[JsonSpawner] Preserved route data on {copied} node(s) " +
                            $"and kept {added} route node(s) not in XML" +
                            (skippedMapChange > 0
                                ? $"; skipped {skippedMapChange} node(s) because the node map changed."
                                : "."));
                    }
                }

                JsonSerializerOptions options =
                    new JsonSerializerOptions
                    {
                        WriteIndented = true
                    };

                string json =
                    JsonSerializer.Serialize(
                        definitions,
                        options);

                File.WriteAllText(
                    destinationJson,
                    json);

                Console.WriteLine(
                    $"[JsonSpawner] Wrote {definitions.Count} definitions.");

                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[JsonSpawner] Migration failed: {ex}");

                return false;
            }
        }

        //
        // XML has no route, invasion or arrival fields. Copy those fields from
        // the loaded node with the same id, and keep a route node that XML does
        // not name at all. A map change skips the old route because its points
        // belong to the old map.
        //
        public static void PreserveRouteData(
            List<SpawnDefinition> migrated,
            IEnumerable<SpawnDefinition> existing,
            out int copied,
            out int added,
            out int skippedMapChange)
        {
            copied = 0;
            added = 0;
            skippedMapChange = 0;

            if (migrated == null || existing == null)
            {
                return;
            }

            var existingById =
                new Dictionary<string, SpawnDefinition>(
                    StringComparer.OrdinalIgnoreCase);

            foreach (SpawnDefinition definition in existing)
            {
                if (definition == null ||
                    String.IsNullOrWhiteSpace(definition.Id) ||
                    !HasPreservedRouteData(definition))
                {
                    continue;
                }

                existingById[definition.Id.Trim()] = definition;
            }

            if (existingById.Count == 0)
            {
                return;
            }

            var migratedIds =
                new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (SpawnDefinition target in migrated)
            {
                if (target == null || String.IsNullOrWhiteSpace(target.Id))
                {
                    continue;
                }

                string id = target.Id.Trim();

                migratedIds.Add(id);

                if (!existingById.TryGetValue(id, out SpawnDefinition source))
                {
                    continue;
                }

                if (!SameMigrationMap(target.MapName, source.MapName))
                {
                    skippedMapChange++;
                    continue;
                }

                CopyRouteData(source, target);
                copied++;
            }

            foreach (KeyValuePair<string, SpawnDefinition> pair in existingById)
            {
                if (migratedIds.Contains(pair.Key))
                {
                    continue;
                }

                migrated.Add(CloneDefinition(pair.Value));
                added++;
            }
        }

        private static bool SameMigrationMap(string first, string second)
        {
            string firstMap = SpawnRouteStore.NormalizeMapName(first);
            string secondMap = SpawnRouteStore.NormalizeMapName(second);

            if (firstMap != null || secondMap != null)
            {
                return String.Equals(firstMap, secondMap, StringComparison.OrdinalIgnoreCase);
            }

            return String.Equals(
                (first ?? String.Empty).Trim(),
                (second ?? String.Empty).Trim(),
                StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasPreservedRouteData(SpawnDefinition definition)
        {
            if (definition == null)
            {
                return false;
            }

            bool hasInlineRoute =
                definition.Route != null && definition.Route.Count > 0;
            bool invasion = string.Equals(
                definition.Kind,
                InvasionRoute.InvasionKind,
                StringComparison.OrdinalIgnoreCase);
            bool namedRoute = !String.IsNullOrWhiteSpace(definition.RouteId);
            bool arrival = !String.IsNullOrWhiteSpace(definition.ArrivalEvent);
            bool failure = !String.IsNullOrWhiteSpace(definition.FailureEvent);

            return hasInlineRoute ||
                   invasion ||
                   namedRoute ||
                   arrival ||
                   failure ||
                   definition.RoutePatrol;
        }

        private static void CopyRouteData(
            SpawnDefinition source,
            SpawnDefinition target)
        {
            target.Kind = source.Kind;
            target.Route = source.Route == null
                ? new List<Point3D>()
                : new List<Point3D>(source.Route);
            target.RoutePatrol = source.RoutePatrol;
            target.RouteId = source.RouteId;
            target.ArrivalEvent = source.ArrivalEvent;
            target.FailureEvent = source.FailureEvent;
            target.FailureTimeout = source.FailureTimeout;
        }

        private static SpawnDefinition CloneDefinition(SpawnDefinition source)
        {
            string json = JsonSerializer.Serialize(source);

            return JsonSerializer.Deserialize<SpawnDefinition>(json);
        }

        private static void ProcessXmlFile(
            string fileName,
            List<SpawnDefinition> definitions)
        {
            try
            {
                Console.WriteLine(
                    $"[JsonSpawner] Processing {Path.GetFileName(fileName)}");

                XmlDocument doc =
                    new XmlDocument();

                doc.Load(fileName);

                XmlNodeList nodes =
                    doc.SelectNodes("//Points");

                if (nodes == null)
                {
                    return;
                }

                foreach (XmlNode node in nodes)
                {
                    try
                    {
                        SpawnDefinition def =
                            ParsePointsNode(node);

                        if (def != null)
                        {
                            definitions.Add(def);
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine(
                            $"[JsonSpawner] Node parse error: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[JsonSpawner] File error '{fileName}': {ex.Message}");
            }
        }

        private static SpawnDefinition ParsePointsNode(
            XmlNode node)
        {
            string uniqueId = node["UniqueId"]?.InnerText;

            if (String.IsNullOrWhiteSpace(uniqueId))
            {
                uniqueId =
                    Guid.NewGuid().ToString();
            }

            string mapName =
                NormalizeMapName(
                    node["Map"]?.InnerText);

            int x =
                ParseInt(
                    node["CentreX"]?.InnerText);

            int y =
                ParseInt(
                    node["CentreY"]?.InnerText);

            int z =
                ParseInt(
                    node["CentreZ"]?.InnerText);

            int radius =
                ParseInt(
                    node["Range"]?.InnerText,
                    5);
            bool homeRangeRelative = ParseBool(node["IsHomeRangeRelative"]?.InnerText);

            double minDelay =
    ParseDouble(
        node["MinDelay"]?.InnerText,
        5.0);

            double maxDelay =
                ParseDouble(
                    node["MaxDelay"]?.InnerText,
                    10.0);

            bool delayInSec =
                ParseBool(
                    node["DelayInSec"]?.InnerText);

            TimeSpan minDelayTime =
                delayInSec
                    ? TimeSpan.FromSeconds(minDelay)
                    : TimeSpan.FromMinutes(minDelay);

            TimeSpan maxDelayTime =
                delayInSec
                    ? TimeSpan.FromSeconds(maxDelay)
                    : TimeSpan.FromMinutes(maxDelay);

            List<SpawnEntry> entries =
                ParseObjects2(
                    node["Objects2"]?.InnerText);

            if (entries.Count == 0)
            {
                return null;
            }

            //
            // <MaxCount> is the spawner's own total, the number XMLSpawner
            // never passed. It is a node-level field now, so the engine can
            // hold fewer creatures than the pool has objects: 19 objects
            // with MaxCount 3 keeps three, which one-entry-one-creature
            // could not express.
            //
            // Zero or missing means the author never set a total, so the
            // node keeps the old per-entry behaviour.
            //
            int nodeMax =
                ParseInt(
                    node["MaxCount"]?.InnerText);

            int sumMax = 0;

            foreach (SpawnEntry parsed in entries)
            {
                sumMax += parsed.MaxCount;
            }

            int totalCap =
                nodeMax > 0
                    ? Math.Min(nodeMax, sumMax)
                    : 0;

            return new SpawnDefinition
            {
                Id = uniqueId,
                MapName = mapName,

                Location =
                    new Point3D(
                        x,
                        y,
                        z),

                Radius = radius,

                HomeRange = radius,

                HomeRangeIsRelative = homeRangeRelative,

                MinDelay = minDelayTime,
                MaxDelay = maxDelayTime,

                IsProgressive = false,

                TotalCap = totalCap,

                SpawnEntries = entries,

                TierAdvancementKills =
                    new Dictionary<int, int>()
            };
        }

        private static List<SpawnEntry> ParseObjects2(string objects2)
        {
            List<SpawnEntry> entries =
                new List<SpawnEntry>();

            if (string.IsNullOrWhiteSpace(objects2))
            {
                return entries;
            }

            try
            {
                //
                // XMLSpawner often stores multiple entries as:
                //
                // tinker:MX=1...
                // :OBJ=carpenter:MX=1...
                // :OBJ=architect:MX=1...
                //
                // Split every embedded OBJ marker into individual chunks.
                //
                string[] chunks =
                    objects2.Split(
                        new[] { ":OBJ=" },
                        StringSplitOptions.None);

                foreach (string chunk in chunks)
                {
                    if (string.IsNullOrWhiteSpace(chunk))
                    {
                        continue;
                    }

                    string head = chunk.Trim();
                    string metadata = String.Empty;

                    //
                    // The first ':' opens XmlSpawner's metadata block
                    // (MX=1:SB=0:...:PR=-1), which used to be thrown away.
                    // Keep it: MX is the object's own cap and PR its
                    // weight in the pool.
                    //
                    int colon = head.IndexOf(':');

                    if (colon >= 0)
                    {
                        metadata = head.Substring(colon + 1);
                        head = head.Substring(0, colon);
                    }

                    string template = head;
                    string argument = null;

                    // Now examine template arguments

                    int comma = template.IndexOf(',');

                    if (comma >= 0)
                    {
                        argument =
                            template.Substring(comma + 1).Trim();

                        template =
                            template.Substring(0, comma).Trim();
                    }

                    template = template.Trim();

                    if (string.IsNullOrWhiteSpace(template))
                    {
                        continue;
                    }

                    //
                    // Known bad stock entry.
                    //
                    if (template.Equals(
                        "Navrey",
                        StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (IsExcludedTemplate(template))
                    {
                        Console.WriteLine(
                            $"[JsonSpawner] Skipping excluded template '{template}'");

                        continue;
                    }

                    Type t =
                        ScriptCompiler.FindTypeByName(template);

                    if (t == null)
                    {
                        Console.WriteLine(
                            $"[JsonSpawner] Skipping unknown template '{template}'");

                        continue;
                    }

                    if (!typeof(Mobile).IsAssignableFrom(t) &&
                        !typeof(Item).IsAssignableFrom(t))
                    {
                        Console.WriteLine(
                            $"[JsonSpawner] Skipping non-spawnable template '{template}'");

                        continue;
                    }

                    int objectMax =
                        Math.Max(
                            1,
                            ParseMetadataInt(metadata, "MX", 1));

                    int weight =
                        ParseMetadataInt(metadata, "PR", 0);

                    var entry = new SpawnEntry(
                        template,
                        1,
                        objectMax,
                        0);

                    entry.Weight = weight > 0 ? weight : 0;

                    if (!string.IsNullOrWhiteSpace(argument))
                    {
                        entry.SpawnArguments.Add(argument);
                    }

                    entries.Add(entry);


                    Console.WriteLine(
                        $"[JsonSpawner] Added template '{template}'");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[JsonSpawner] ParseObjects2 failed: {ex.Message}");
            }

            return entries;
        }

        //
        // One KEY=value pair out of XmlSpawner's metadata block. MX is the
        // object's cap, PR its probability. A missing key, or a value that
        // is not a number, keeps the fallback.
        //
        private static int ParseMetadataInt(
            string metadata,
            string key,
            int fallback)
        {
            if (String.IsNullOrWhiteSpace(metadata))
            {
                return fallback;
            }

            foreach (string pair in metadata.Split(':'))
            {
                int equals = pair.IndexOf('=');

                if (equals <= 0)
                {
                    continue;
                }

                if (!pair.Substring(0, equals).Trim().Equals(
                        key,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return ParseInt(pair.Substring(equals + 1).Trim(), fallback);
            }

            return fallback;
        }

        private static bool IsExcludedTemplate(
            string template)
        {
            return ExcludedTemplates.Contains(
                template?.Trim() ?? string.Empty);
        }

        private static string NormalizeMapName(
            string mapName)
        {
            if (string.IsNullOrWhiteSpace(mapName))
            {
                return "Trammel";
            }

            switch (mapName.Trim().ToLowerInvariant())
            {
                case "trammel":
                    return "Trammel";

                case "felucca":
                    return "Felucca";

                case "ilshenar":
                    return "Ilshenar";

                case "malas":
                    return "Malas";

                case "tokuno":
                case "tokuno islands":
                    return "Tokuno";

                case "termur":
                case "ter mur":
                    return "TerMur";

                default:
                    return "Trammel";
            }
        }
        private static bool ParseBool(
    string value,
    bool fallback = false)
        {
            return bool.TryParse(
                value,
                out bool result)
                ? result
                : fallback;
        }
        private static int ParseInt(
            string value,
            int fallback = 0)
        {
            return int.TryParse(
                value,
                out int result)
                ? result
                : fallback;
        }

        private static double ParseDouble(
            string value,
            double fallback)
        {
            return double.TryParse(
                value,
                out double result)
                ? result
                : fallback;
        }
    }
}
