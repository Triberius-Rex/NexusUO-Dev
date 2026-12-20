// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using Server;
using Server.Gumps;
using Server.Items;

namespace Server.Engines.JsonSpawner
{
    public class JsonSpawnerProxy : Item
    {
        public string SpawnerId { get; private set; }

        public string DisplayName { get; private set; }

        private bool _syncing;
        private bool _initializing;

        [Constructable]
        public JsonSpawnerProxy()
            : base(0x023B)
        {
            Movable = false;
            Visible = false;

            SpawnerId =
                Guid.NewGuid().ToString();

            DisplayName =
                "New Spawn Node";

            Name =
                $"[JsonSpawner] {DisplayName}";
        }

        public JsonSpawnerProxy(
            string id,
            string displayName)
            : base(0x023B)
        {
            Movable = false;
            Visible = false;

            SpawnerId = id;

            DisplayName = displayName;

            Name =
                $"[JsonSpawner] {displayName}";
        }

        public JsonSpawnerProxy(
            Serial serial)
            : base(serial)
        {
        }

        public void BeginInitialization()
        {
            _initializing = true;
        }

        public void EndInitialization()
        {
            _initializing = false;
        }

        public override void OnMapChange()
        {
            base.OnMapChange();

            EnsureDefinitionExists();
        }

        public override void OnLocationChange(
            Point3D oldLocation)
        {
            base.OnLocationChange(oldLocation);

            if (_initializing)
                return;

            if (_syncing)
                return;

            if (Deleted)
                return;

            if (Map == null || Map == Map.Internal)
                return;

            EnsureDefinitionExists();

            if (!JsonSpawnerEngine.Definitions.TryGetValue(
                    SpawnerId,
                    out var def))
            {
                return;
            }

            try
            {
                _syncing = true;

                def.Location = Location;
                def.Map = Map;

                JsonSpawnerEngine.UpdateSpawnDefinition(
                    SpawnerId,
                    def);

                JsonSpawnerEngine.ForceSaveDatabase();
            }
            finally
            {
                _syncing = false;
            }
        }

        private void EnsureDefinitionExists()
        {
            if (Map == null || Map == Map.Internal)
                return;

            if (JsonSpawnerEngine.Definitions.ContainsKey(
                    SpawnerId))
            {
                return;
            }

            var def = new SpawnDefinition
             {
                Id = SpawnerId,
                Map = Map,
                Location = Location,

                Radius = 5,

                HomeRange = 5,
                HomeRangeIsRelative = false,

                MinDelay = TimeSpan.FromSeconds(30),

                MaxDelay = TimeSpan.FromSeconds(60),

                IsProgressive = false,

                SpawnEntries = new List<SpawnEntry>(),

                TierAdvancementKills = new Dictionary<int, int>()
             };


            JsonSpawnerEngine.UpdateSpawnDefinition(
                SpawnerId,
                def);

            JsonSpawnerEngine.ForceSaveDatabase();
        }

        public override void OnDoubleClick(
            Mobile from)
        {
            if (from.AccessLevel < AccessLevel.GameMaster)
            {
                from.SendMessage(
                    "You do not have access to this node.");

                return;
            }

            EnsureDefinitionExists();

            if (!JsonSpawnerEngine.Definitions.TryGetValue(
                    SpawnerId,
                    out var def))
            {
                from.SendMessage(
                    "Unable to locate definition.");

                return;
            }

            //
            // An invasion node opens its own panel: the route, the
            // start/stop pair and the waypoint buttons are what an
            // operator needs at the node, and the spawn editor is one
            // button away from it.
            //
            if (InvasionRoute.IsInvasion(def))
            {
                from.SendGump(
                    new InvasionGump(
                        from,
                        SpawnerId));

                return;
            }

            from.SendGump(
                new JsonSpawnerControlGump(
                    from,
                    SpawnerId,
                    def));
        }

        public override void OnDelete()
        {
            base.OnDelete();

            if (string.IsNullOrWhiteSpace(
                    SpawnerId))
            {
                return;
            }

            JsonSpawnerEngine.DeleteNode(
                SpawnerId);
        }

        public override void Serialize(
            GenericWriter writer)
        {
            base.Serialize(writer);

            writer.Write(1);

            writer.Write(
                SpawnerId);

            writer.Write(
                DisplayName);
        }

        public override void Deserialize(
            GenericReader reader)
        {
            base.Deserialize(reader);

            int version =
                reader.ReadInt();

            SpawnerId =
                reader.ReadString();

            DisplayName =
                reader.ReadString();

            Name =
                $"[JsonSpawner] {DisplayName}";

            Movable = false;

            Visible = false;
        }
    }
}
