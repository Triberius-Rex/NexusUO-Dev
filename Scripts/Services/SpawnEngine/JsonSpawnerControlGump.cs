using System;
using System.Collections.Generic;
using System.Linq;
using Server;
using Server.Gumps;
using Server.Network;

namespace Server.Engines.JsonSpawner
{
    public class JsonSpawnerControlGump : Gump
    {
        private readonly Mobile _from;
        private readonly string _id;
        private readonly SpawnDefinition _def;
        private readonly JsonSpawnerProxy _proxy;

        private readonly int _page;
        private const int EntriesPerPage = 8;

        public JsonSpawnerControlGump(Mobile from, string id, SpawnDefinition def, int page = 0)
            : base(50, 50)
        {
            _from = from;
            _id = id;
            _def = def;
            _proxy = JsonSpawnerEngine.GetProxy(id);
            _page = Math.Max(0, page);

            Closable = true;
            Dragable = true;
            Resizable = false;

            BuildLayout();
        }

        private void BuildLayout()
        {
            AddPage(0);

            AddBackground(0, 0, 730, 600, 5054);

            AddLabel(20, 20, 1152, "Json Spawner Control Matrix");
            AddLabel(20, 40, 1152, $"Spawner Id: {_id}");

            //
            // Delay fields
            //

            AddLabel(20, 70, 1152, "Min Delay [Mins]:");
            AddImageTiled(160, 70, 60, 20, 0x24B2);
            AddTextEntry(
                162,
                72,
                56,
                16,
                0,
                1,
                _def.MinDelay.TotalMinutes.ToString("0"));

            AddLabel(240, 70, 1152, "Max Delay [Mins]:");
            AddImageTiled(360, 70, 60, 20, 0x24B2);
            AddTextEntry(
                362,
                72,
                56,
                16,
                0,
                2,
                _def.MaxDelay.TotalMinutes.ToString("0"));

            //
            // Progressive
            //

            AddLabel(20, 100, 1152, "Progressive Mode:");
            AddCheck(
                160,
                100,
                9721,
                9723,
                _def.IsProgressive,
                3);

            //
            // Radius
            //
            AddLabel(20, 130, 1152, "Spawn Radius:");

            AddImageTiled(
                160,
                130,
                60,
                20,
                0x24B2);

            AddTextEntry(
                162,
                132,
                56,
                16,
                0,
                4,
                _def.Radius.ToString());

            //
            // Home Range
            //
            AddLabel(240, 130, 1152, "Home Range:");

            AddImageTiled(
                360,
                130,
                60,
                20,
                0x24B2);

            AddTextEntry(
                362,
                132,
                56,
                16,
                0,
                5,
                _def.HomeRange.ToString());

            //
            // Home Range Relative
            //
            AddLabel(440, 130, 1152, "Relative:");

            AddCheck(
                520,
                130,
                9721,
                9723,
                _def.HomeRangeIsRelative,
                6);

            //
            // Pagination
            //

            AddButton(
                20,
                160,
                4017,
                4019,
                9000,
                GumpButtonType.Reply,
                0);

            AddLabel(
                60,
                160,
                1152,
                "Previous");

            AddButton(
                520,
                160,
                4017,
                4019,
                9001,
                GumpButtonType.Reply,
                0);

            AddLabel(
                560,
                160,
                1152,
                "Next");

            //
            // Header Row
            //

            AddLabel(20, 190, 1152, "Spawn Entries:");

            AddLabel(360, 190, 1152, "Min");
            AddLabel(430, 190, 1152, "Max");
            AddLabel(500, 190, 1152, "Live");
            AddLabel(560, 190, 1152, "Tier");
            AddLabel(640, 190, 1152, "Advance");

            int start = _page * EntriesPerPage;
            int end = Math.Min(
                start + EntriesPerPage,
                _def.SpawnEntries.Count);

            int y = 220;

            var state =
                JsonSpawnerEngine.GetActiveState(_id);

            for (int i = start; i < end; i++)
            {
                var entry = _def.SpawnEntries[i];

                int liveCount = 0;

                if (state != null)
                {
                    liveCount =
    state.LiveEntities.Count(
        entity =>
        {
            if (entity is Mobile mob)
            {
                return
                    !mob.Deleted &&
                    mob.GetType().Name.Equals(
                        entry.TemplateName,
                        StringComparison.OrdinalIgnoreCase);
            }

            if (entity is Item item)
            {
                return
                    !item.Deleted &&
                    item.GetType().Name.Equals(
                        entry.TemplateName,
                        StringComparison.OrdinalIgnoreCase);
            }

            return false;
        });
                }

                int liveHue;

                if (liveCount < entry.MinCount)
                {
                    liveHue = 53;      // Yellow
                }
                else if (liveCount > entry.MaxCount)
                {
                    liveHue = 33;      // Red
                }
                else
                {
                    liveHue = 68;      // Green
                }

                int tierRequirement =
                    _def.TierAdvancementKills.TryGetValue(
                        entry.Tier,
                        out var req)
                        ? req
                        : 0;

                //
                // Delete
                //

                AddButton(
                    20,
                    y,
                    4017,
                    4019,
                    6000 + i,
                    GumpButtonType.Reply,
                    0);

                AddLabel(
                    60,
                    y,
                    33,
                    "Del");

                //
                // Template
                //

                AddLabel(
                    100,
                    y,
                    1152,
                    "Template:");

                AddImageTiled(
                    170,
                    y,
                    170,
                    20,
                    0x24B2);

                AddTextEntry(
                    172,
                    y + 2,
                    166,
                    16,
                    0,
                    100 + i,
                    entry.TemplateName);

                //
                // Min
                //

                AddImageTiled(
                    355,
                    y,
                    40,
                    20,
                    0x24B2);

                AddTextEntry(
                    357,
                    y + 2,
                    36,
                    16,
                    0,
                    150 + i,
                    entry.MinCount.ToString());

                //
                // Max
                //

                AddImageTiled(
                    425,
                    y,
                    40,
                    20,
                    0x24B2);

                AddTextEntry(
                    427,
                    y + 2,
                    36,
                    16,
                    0,
                    200 + i,
                    entry.MaxCount.ToString());

                //
                // Live
                //

                AddLabel(
                    510,
                    y,
                    liveHue,
                    liveCount.ToString());

                //
                // Tier
                //

                AddImageTiled(
                    555,
                    y,
                    40,
                    20,
                    0x24B2);

                AddTextEntry(
                    557,
                    y + 2,
                    36,
                    16,
                    0,
                    300 + i,
                    entry.Tier.ToString());

                //
                // Advancement Requirement
                //

                AddImageTiled(
                    635,
                    y,
                    50,
                    20,
                    0x24B2);

                AddTextEntry(
                    637,
                    y + 2,
                    46,
                    16,
                    0,
                    500 + i,
                    tierRequirement.ToString());

                y += 25;
            }

            //
            // Bottom Buttons
            //

            AddButton(
                20,
                y + 10,
                4005,
                4007,
                10,
                GumpButtonType.Reply,
                0);

            AddLabel(
                60,
                y + 10,
                1152,
                "Apply Config Settings");

            AddButton(
                260,
                y + 10,
                4005,
                4007,
                12,
                GumpButtonType.Reply,
                0);

            AddLabel(
                300,
                y + 10,
                1152,
                "Add Entry");

            AddButton(
                20,
                y + 40,
                4005,
                4007,
                13,
                GumpButtonType.Reply,
                0);

            AddLabel(
                60,
                y + 40,
                1152,
                "Force Respawn");

            AddButton(
                20,
                y + 70,
                4017,
                4019,
                11,
                GumpButtonType.Reply,
                0);

            AddLabel(
                60,
                y + 70,
                33,
                "Delete Node (Full)");

            AddButton(
                20,
                y + 100,
                4001,
                4003,
                0,
                GumpButtonType.Reply,
                0);

            AddLabel(
                60,
                y + 100,
                1152,
                "Close");
        }

