// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Server.Crucible.Frameworks.Tribes
{
    //
    // Opposition groupings, authored in Data/Tribes.json.
    //
    // The shard shipped with eight groups wired into a switch inside
    // BaseCreature.IsTribeEnemy: Terathan <-> Ophidian, Savage <-> Orc,
    // Fey <-> Undead, GrayGoblin <-> GreenGoblin. That switch is still
    // the fallback, but the file now decides. A group is just a name
    // and the names it hates; hostility is mutual, so declaring
    // "Savage hates Orc" also makes Orc hate Savage. Naming a group
    // nobody declared creates it, which is how a new faction (a house,
    // a camp, a custom invasion) gets born without a recompile.
    //
    // Creatures join a group through BaseCreature.TribeName: the
    // compiled class's TribeType by default, or TribeOverride when a
    // definition, a graph node or [TribeSet has placed it elsewhere.
    //
    public sealed class TribeGroup
    {
        public TribeGroup(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public string Notes { get; set; }

        public List<string> Enemies { get; } = new List<string>();

        public override string ToString()
        {
            return Name;
        }
    }

    public static class TribeRegistry
    {
        public const string FileName = "Tribes.json";

        private static readonly object _sync = new object();

        private static readonly TimeSpan _checkInterval = TimeSpan.FromSeconds(5);

        private static Dictionary<string, TribeGroup> _groups;
        private static DateTime _written;
        private static DateTime _nextCheck;

        public static string FilePath =>
            Path.Combine(Core.BaseDirectory, "Data", FileName);

        //
        // What the shard shipped with. Used when no file exists, and as
        // the answer for a name the file does not describe, so a
        // definition that names an unknown group behaves like the
        // compiled tribe it was built from.
        //
        private static readonly string[][] _legacy =
        {
            new[] { "Terathan", "Ophidian" },
            new[] { "Savage", "Orc" },
            new[] { "Fey", "Undead" },
            new[] { "GrayGoblin", "GreenGoblin" }
        };

        public static IReadOnlyList<TribeGroup> Groups
        {
            get
            {
                EnsureLoaded();

                return _groups.Values
                    .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }

        public static int Count
        {
            get
            {
                EnsureLoaded();
                return _groups.Count;
            }
        }

        public static bool IsKnown(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            EnsureLoaded();
            return _groups.ContainsKey(name.Trim());
        }

        public static TribeGroup Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            EnsureLoaded();
            _groups.TryGetValue(name.Trim(), out TribeGroup group);
            return group;
        }

        public static bool AreEnemies(string one, string other)
        {
            if (string.IsNullOrWhiteSpace(one) || string.IsNullOrWhiteSpace(other))
            {
                return false;
            }

            one = one.Trim();
            other = other.Trim();

            if (string.Equals(one, other, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            EnsureLoaded();

            bool knownOne = _groups.TryGetValue(one, out TribeGroup group);

            if (knownOne && group.Enemies.Any(enemy => Same(enemy, other)))
            {
                return true;
            }

            bool knownOther = _groups.TryGetValue(other, out TribeGroup theirs);

            if (knownOther && theirs.Enemies.Any(enemy => Same(enemy, one)))
            {
                return true;
            }

            if (knownOne && knownOther)
            {
                return false;
            }

            return LegacyAreEnemies(one, other);
        }

        public static void Reload()
        {
            lock (_sync)
            {
                Load(true);
            }
        }

        // ============================================================
        //  LOADING
        // ============================================================

        private static void EnsureLoaded()
        {
            if (_groups != null && DateTime.UtcNow < _nextCheck)
            {
                return;
            }

            lock (_sync)
            {
                if (_groups == null)
                {
                    Load(true);
                    return;
                }

                DateTime now = DateTime.UtcNow;

                if (now < _nextCheck)
                {
                    return;
                }

                _nextCheck = now + _checkInterval;

                string path = FilePath;

                if (!File.Exists(path))
                {
                    if (_written != DateTime.MinValue)
                    {
                        Load(false);
                    }

                    return;
                }

                if (File.GetLastWriteTimeUtc(path) != _written)
                {
                    Load(true);
                }
            }
        }

        private static void Load(bool report)
        {
            var groups = new Dictionary<string, TribeGroup>(
                StringComparer.OrdinalIgnoreCase);

            DateTime written = DateTime.MinValue;
            string source = "the built-in pairs";
            bool fromFile = false;

            string path = FilePath;

            if (File.Exists(path))
            {
                try
                {
                    written = File.GetLastWriteTimeUtc(path);

                    using JsonDocument document =
                        JsonDocument.Parse(File.ReadAllText(path));

                    JsonElement root = document.RootElement;

                    if (root.ValueKind == JsonValueKind.Object &&
                        root.TryGetProperty("groups", out JsonElement list) &&
                        list.ValueKind == JsonValueKind.Array)
                    {
                        fromFile = true;
                        source = "Data/" + FileName;

                        foreach (JsonElement entry in list.EnumerateArray())
                        {
                            if (entry.ValueKind != JsonValueKind.Object)
                            {
                                continue;
                            }

                            string name = Text(entry, "name");

                            if (name.Length == 0)
                            {
                                continue;
                            }

                            if (!groups.TryGetValue(name, out TribeGroup group))
                            {
                                group = new TribeGroup(name);
                                groups[name] = group;
                            }

                            string notes = Text(entry, "notes");

                            if (notes.Length > 0)
                            {
                                group.Notes = notes;
                            }

                            if (!entry.TryGetProperty("enemies", out JsonElement enemies) ||
                                enemies.ValueKind != JsonValueKind.Array)
                            {
                                continue;
                            }

                            foreach (JsonElement enemy in enemies.EnumerateArray())
                            {
                                string enemyName = enemy.ValueKind == JsonValueKind.String
                                    ? (enemy.GetString() ?? string.Empty).Trim()
                                    : string.Empty;

                                if (enemyName.Length > 0)
                                {
                                    group.Enemies.Add(enemyName);
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"[Tribes] Data/{FileName} could not be read: {ex.Message}");
                }
            }

            if (!fromFile)
            {
                foreach (string[] pair in _legacy)
                {
                    AddPair(groups, pair[0], pair[1]);
                }

                written = DateTime.MinValue;
            }

            //
            // Hostility is mutual. Declaring an enemy that has no entry
            // of its own creates one, and a group cannot hate itself.
            //
            foreach (TribeGroup group in groups.Values.ToArray())
            {
                foreach (string raw in group.Enemies.ToArray())
                {
                    string enemy = raw.Trim();

                    if (enemy.Length == 0 ||
                        string.Equals(enemy, group.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        group.Enemies.Remove(raw);
                        continue;
                    }

                    if (!groups.TryGetValue(enemy, out TribeGroup other))
                    {
                        other = new TribeGroup(enemy);
                        groups[enemy] = other;
                    }

                    if (!other.Enemies.Any(entry => Same(entry, group.Name)))
                    {
                        other.Enemies.Add(group.Name);
                    }
                }
            }

            foreach (TribeGroup group in groups.Values)
            {
                List<string> unique = group.Enemies
                    .Where(enemy => enemy.Trim().Length > 0)
                    .GroupBy(enemy => enemy.ToLowerInvariant())
                    .Select(entries => entries.First())
                    .ToList();

                group.Enemies.Clear();
                group.Enemies.AddRange(unique);
            }

            _groups = groups;
            _written = written;
            _nextCheck = DateTime.UtcNow + _checkInterval;

            if (report)
            {
                int links = groups.Values.Sum(group => group.Enemies.Count) / 2;

                Console.WriteLine(
                    $"[Tribes] {groups.Count} groups, {links} hostile pairs from {source}.");
            }
        }

        private static void AddPair(
            Dictionary<string, TribeGroup> groups,
            string one,
            string other)
        {
            if (!groups.TryGetValue(one, out TribeGroup first))
            {
                first = new TribeGroup(one);
                groups[one] = first;
            }

            if (!groups.TryGetValue(other, out TribeGroup second))
            {
                second = new TribeGroup(other);
                groups[other] = second;
            }

            if (!first.Enemies.Any(enemy => Same(enemy, other)))
            {
                first.Enemies.Add(other);
            }

            if (!second.Enemies.Any(enemy => Same(enemy, one)))
            {
                second.Enemies.Add(one);
            }
        }

        private static bool LegacyAreEnemies(string one, string other)
        {
            foreach (string[] pair in _legacy)
            {
                if (Same(pair[0], one) && Same(pair[1], other) ||
                    Same(pair[0], other) && Same(pair[1], one))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Same(string one, string other)
        {
            return string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
        }

        private static string Text(JsonElement entry, string name)
        {
            return entry.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.String
                ? (value.GetString() ?? string.Empty).Trim()
                : string.Empty;
        }
    }
}
