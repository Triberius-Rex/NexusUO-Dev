// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Server;

namespace Server.Engines.JsonSpawner
{
    public class SpawnDefinition
    {
        //
        // Unique ID
        //
        public string Id { get; set; }

        //
        // Persisted map name
        //
        public string MapName { get; set; } = "Trammel";

        //
        // Runtime map reference
        //
        [JsonIgnore]
        public Map Map
        {
            get => ResolveMap(MapName);
            set => MapName = value?.Name ?? "Trammel";
        }

        //
        // Spawn center
        //
        public Point3D Location { get; set; }

        //
        // Spawn radius
        //
        public int Radius { get; set; }

        public int HomeRange { get; set; }

        public bool HomeRangeIsRelative { get; set; }

        //
        // Respawn timers
        //
        public TimeSpan MinDelay { get; set; }

        public TimeSpan MaxDelay { get; set; }

        //
        // Progressive mode
        //
        public bool IsProgressive { get; set; }

        //
        // "standard" or "invasion".
        //
        // An invasion node is the same spawner (entries, delays, tiers,
        // ownership, cleanup) with a route: the creatures it spawns march
        // the waypoints instead of wandering around the node. See
        // InvasionRoute and Documentation/invasion-spawners.md.
        //
        // The JSON shim below writes this only when it is not "standard",
        // so saving the database does not add route fields to every node.
        //
        private string _kind = "standard";

        [JsonIgnore]
        public string Kind
        {
            get => _kind;
            set => _kind = String.IsNullOrWhiteSpace(value) ? "standard" : value;
        }

