// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

using Server.Engines.XmlSpawner2;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Prototyping
{
    //
    // Exactly one of a definition, always.
    //
    // The Greatest Mongbat in the imported pack solved a content problem
    // with code: a world boss that is somewhere in the world at all
    // times, and comes back when it is killed. Nothing about that is
    // specific to a mongbat, so the mechanism lives here and a
    // definition opts in with "unique": true.
    //
    // It is deliberately not a graph node. A node runs while a creature
    // is alive and its state dies with the creature; this has to
    // outlive the instance - it is what creates the next one - and it
    // has to run at world load, before any instance exists at all.
    //
    public static class UniqueSpawns
    {
        private const int SiteAttempts = 200;

        private static readonly string[] DefaultMaps =
        {
            "Felucca", "Trammel", "Ilshenar", "Malas", "Tokuno", "TerMur"
        };

        //
        // The instance this system is responsible for, by definition id.
        // Runtime only: after a restart the world's saved mobiles are
        // adopted instead, which is also what stops a reload from
        // spawning a second copy.
        //
        private static readonly Dictionary<string, Mobile> _live =
            new Dictionary<string, Mobile>(StringComparer.OrdinalIgnoreCase);

        //
        // A pending respawn: the definition id and the UTC time its delay
        // ends. Saved to Saves/Crucible/unique-respawn.json on world save so
        // a restart during uniqueDelay keeps waiting the remaining time
        // instead of spawning the replacement at once.
        //
        private static readonly Dictionary<string, DateTime> _pending =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public static string PendingPath =>
            Path.Combine(
                Core.BaseDirectory,
                "Saves",
                "Crucible",
                "unique-respawn.json");

        //
        // Configure runs before World.Load, which is where WorldLoad is
        // raised. An Initialize subscription would be made after the
        // load it exists to react to.
        //
        public static void Configure()
        {
            EventSink.WorldLoad += OnWorldLoad;
            EventSink.WorldSave += OnWorldSave;
            EventSink.MobileDeath += OnMobileDeath;
            EventSink.MobileDeleted += OnMobileDeleted;
        }

        private static void OnWorldSave(WorldSaveEventArgs e)
        {
            if (!World.LastSaveSucceeded)
            {
                return;
            }

            WritePending();
        }

        private static void OnWorldLoad()
        {
            _live.Clear();
            _pending.Clear();

            List<UniqueDefinition> definitions = LoadDefinitions();
            ReadPending();

            if (definitions.Count == 0)
            {
                if (_pending.Count > 0)
                {
                    _pending.Clear();
                    WritePending();
                }

                return;
            }

            Dictionary<string, Mobile> found = FindExisting(definitions);
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool dirty = false;

            foreach (UniqueDefinition definition in definitions)
            {
                wanted.Add(definition.Id);

                if (found.TryGetValue(definition.Id, out Mobile existing))
                {
                    _live[definition.Id] = existing;

                    if (_pending.Remove(definition.Id))
                    {
                        dirty = true;
                    }

                    continue;
                }

                if (_pending.TryGetValue(definition.Id, out DateTime due))
                {
                    Schedule(definition.Id, due);
                    continue;
                }

                Spawn(definition);
            }

            foreach (string id in new List<string>(_pending.Keys))
            {
                if (!wanted.Contains(id))
                {
                    _pending.Remove(id);
                    dirty = true;
                }
            }

            if (dirty)
            {
                WritePending();
            }
        }

        //
        // A restart keeps the creature through the save file rather than
        // through this table, so the loaded world is asked first. Any
        // instance of the definition counts: if a GM placed one by
        // hand, that one is adopted instead of a duplicate appearing.
        //
        private static Dictionary<string, Mobile> FindExisting(
            List<UniqueDefinition> definitions)
        {
            var found = new Dictionary<string, Mobile>(
                StringComparer.OrdinalIgnoreCase);

            if (World.Mobiles == null || World.Mobiles.Count == 0)
            {
                return found;
            }

            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (UniqueDefinition definition in definitions)
            {
                wanted.Add(definition.Id);
            }

            foreach (Mobile mobile in new List<Mobile>(World.Mobiles.Values))
            {
                if (mobile == null ||
                    mobile.Deleted ||
                    !XmlAttach.HasAttachments(mobile))
                {
                    continue;
                }

                if (!(XmlAttach.FindAttachment(
                        mobile,
                        typeof(PrototypeAttachment)) is PrototypeAttachment attachment))
                {
                    continue;
                }

                string id = attachment.DefinitionId;

                if (string.IsNullOrEmpty(id) ||
                    !wanted.Contains(id))
                {
                    continue;
                }

                if (found.TryGetValue(id, out Mobile first))
                {
                    if (!ReferenceEquals(first, mobile))
                    {
                        Console.WriteLine(
                            $"[Definition] Unique '{id}': removed duplicate " +
                            $"instance at {mobile.Location} on {mobile.Map?.Name}.");

                        mobile.Delete();
                    }

                    continue;
                }

                found[id] = mobile;
            }

            return found;
        }

        private static void OnMobileDeath(Mobile m, Container corpse)
        {
            Replace(m);
        }

        //
        // Deleting a unique outside a kill (a GM delete, a cleanup tool or a
        // spawner) also leaves the world without it. A death deletes a
        // non-player mobile before MobileDeath is raised, so whichever
        // handler reaches Replace first removes the live entry and the other
        // one does nothing.
        //
        private static void OnMobileDeleted(Mobile m)
        {
            Replace(m);
        }

        private static void Replace(Mobile m)
        {
            if (m == null || _live.Count == 0)
            {
                return;
            }

            string dead = null;

            foreach (KeyValuePair<string, Mobile> pair in _live)
            {
                if (pair.Value == m)
                {
                    dead = pair.Key;
                    break;
                }
            }

            if (dead == null)
            {
                return;
            }

            _live.Remove(dead);

            //
            // The definition is re-read rather than remembered: an
            // edited facet list or delay applies to the next
            // appearance, not the one that just died.
            //
            UniqueDefinition definition = Read(dead);

            if (definition == null)
            {
                return;
            }

            int delay = Math.Max(0, definition.DelaySeconds);

            //
            // A zero delay still waits for the next timer tick. The delete
            // handler runs inside Mobile.Delete, before a death chain has
            // finished its own event.
            //
            Schedule(dead, DateTime.UtcNow.AddSeconds(delay));
        }

        private static void Schedule(string id, DateTime dueUtc)
        {
            _pending[id] = dueUtc;

            TimeSpan wait = dueUtc - DateTime.UtcNow;

            if (wait < TimeSpan.Zero)
            {
                wait = TimeSpan.Zero;
            }

            Timer.DelayCall(wait, SpawnLater, id);
        }

        private static void SpawnLater(string id)
        {
            _pending.Remove(id);

            UniqueDefinition definition = Read(id);

            if (definition != null)
            {
                Spawn(definition);
            }
        }

        private static void ReadPending()
        {
            foreach (KeyValuePair<string, DateTime> pair in LoadPendingFile(PendingPath))
            {
                _pending[pair.Key] = pair.Value;
            }
        }

        private static void WritePending()
        {
            try
            {
                SavePendingFile(PendingPath, _pending);
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Definition] could not write unique respawn state: {ex.Message}");
            }
        }

        //
        // The pending table as a small JSON file. A missing or unreadable
        // file is an empty table: an old world without the file simply
        // behaves as before and replaces a missing unique at load.
        //
        internal static Dictionary<string, DateTime> LoadPendingFile(string path)
        {
            var result = new Dictionary<string, DateTime>(
                StringComparer.OrdinalIgnoreCase);

            try
            {
                if (!File.Exists(path))
                {
                    return result;
                }

                PendingFile file = JsonSerializer.Deserialize<PendingFile>(
                    File.ReadAllText(path));

                if (file == null || file.Pending == null)
                {
                    return result;
                }

                foreach (PendingEntry entry in file.Pending)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Id))
                    {
                        continue;
                    }

                    if (!DateTime.TryParse(
                            entry.DueUtc,
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.AdjustToUniversal |
                            DateTimeStyles.AssumeUniversal,
                            out DateTime due))
                    {
                        continue;
                    }

                    result[entry.Id.Trim()] = due;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Definition] could not read unique respawn state: {ex.Message}");
                result.Clear();
            }

            return result;
        }

        internal static void SavePendingFile(
            string path,
            IDictionary<string, DateTime> pending)
        {
            var file = new PendingFile
            {
                Version = 1,
                Pending = new List<PendingEntry>()
            };

            if (pending != null)
            {
                foreach (KeyValuePair<string, DateTime> pair in pending)
                {
                    file.Pending.Add(
                        new PendingEntry
                        {
                            Id = pair.Key,
                            DueUtc = pair.Value.ToUniversalTime().ToString(
                                "o",
                                CultureInfo.InvariantCulture)
                        });
                }
            }

            string directory = Path.GetDirectoryName(path);

            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string temporary = path + ".tmp";

            File.WriteAllText(
                temporary,
                JsonSerializer.Serialize(
                    file,
                    new JsonSerializerOptions { WriteIndented = true }));

            File.Move(temporary, path, true);
        }

        //
        // True when the definition still opts in to the singleton rule.
        // Turning the flag off makes every spawn path ordinary again.
        //
        public static bool IsUnique(string id)
        {
            return Read(id) != null;
        }

        //
        // The instance already standing in the world for a unique definition,
        // or null. The live table is enough after world load, but a hand-made
        // copy from before this guard existed is found through the world's
        // mobiles as well, so it still blocks a second manual spawn.
        //
        public static bool TryGetExisting(string id, out Mobile existing)
        {
            existing = null;

            if (string.IsNullOrWhiteSpace(id))
            {
                return false;
            }

            string wanted = id.Trim().ToLowerInvariant();

            if (_live.TryGetValue(wanted, out Mobile live) &&
                live != null &&
                !live.Deleted)
            {
                existing = live;
                return true;
            }

            if (World.Mobiles == null)
            {
                return false;
            }

            foreach (Mobile mobile in World.Mobiles.Values)
            {
                if (mobile == null ||
                    mobile.Deleted ||
                    !XmlAttach.HasAttachments(mobile))
                {
                    continue;
                }

                if (XmlAttach.FindAttachment(
                        mobile,
                        typeof(PrototypeAttachment)) is PrototypeAttachment attachment &&
                    string.Equals(
                        attachment.DefinitionId,
                        wanted,
                        StringComparison.OrdinalIgnoreCase))
                {
                    existing = mobile;
                    return true;
                }
            }

            return false;
        }

        private static List<UniqueDefinition> LoadDefinitions()
        {
            var definitions = new List<UniqueDefinition>();

            foreach (string id in DefinitionSpawner.DefinitionIds())
            {
                UniqueDefinition definition = Read(id);

                if (definition != null)
                {
                    definitions.Add(definition);
                }
            }

            return definitions;
        }

        //
        // An id is unique only while its definition says so. Turning the
        // flag off leaves the current instance alone and stops the
        // respawn; the next world load simply will not look for it.
        //
        private static UniqueDefinition Read(string id)
        {
            if (!DefinitionSpawner.TryFind(id, out string path))
            {
                return null;
            }

            try
            {
                using (JsonDocument document =
                       JsonDocument.Parse(File.ReadAllText(path)))
                {
                    JsonElement root = document.RootElement;

                    if (!IsTrue(root, "unique"))
                    {
                        return null;
                    }

                    return new UniqueDefinition
                    {
                        Id = id,
                        Path = path,
                        Maps = String(root, "uniqueMaps"),
                        DelaySeconds = Integer(root, "uniqueDelay")
                    };
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"[Definition] Unique '{id}' could not be read: {ex.Message}");

                return null;
            }
        }

        private static void Spawn(UniqueDefinition definition)
        {
            if (!TryPickSite(definition.Maps, out Map map, out Point3D location))
            {
                Console.WriteLine(
                    $"[Definition] Unique '{definition.Id}': no valid spawn " +
                    $"point on {(definition.Maps.Length == 0
                        ? "the default facets"
                        : definition.Maps)}.");

                return;
            }

            SpawnResult result = DefinitionSpawner.Spawn(
                definition.Path,
                null,
                map,
                location,
                false,
                true);

            if (!result.Ok)
            {
                Console.WriteLine(
                    $"[Definition] Unique '{definition.Id}' could not be spawned: " +
                    $"{result.Error}");

                return;
            }

            Mobile created = World.FindMobile(result.Serial);

            if (created != null)
            {
                _live[definition.Id] = created;
            }

            Console.WriteLine(
                $"[Definition] Unique '{definition.Id}' spawned at {location} " +
                $"on {map.Name}.");
        }

        private static bool TryPickSite(
            string maps,
            out Map map,
            out Point3D location)
        {
            map = null;
            location = Point3D.Zero;

            List<Map> facets = ParseMaps(maps);

            if (facets.Count == 0)
            {
                return false;
            }

            for (int attempt = 0; attempt < SiteAttempts; attempt++)
            {
                Map candidate = facets[Utility.Random(facets.Count)];

                if (candidate.Width <= 32 || candidate.Height <= 32)
                {
                    continue;
                }

                Point3D point = candidate.GetRandomSpawnPoint(
                    new Rectangle2D(
                        16,
                        16,
                        candidate.Width - 32,
                        candidate.Height - 32));

                if (Spawner.IsValidWater(
                        candidate,
                        point.X,
                        point.Y,
                        point.Z) ||
                    !candidate.CanSpawnMobile(point))
                {
                    continue;
                }

                map = candidate;
                location = point;
                return true;
            }

            return false;
        }

        private static List<Map> ParseMaps(string value)
        {
            var facets = new List<Map>();
            var seen = new HashSet<Map>();

            string[] names = string.IsNullOrWhiteSpace(value)
                ? DefaultMaps
                : value.Split(',');

            foreach (string entry in names)
            {
                string name = entry.Trim();

                if (name.Length == 0)
                {
                    continue;
                }

                Map map = Map.Parse(name);

                if (map == null)
                {
                    Console.WriteLine(
                        $"[Definition] Unique: unknown facet '{name}'.");

                    continue;
                }

                if (map == Map.Internal || !seen.Add(map))
                {
                    continue;
                }

                facets.Add(map);
            }

            return facets;
        }

        private static bool IsTrue(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.True;
        }

        private static string String(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }

        private static int Integer(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out JsonElement value))
            {
                return 0;
            }

            if (value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out int number))
            {
                return Math.Max(0, number);
            }

            if (value.ValueKind == JsonValueKind.String &&
                int.TryParse(
                    value.GetString(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out number))
            {
                return Math.Max(0, number);
            }

            return 0;
        }

        private sealed class UniqueDefinition
        {
            public string Id { get; set; }

            public string Path { get; set; }

            public string Maps { get; set; }

            public int DelaySeconds { get; set; }
        }

        private sealed class PendingFile
        {
            public int Version { get; set; }

            public List<PendingEntry> Pending { get; set; }
        }

        private sealed class PendingEntry
        {
            public string Id { get; set; }

            public string DueUtc { get; set; }
        }
    }
}