        public override void OnResponse(NetState sender, RelayInfo info)
        {
            int bid = info.ButtonID;

            if (bid == 0)
            {
                _from.SendMessage("Json spawner matrix closed.");
                return;
            }

            //
            // Pagination
            //
            if (bid == 9000)
            {
                int newPage = Math.Max(0, _page - 1);
                _from.SendGump(new JsonSpawnerControlGump(_from, _id, _def, newPage));
                return;
            }

            if (bid == 9001)
            {
                int maxPage = (_def.SpawnEntries.Count - 1) / EntriesPerPage;
                int newPage = Math.Min(maxPage, _page + 1);
                _from.SendGump(new JsonSpawnerControlGump(_from, _id, _def, newPage));
                return;
            }

            //
            // Delete Entry
            //
            if (bid >= 6000 && bid < 7000)
            {
                int index = bid - 6000;
                if (index >= 0 && index < _def.SpawnEntries.Count)
                {
                    _def.SpawnEntries.RemoveAt(index);
                    JsonSpawnerEngine.UpdateSpawnDefinition(_id, _def);
                    JsonSpawnerEngine.ForceSaveDatabase();

                    int maxPage = (_def.SpawnEntries.Count - 1) / EntriesPerPage;
                    int newPage = Math.Min(_page, maxPage);

                    _from.SendMessage("Entry deleted.");
                    _from.SendGump(new JsonSpawnerControlGump(_from, _id, _def, newPage));
                }
                return;
            }

            //
            // Add Tier
            //
            if (bid == 7000)
            {
                int newTier = _def.SpawnEntries.Count == 0
                    ? 1
                    : _def.SpawnEntries.Max(e => e.Tier) + 1;

                _def.TierAdvancementKills[newTier] = 0;

                JsonSpawnerEngine.UpdateSpawnDefinition(_id, _def);
                JsonSpawnerEngine.ForceSaveDatabase();

                _from.SendMessage($"Tier {newTier} added.");
                _from.SendGump(new JsonSpawnerControlGump(_from, _id, _def, _page));
                return;
            }

            //
            // Apply Settings
            //
            if (bid == 10)
            {
                HandleApplySettings(info);
                return;
            }

            //
            // Add Entry
            //
            if (bid == 12)
            {
                HandleAddEntry();
                return;
            }

            //
            // Force Respawn
            //
            if (bid == 13)
            {
                HandleForceRespawn();
                return;
            }

            //
            // Delete Node
            //
            if (bid == 11)
            {
                HandleDeleteNode();
                return;
            }
        }

