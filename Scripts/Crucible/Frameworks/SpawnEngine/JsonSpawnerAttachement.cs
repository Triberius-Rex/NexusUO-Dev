// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server;
using Server.Engines.XmlSpawner2;

namespace Server.Engines.JsonSpawner
{
    public class JsonSpawnerAttachment : XmlAttachment
    {
        // ============================================================
        //  OWNERSHIP
        // ============================================================

        //
        // Owning spawn node.
        //
        [CommandProperty(AccessLevel.GameMaster)]
        public string SpawnerId
        {
            get;
            set;
        }

        //
        // Unique spawn entry identifier.
        //
        // Allows multiple SpawnEntry records
        // to use the same template safely.
        //
        [CommandProperty(AccessLevel.GameMaster)]
        public string SpawnEntryId
        {
            get;
            set;
        }

        //
        // Human-readable template.
        //
        // Useful for debugging and recovery.
        //
        [CommandProperty(AccessLevel.GameMaster)]
        public string TemplateName
        {
            get;
            set;
        }

        //
        // Named route passed from the owning spawn node when this creature
        // was created. Null for a normal node or an inline invasion route.
        //
        [CommandProperty(AccessLevel.GameMaster)]
        public string RouteId { get; set; }

        // ============================================================
        //  ROUTE PROGRESS
        // ============================================================

        //
        // Index of the waypoint the creature is walking to, or
        // RouteIndexSettled when it finished a non-patrol route and
        // holds its ground. RouteIndexUnknown is the old value for a
        // creature saved before route progress was stored.
        //
        public const int RouteIndexUnknown = int.MinValue;
        public const int RouteIndexSettled = -1;
        public const int RouteLegWrap = -1;

        [CommandProperty(AccessLevel.GameMaster)]
        public int RouteIndex { get; set; } = RouteIndexUnknown;

        //
        // Face leg of the route the creature is on. 0 is the route's start
        // facet for every route written before facets were stored. RouteLegWrap
        // means a multi-facet patrol finished its last leg and waits for the
        // start facet again.
        //
        [CommandProperty(AccessLevel.GameMaster)]
        public int RouteLeg { get; set; }

        //
        // Increments when a creature reaches the end of its current leg.
        // Watcher runtime only; it lets a single-point patrol count a completed
        // lap as progress even though its local waypoint index resets to 0.
        //
        public int RouteProgressSeq { get; set; }

        //
        // Set once the owning node's arrival event was started or attempted
        // for this creature. Serialized so a shard restart does not fire the
        // same arrival again for a persisted column.
        //
        [CommandProperty(AccessLevel.GameMaster)]
        public bool ArrivalEventFired { get; set; }

        //
        // Set once the owning node's failure event was started or attempted
        // for this creature. Serialized so a shard restart does not fire the
        // same failure again for a persisted force.
        //
        [CommandProperty(AccessLevel.GameMaster)]
        public bool FailureEventFired { get; set; }

        // ============================================================
        //  CONSTRUCTION
        // ============================================================

        [Attachable]
        public JsonSpawnerAttachment()
        {
        }

        [Attachable]
        public JsonSpawnerAttachment(
            string spawnerId,
            string spawnEntryId,
            string templateName)
        {
            SpawnerId = spawnerId;
            SpawnEntryId = spawnEntryId;
            TemplateName = templateName;
        }

        public JsonSpawnerAttachment(
            ASerial serial)
            : base(serial)
        {
        }

        // ============================================================
        //  DISPLAY
        // ============================================================

        public override string OnIdentify(
            Mobile from)
        {
            return
                $"JsonSpawner [{TemplateName}] " +
                $"Node={SpawnerId}";
        }

        // ============================================================
        //  SERIALIZATION
        // ============================================================

        public override void Serialize(
            GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(6); // version

            writer.Write(SpawnerId);
            writer.Write(SpawnEntryId);
            writer.Write(TemplateName);
            writer.Write(RouteIndex);
            writer.Write(RouteId ?? string.Empty);
            writer.Write(ArrivalEventFired);
            writer.Write(FailureEventFired);
            writer.Write(RouteLeg);
            writer.Write(RouteProgressSeq);
        }

        public override void Deserialize(
            GenericReader reader)
        {
            base.Deserialize(reader);

            int version =
                reader.ReadInt();

            RouteIndex = RouteIndexUnknown;
            RouteId = null;
            ArrivalEventFired = false;
            FailureEventFired = false;
            RouteLeg = 0;
            RouteProgressSeq = 0;

            switch (version)
            {
                case 6:
                    {
                        SpawnerId =
                            reader.ReadString();

                        SpawnEntryId =
                            reader.ReadString();

                        TemplateName =
                            reader.ReadString();

                        RouteIndex =
                            reader.ReadInt();

                        string routeId =
                            reader.ReadString();

                        RouteId =
                            string.IsNullOrWhiteSpace(routeId)
                                ? null
                                : routeId;

                        ArrivalEventFired =
                            reader.ReadBool();

                        FailureEventFired =
                            reader.ReadBool();

                        RouteLeg =
                            reader.ReadInt();

                        RouteProgressSeq =
                            reader.ReadInt();

                        break;
                    }

                case 5:
                    {
                        SpawnerId =
                            reader.ReadString();

                        SpawnEntryId =
                            reader.ReadString();

                        TemplateName =
                            reader.ReadString();

                        RouteIndex =
                            reader.ReadInt();

                        string routeId =
                            reader.ReadString();

                        RouteId =
                            string.IsNullOrWhiteSpace(routeId)
                                ? null
                                : routeId;

                        ArrivalEventFired =
                            reader.ReadBool();

                        FailureEventFired =
                            reader.ReadBool();

                        break;
                    }

                case 4:
                    {
                        SpawnerId =
                            reader.ReadString();

                        SpawnEntryId =
                            reader.ReadString();

                        TemplateName =
                            reader.ReadString();

                        RouteIndex =
                            reader.ReadInt();

                        string routeId =
                            reader.ReadString();

                        RouteId =
                            string.IsNullOrWhiteSpace(routeId)
                                ? null
                                : routeId;

                        ArrivalEventFired =
                            reader.ReadBool();

                        break;
                    }

                case 3:
                    {
                        SpawnerId =
                            reader.ReadString();

                        SpawnEntryId =
                            reader.ReadString();

                        TemplateName =
                            reader.ReadString();

                        RouteIndex =
                            reader.ReadInt();

                        string routeId =
                            reader.ReadString();

                        RouteId =
                            string.IsNullOrWhiteSpace(routeId)
                                ? null
                                : routeId;

                        break;
                    }

                case 2:
                    {
                        SpawnerId =
                            reader.ReadString();

                        SpawnEntryId =
                            reader.ReadString();

                        TemplateName =
                            reader.ReadString();

                        RouteIndex =
                            reader.ReadInt();

                        break;
                    }

                case 1:
                    {
                        SpawnerId =
                            reader.ReadString();

                        SpawnEntryId =
                            reader.ReadString();

                        TemplateName =
                            reader.ReadString();

                        break;
                    }

                case 0:
                    {
                        SpawnerId =
                            reader.ReadString();

                        TemplateName =
                            reader.ReadString();

                        SpawnEntryId =
                            string.Empty;

                        break;
                    }
            }
        }
    }
}
