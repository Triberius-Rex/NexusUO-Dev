// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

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

            AddBackground(0, 0, 830, 600, 5054);

            AddLabel(20, 20, 1152, "Json Spawner Control Matrix");
            AddLabel(20, 40, 1152, $"Spawner Id: {_id}");

            AddLabel(450, 40, 1152, "Route ID:");
            AddImageTiled(520, 40, 200, 20, 0x24B2);
            AddTextEntry(
                522,
                42,
                196,
                16,
                0,
                8,
                _def.RouteId ?? String.Empty);

            //
            // Delay fields
            //

            AddLabel(20, 70, 1152, "Min Delay [Secs]:");
            AddImageTiled(160, 70, 60, 20, 0x24B2);
            AddTextEntry(
                162,
                72,
                56,
                16,
                0,
                1,
                _def.MinDelay.TotalSeconds.ToString("0"));

            AddLabel(240, 70, 1152, "Max Delay [Secs]:");
            AddImageTiled(360, 70, 60, 20, 0x24B2);
            AddTextEntry(
                362,
                72,
                56,
                16,
                0,
                2,
                _def.MaxDelay.TotalSeconds.ToString("0"));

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
            // Live tier progress, so it is obvious whether the node
            // is advancing and how far the current tier has got.
            //
            var progressState =
                JsonSpawnerEngine.GetActiveState(_id);

            if (_def.IsProgressive)
            {
                int tier =
                    progressState == null
                        ? 1
                        : Math.Max(1, progressState.CurrentTier);

                int required =
                    _def.TierAdvancementKills != null &&
                    _def.TierAdvancementKills.TryGetValue(
                        tier,
                        out var kills)
                        ? kills
                        : 0;

                int progress =
                    progressState == null
                        ? 0
                        : progressState.KillsInCurrentTier;

                int tierCount =
                    _def.SpawnEntries
                        .Where(e => e != null)
                        .Select(e => e.Tier < 1 ? 1 : e.Tier)
                        .Distinct()
                        .Count();

                AddLabel(
                    200,
                    100,
                    68,
                    $"Tier {tier} of {tierCount}");

                //
                // Its own line between the Radius row and the entry header.
                // It used to sit at y=118, which ran into the Radius row at
                // y=130 and was hidden behind it.
                //
                AddLabel(
                    200,
                    154,
                    1152,
                    $"Tier {tier}: {progress}/{required} kills");
            }

            //
            // Scheduled spawn. The box is a button drawn on the check art,
            // not a gump switch: a switch only answers on a button press,
            // and pressing this one must open the window editor. It shows
            // a tick when the node has a window.
            //
            AddLabel(440, 100, 1152, "Scheduled Spawn:");

            AddButton(
                570,
                100,
                _def.Scheduled ? 9723 : 9721,
                _def.Scheduled ? 9721 : 9723,
                14,
                GumpButtonType.Reply,
                0);

            AddLabel(594, 100, 1152, "Set window");

            AddLabel(
                680,
                100,
                SpawnSchedule.HasWindow(_def)
                    ? (SpawnSchedule.IsOpen(_def, DateTime.UtcNow) ? 68 : 53)
                    : 1152,
                SpawnSchedule.Status(_def, DateTime.UtcNow));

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
            // Node total. 0 is "no total": every entry fills to its own
            // Max, which is how every node worked before the field existed.
            // A positive number makes the node a pool and each free slot is
            // drawn from the entries by the Weight column below.
            //
            AddLabel(600, 130, 1152, "Node Total:");

            AddImageTiled(
                700,
                130,
                50,
                20,
                0x24B2);

            AddTextEntry(
                702,
                132,
                46,
                16,
                0,
                7,
                _def.TotalCap.ToString());

            AddLabel(758, 130, 1152, "0 = none");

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

            AddLabel(310, 190, 1152, "Min");
            AddLabel(370, 190, 1152, "Max");
            AddLabel(440, 190, 1152, "Live");
            AddLabel(480, 190, 1152, "Tier");
            AddLabel(540, 190, 1152, "Advance");

            //
            // Weight only matters on a node with a Node Total, where the
            // entries compete for the same slots. It is harmless otherwise.
            //
            AddLabel(620, 190, 1152, "Weight");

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

                int liveCount =
                    JsonSpawnerEngine.CountAlive(state, entry);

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
                    130,
                    20,
                    0x24B2);

                AddTextEntry(
                    172,
                    y + 2,
                    126,
                    16,
                    0,
                    100 + i,
                    entry.TemplateName);

                //
                // Min
                //

                AddImageTiled(
                    310,
                    y,
                    40,
                    20,
                    0x24B2);

                AddTextEntry(
                    312,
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
                    370,
                    y,
                    40,
                    20,
                    0x24B2);

                AddTextEntry(
                    372,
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
                    445,
                    y,
                    liveHue,
                    liveCount.ToString());

                //
                // Tier
                //

                AddImageTiled(
                    480,
                    y,
                    40,
                    20,
                    0x24B2);

                AddTextEntry(
                    482,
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
                    550,
                    y,
                    50,
                    20,
                    0x24B2);

                AddTextEntry(
                    552,
                    y + 2,
                    46,
                    16,
                    0,
                    500 + i,
                    tierRequirement.ToString());

                //
                // Weight: how often this entry is drawn when the node has
                // a total. 0 means "unweighted" and counts as 1.
                //

                AddImageTiled(
                    630,
                    y,
                    40,
                    20,
                    0x24B2);

                AddTextEntry(
                    632,
                    y + 2,
                    36,
                    16,
                    0,
                    600 + i,
                    entry.Weight.ToString());

                //
                // Stack: one item of Min-Max amount when ticked, one item
                // of amount 1 per count when not. It is read on Apply with
                // the rest of the row, so toggling it does not throw away
                // the text entries being typed.
                //

                AddCheck(
                    700,
                    y + 2,
                    210,
                    211,
                    JsonSpawnerEngine.UsesStack(entry),
                    8000 + i);

                AddLabel(
                    722,
                    y,
                    1152,
                    "Stack");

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
                420,
                y + 10,
                4005,
                4007,
                7000,
                GumpButtonType.Reply,
                0);

            AddLabel(
                460,
                y + 10,
                1152,
                "Add Tier");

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
            // Schedule window
            //
            if (bid == 14)
            {
                _from.SendGump(
                    new JsonSpawnerScheduleGump(
                        _from,
                        _id,
                        _def));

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
                    info.GetTextEntry(1)?.Text ?? "30";

                string maxText =
                    info.GetTextEntry(2)?.Text ?? "60";

                string radiusText =
                    info.GetTextEntry(4)?.Text ??
                    _def.Radius.ToString();

                string homeRangeText =
                    info.GetTextEntry(5)?.Text ??
                    _def.HomeRange.ToString();

                double minSeconds =
                    Math.Max(
                        0,
                        double.Parse(minText));

                double maxSeconds =
                    Math.Max(
                        minSeconds,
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

                string routeId = _def.RouteId;
                string routeIdText =
                    info.GetTextEntry(8)?.Text?.Trim();

                if (String.IsNullOrWhiteSpace(routeIdText))
                {
                    routeId = null;
                }
                else if (SpawnRouteStore.TryGet(
                             routeIdText,
                             out var route) &&
                         route.Points != null &&
                         route.Points.Count > 0 &&
                         String.Equals(
                             route.MapName,
                             _def.MapName,
                             StringComparison.OrdinalIgnoreCase))
                {
                    routeId = route.Id;
                }
                else
                {
                    _from.SendMessage(
                        $"Route ID '{routeIdText}' is missing, empty, or on another map. Keeping '{_def.RouteId ?? "none"}'.");
                    routeId = _def.RouteId;
                }

                //
                // A blank or unreadable total keeps what the node already
                // has instead of silently uncapping it.
                //
                int totalCap =
                    int.TryParse(
                        info.GetTextEntry(7)?.Text,
                        out var tc)
                        ? Math.Max(0, tc)
                        : _def.TotalCap;

                //
                // Edit the existing entry objects in place. Rebuilding
                // them issues fresh EntryIds, which orphans every
                // creature the node already has in the world, and
                // drops its stack/arguments/properties.
                //
                var updatedEntries =
                    _def.SpawnEntries;

                int firstOnPage =
                    _page * EntriesPerPage;

                int lastOnPage =
                    Math.Min(
                        firstOnPage + EntriesPerPage,
                        updatedEntries.Count);

                for (int i = 0; i < updatedEntries.Count; i++)
                {
                    var entry = updatedEntries[i];

                    string template =
                        info.GetTextEntry(100 + i)?.Text;

                    if (!String.IsNullOrWhiteSpace(template))
                    {
                        entry.TemplateName = template.Trim();
                    }

                    if (int.TryParse(
                            info.GetTextEntry(150 + i)?.Text,
                            out var mn))
                    {
                        entry.MinCount = mn;
                    }

                    if (int.TryParse(
                            info.GetTextEntry(200 + i)?.Text,
                            out var mc))
                    {
                        entry.MaxCount = mc;
                    }

                    //
                    // Weight is a text entry per row, so a row on another
                    // page is not in the packet and keeps its value.
                    //
                    if (int.TryParse(
                            info.GetTextEntry(600 + i)?.Text,
                            out var wt))
                    {
                        entry.Weight = Math.Max(0, wt);
                    }

                    if (int.TryParse(
                            info.GetTextEntry(300 + i)?.Text,
                            out var t))
                    {
                        entry.Tier = t;
                    }

                    //
                    // The Stack switch only exists for the rows on screen,
                    // and a switch that is not in the packet reads false.
                    // Applying it to every entry would therefore clear the
                    // flag on every row of every other page.
                    //
                    if (i >= firstOnPage && i < lastOnPage)
                    {
                        //
                        // A tick on a template that cannot stack is
                        // ignored rather than stored: the engine would
                        // never honour it, and leaving it set would keep
                        // Min/Max looking like a pile size.
                        //
                        entry.SpawnAsStack =
                            info.IsSwitched(8000 + i) &&
                            JsonSpawnerEngine.CanStack(entry);
                    }

                    entry.Validate();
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
                            TimeSpan.FromSeconds(
                                minSeconds),

                        MaxDelay =
                            TimeSpan.FromSeconds(
                                maxSeconds),

                        IsProgressive =
                            progressive,

                        //
                        // The node total: 0 for "no total", otherwise the
                        // population the fill will hold and draw from.
                        //
                        TotalCap =
                            totalCap,

                        //
                        // This gump rebuilds the node from the fields it
                        // shows. The invasion fields are not among them,
                        // so they have to be carried across or opening
                        // the spawn editor would turn an invasion back
                        // into a plain spawner and drop its route.
                        //
                        Kind =
                            _def.Kind,

                        RouteId =
                            routeId,

                        //
                        // TriggerRange and SchemaVersion are carried for
                        // the same reason as Kind: the editor does not
                        // display them, and rebuilding without them would
                        // turn a proximity node into a plain one.
                        //
                        TriggerRange =
                            _def.TriggerRange,

                        //
                        // The schedule is set in its own gump, and this
                        // rebuild would clear it. Carry every field, or
                        // Apply Config Settings would unschedule the
                        // node it just edited.
                        //
                        Scheduled =
                            _def.Scheduled,

                        ScheduleStart =
                            _def.ScheduleStart,

                        ScheduleEnd =
                            _def.ScheduleEnd,

                        ScheduleRepeat =
                            _def.ScheduleRepeat,

                        ScheduleRepeatHours =
                            _def.ScheduleRepeatHours,

                        ScheduleRepeatUnit =
                            _def.ScheduleRepeatUnit,

                        ScheduleRepeatCount =
                            _def.ScheduleRepeatCount,

                        ScheduleRuleOrdinal =
                            _def.ScheduleRuleOrdinal,

                        ScheduleRuleWeekday =
                            _def.ScheduleRuleWeekday,

                        ScheduleRuleMonth =
                            _def.ScheduleRuleMonth,

                        SchemaVersion =
                            _def.SchemaVersion,

                        Route =
                            _def.Route == null
                                ? new List<Point3D>()
                                : new List<Point3D>(_def.Route),

                        RoutePatrol =
                            _def.RoutePatrol,

                        ArrivalEvent =
                            _def.ArrivalEvent,

                        FailureEvent =
                            _def.FailureEvent,

                        FailureTimeout =
                            _def.FailureTimeout,

                        SpawnEntries =
                            updatedEntries,

                        TierAdvancementKills =
                            new Dictionary<int, int>()
                    };

                //
                // The Advance column is laid out per row (500 + i), so
                // it must be read per row and stored against that
                // row's tier. Reading it by tier picked up whatever
                // row happened to be on screen and zeroed the rest.
                //
                for (int i = 0; i < updatedEntries.Count; i++)
                {
                    int tier = updatedEntries[i].Tier < 1
                        ? 1
                        : updatedEntries[i].Tier;

                    updated.TierAdvancementKills[tier] =
                        int.TryParse(
                            info.GetTextEntry(500 + i)?.Text,
                            out var req)
                            ? Math.Max(0, req)
                            : 0;
                }

                JsonSpawnerEngine.UpdateSpawnDefinition(
                    _id,
                    updated);

                //
                // Rebuild now: tier edits and the progressive flag only
                // take effect when the population is rebuilt.
                //
                JsonSpawnerEngine.RespawnNode(_id);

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

            //
            // Retire through the engine so the ownership record and the
            // world marker go first; otherwise the delete hook reads
            // these as looted spawns and queues replacements.
            //
            foreach (var entity in state.LiveEntities.ToList())
            {
                JsonSpawnerEngine.RetireEntity(entity);
            }

            foreach (var kv in JsonSpawnerEngine.Ownership.Where(k => k.Value.State == state).ToList())
            {
                JsonSpawnerEngine.RetireEntity(kv.Key);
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