        [JsonPropertyName("Kind")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string SerializedKind
        {
            get => String.Equals(_kind, "standard", StringComparison.OrdinalIgnoreCase)
                ? null
                : _kind;
            set => _kind = String.IsNullOrWhiteSpace(value) ? "standard" : value;
        }

        //
        // Waypoints, in order, on this node's own map. An empty route is
        // a normal spawner, whatever Kind says.
        //
        private List<Point3D> _route = new List<Point3D>();

        [JsonIgnore]
        public List<Point3D> Route
        {
            get => _route;
            set => _route = value ?? new List<Point3D>();
        }

        [JsonPropertyName("Route")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<Point3D> SerializedRoute
        {
            get => _route.Count == 0 ? null : _route;
            set => _route = value ?? new List<Point3D>();
        }

        //
        // Walk the route again after the last waypoint instead of
        // holding the destination.
        //
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool RoutePatrol { get; set; }

        //
        // Optional named route from Spawns/routes.json. When set, this
        // node uses that route's points instead of the inline Route list.
        // The route must be on this node's MapName.
        //
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string RouteId { get; set; }

        //
        // Optional event document (Encyclopedia/events/) started once when
        // a non-patrol routed column settles at its destination. Omitted
        // when null so nodes without one keep the old file shape.
        //
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string ArrivalEvent { get; set; }

        //
        // Optional event document started once when a routed force fails:
        // it abandons a waypoint, makes no route progress for FailureTimeout,
        // or a non-patrol column does not settle before that timeout. Omitted
        // when null so nodes without one keep the old file shape.
        //
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string FailureEvent { get; set; }

        //
        // How long a routed force may go without route progress before the
        // failure event starts. Zero (the default) uses the engine default of
        // five minutes. Omitted when zero so existing files do not change.
        //
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public TimeSpan FailureTimeout { get; set; }

        //
        // Proximity gate.
        //
        // -1 (the default) fills like any other node. A value of 0 or more
        // on a "kind": "proximity" node means the node stays inert until a
        // player is within this many tiles of Location. XmlSpawner's
        // ProximityRange maps onto this field; see
        // Documentation/spawn-engine.md.
        //
        public int TriggerRange { get; set; } = -1;

        //
        // Scheduled spawn window.
        //
        // Scheduled false is "open all the time", which is every node
        // written before the field existed. A scheduled node fills only
        // between ScheduleStart and ScheduleEnd (UTC), so a dungeon can be
        // open at night only. ScheduleRepeat moves the window forward by
        // ScheduleRepeatHours when it closes; a one-off node deletes
        // itself, its creatures and its marker instead. 0 for the period
        // means the default daily one, so an unscheduled node keeps no
        // period in the file.
        //
        // Every field is omitted when it holds its default, so the saved
        // file of a node without a schedule does not change.
        //
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Scheduled { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public DateTime ScheduleStart { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public DateTime ScheduleEnd { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool ScheduleRepeat { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public double ScheduleRepeatHours { get; set; }

        //
        // The unit the period counts in: "hour", "day", "week",
        // "month" or "year". Empty and "hour" both mean
        // ScheduleRepeatHours is the whole answer, which is what every
        // node written before the field existed holds, so an hours period
        // may stay fractional (0.25 is a quarter of an hour).
        //
        // The calendar units read ScheduleRepeatCount instead, because a
        // month is 28 to 31 days and a year is 365 or 366: adding 730
        // hours walks the window off its day of the month, while adding a
        // month keeps it.
        //
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public string ScheduleRepeatUnit { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int ScheduleRepeatCount { get; set; }

        //
        // Date rule: the Nth weekday of a month, so "the 3rd Tuesday of
        // every month" or "the 2nd weekend of November". It replaces the
        // period while it is set, and it needs a repeating window: a
        // one-off node derives nothing from it.
        //
        // Ordinal 0 means no rule. The weekday is a name (full or three
        // letters, or "weekend" for Saturday) and is empty when there is
        // no rule. Month 0 means every month. SpawnSchedule reads all
        // three; see Documentation/Engineering/spawn-engine.md.
        //
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int ScheduleRuleOrdinal { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public string ScheduleRuleWeekday { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int ScheduleRuleMonth { get; set; }

        //
        // Shape version of this node. 0 is "written before the field
        // existed", which is every node predating it; the loader stamps
        // the current version after migrating.
        //
        public int SchemaVersion { get; set; }

        //
        // Node-level total. Zero (the default, and every node written
        // before the field existed) means "no total": each entry fills
        // to its own MaxCount. A positive value turns the node into a
        // pool: the engine holds at most this many entities and draws
        // each free slot from the entries by SpawnEntry.Weight. That is
        // the XMLSpawner <MaxCount> shape - "3 alive from a pool of 19"
        // - which one-entry-one-creature could not express.
        //
        public int TotalCap { get; set; }

        //
        // Spawn entries
        //
        public List<SpawnEntry> SpawnEntries { get; set; }
            = new List<SpawnEntry>();

        //
        // Tier advancement requirements
        //
        public Dictionary<int, int> TierAdvancementKills { get; set; }
            = new Dictionary<int, int>();

        public SpawnDefinition()
        {
        }

        private static Map ResolveMap(string mapName)
        {
            switch ((mapName ?? string.Empty)
                .Trim()
                .ToLowerInvariant())
            {
                case "trammel":
                    return Map.Trammel;

                case "felucca":
                    return Map.Felucca;

                case "ilshenar":
                    return Map.Ilshenar;

                case "malas":
                    return Map.Malas;

                case "tokuno":
                case "tokuno islands":
                    return Map.Tokuno;

                case "termur":
                case "ter mur":
                    return Map.TerMur;

                default:
                    return Map.Trammel;
            }
        }

        //
        // Legacy binary serialization
        // Keep for compatibility
        //
        public void Serialize(GenericWriter writer)
        {
            writer.Write(3);

            writer.Write(Id);

            writer.Write(MapName);

            writer.Write(Location);

            writer.Write(Radius);

            writer.Write(HomeRange);

            writer.Write(HomeRangeIsRelative);

            writer.Write(MinDelay);

            writer.Write(MaxDelay);

            writer.Write(IsProgressive);

            writer.Write(SpawnEntries.Count);

            foreach (var entry in SpawnEntries)
            {
                entry.Serialize(writer);
            }

            writer.Write(TierAdvancementKills.Count);

            foreach (var kv in TierAdvancementKills)
            {
                writer.Write(kv.Key);
                writer.Write(kv.Value);
            }
        }

        public void Deserialize(GenericReader reader)
        {
            int version = reader.ReadInt();

            Id = reader.ReadString();

            if (version >= 2)
            {
                MapName = reader.ReadString();
            }
            else
            {
                Map map = reader.ReadMap();
                MapName = map?.Name ?? "Trammel";
            }                    

            Location = reader.ReadPoint3D();

            Radius = reader.ReadInt();

            if (version >= 3)
            {
                HomeRange = reader.ReadInt();
                HomeRangeIsRelative = reader.ReadBool();
            }
            else
            {
                HomeRange = Radius;
                HomeRangeIsRelative = false;
            }

            MinDelay = reader.ReadTimeSpan();

            MaxDelay = reader.ReadTimeSpan();

            IsProgressive = reader.ReadBool();

            int count = reader.ReadInt();

            SpawnEntries = new List<SpawnEntry>(count);

            for (int i = 0; i < count; i++)
            {
                var entry = new SpawnEntry();

                entry.Deserialize(reader);

                if (entry.SpawnArguments == null)
                {
                    entry.SpawnArguments =
                        new List<string>();
                }

                if (entry.MinCount <= 0)
                {
                    entry.MinCount = 1;
                }

                if (entry.MaxCount < entry.MinCount)
                {
                    entry.MaxCount = entry.MinCount;
                }

                SpawnEntries.Add(entry);
            }

            int tierCount = reader.ReadInt();

            TierAdvancementKills = new Dictionary<int, int>();

            for (int i = 0; i < tierCount; i++)
            {
                int tier = reader.ReadInt();
                int req = reader.ReadInt();

                TierAdvancementKills[tier] = req;
            }
        }
    }
}