        private void HandleApplySettings(RelayInfo info)
        {
            try
            {
                string minText =
                    info.GetTextEntry(1)?.Text ?? "5";

                string maxText =
                    info.GetTextEntry(2)?.Text ?? "10";

                string radiusText =
                    info.GetTextEntry(4)?.Text ??
                    _def.Radius.ToString();

                string homeRangeText =
                    info.GetTextEntry(5)?.Text ??
                    _def.HomeRange.ToString();

                double minMinutes =
                    Math.Max(
                        0,
                        double.Parse(minText));

                double maxMinutes =
                    Math.Max(
                        minMinutes,
                        double.Parse(maxText));

                bool progressive =
                    info.IsSwitched(3);

                int spawnRadius =
                    int.TryParse(
                        radiusText,
                        out var sr)
                        ? sr
                        : _def.Radius;

                int homeRange =
                    int.TryParse(
                        homeRangeText,
                        out var hr)
                        ? hr
                        : _def.HomeRange;

                bool homeRangeRelative =
                    info.IsSwitched(6);

                var updatedEntries =
                    new List<SpawnEntry>();

                for (int i = 0; i < _def.SpawnEntries.Count; i++)
                {
                    string template =
                        info.GetTextEntry(100 + i)?.Text ??
                        _def.SpawnEntries[i].TemplateName;

                    int minCount =
                        int.TryParse(
                            info.GetTextEntry(150 + i)?.Text,
                            out var mn)
                            ? mn
                            : _def.SpawnEntries[i].MinCount;

                    int maxCount =
                        int.TryParse(
                            info.GetTextEntry(200 + i)?.Text,
                            out var mc)
                            ? mc
                            : _def.SpawnEntries[i].MaxCount;

                    int tier =
                        int.TryParse(
                            info.GetTextEntry(300 + i)?.Text,
                            out var t)
                            ? t
                            : _def.SpawnEntries[i].Tier;

                    updatedEntries.Add(
                        new SpawnEntry(
                            template,
                            minCount,
                            maxCount,
                            tier));
                }

                var updated =
                    new SpawnDefinition
                    {
                        Id = _def.Id,
                        Map = _def.Map,
                        Location = _def.Location,

                        Radius = spawnRadius,

                        HomeRange = homeRange,
                        HomeRangeIsRelative =
                            homeRangeRelative,

                        MinDelay =
                            TimeSpan.FromMinutes(
                                minMinutes),

                        MaxDelay =
                            TimeSpan.FromMinutes(
                                maxMinutes),

                        IsProgressive =
                            progressive,

                        SpawnEntries =
                            updatedEntries,

                        TierAdvancementKills =
                            new Dictionary<int, int>()
                    };

                foreach (var tierGroup
                         in updatedEntries.GroupBy(
                             e => e.Tier))
                {
                    int tier =
                        tierGroup.Key;

                    string text =
                        info.GetTextEntry(500 + tier)?.Text ??
                        "0";

                    if (int.TryParse(
                            text,
                            out var req))
                    {
                        updated.TierAdvancementKills[tier] =
                            req;
                    }
                }

                JsonSpawnerEngine.UpdateSpawnDefinition(
                    _id,
                    updated);

                JsonSpawnerEngine.ForceSaveDatabase();

                _from.SendMessage(
                    "Json spawner configuration updated.");

                _from.SendGump(
                    new JsonSpawnerControlGump(
                        _from,
                        _id,
                        updated,
                        _page));
            }
            catch
            {
                _from.SendMessage(
                    "Invalid values entered. Please check your entries.");
            }
        }

        private void HandleAddEntry()
        {
            _def.SpawnEntries.Add(new SpawnEntry("NewTemplate", 1, 1, 1));
            JsonSpawnerEngine.UpdateSpawnDefinition(_id, _def);
            JsonSpawnerEngine.ForceSaveDatabase();

            int maxPage = (_def.SpawnEntries.Count - 1) / EntriesPerPage;
            int newPage = maxPage;

            _from.SendMessage("New spawn entry added.");
            _from.SendGump(new JsonSpawnerControlGump(_from, _id, _def, newPage));
        }

        private void HandleForceRespawn()
        {
            var state = JsonSpawnerEngine.GetActiveState(_id);
            if (state == null)
            {
                _from.SendMessage("Spawner state not found.");
                return;
            }

            foreach (var entity in state.LiveEntities.ToList())
            {
                if (entity is Mobile mob)
                {
                    mob.Delete();
                }
                else if (entity is Item item)
                {
                    item.Delete();
                }
            }

            foreach (var kv in JsonSpawnerEngine.Ownership.Where(k => k.Value.State == state).ToList())
            {
                if (kv.Key is Mobile m)
                    m.Delete();
                else if (kv.Key is Item it)
                    it.Delete();

                JsonSpawnerEngine.Ownership.Remove(kv.Key);
            }

            foreach (var e in state.Definition.SpawnEntries)
                e.CurrentCount = 0;

            state.KillsInCurrentTier = 0;

            JsonSpawnerEngine.SeedInitialWorld(state);

            JsonSpawnerEngine.ReconcileNode(_id);

            _from.SendMessage("Node respawned.");
            _from.SendGump(new JsonSpawnerControlGump(_from, _id, _def, _page));
        }

        private void HandleDeleteNode()
        {
            _from.SendMessage("Deleting node and unregistering...");

            JsonSpawnerEngine.DeleteNode(_id);

            if (_proxy != null && !_proxy.Deleted)
                _proxy.Delete();

            _from.SendMessage("Node fully deleted and unregistered.");
        }
    }
}
