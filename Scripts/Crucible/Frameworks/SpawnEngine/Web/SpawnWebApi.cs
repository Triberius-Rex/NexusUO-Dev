// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Accounting;
using Server.Crucible.Content;
using Server.Crucible.Frameworks.Events;
using Server.Crucible.Frameworks.Prototyping;
using Server.Crucible.Kestrel;
using Server.Engines.JsonSpawner;
using Server.Network;

namespace Server.Crucible.Frameworks.Spawn.Web
{
    //
    // Web editor surface for the spawn engine.
    //
    // All world state is touched on the game thread so the
    // web UI can never race the spawn timers.
    //
    public sealed class SpawnWebApi : IKestrelApi
    {
        private const string Prefix = "/api/spawn/";

        private static readonly JsonSerializerOptions SerializerOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            };

        private static readonly string[] MapNames =
        {
            "Trammel",
            "Felucca",
            "Ilshenar",
            "Malas",
            "Tokuno",
            "TerMur"
        };

        private static string[] _templates;

        public string Name => "Spawn Engine API";

        public bool CanHandle(string path)
        {
            return path != null &&
                   path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public async Task HandleAsync(HttpContext context, string path)
        {
            string route = path.Substring(Prefix.Length);

            switch (route)
            {
                case "maps":
                    await WriteJson(context, await GetMapsAsync());
                    return;

                case "nodes":
                    await WriteJson(context, await GetNodesAsync(context));
                    return;

                case "node":
                    await HandleNodeAsync(context);
                    return;

                case "node/delete":
                    await DeleteNodeAsync(context);
                    return;

                case "node/move":
                    await MoveNodeAsync(context);
                    return;

                case "node/create":
                    await CreateNodeAsync(context);
                    return;

                case "node/copy":
                    await CopyNodeAsync(context);
                    return;

                case "routes":
                    await WriteJson(context, await GetRoutesAsync(context));
                    return;

                case "route":
                    await HandleRouteAsync(context);
                    return;

                case "route/point":
                    await HandleRoutePointAsync(context);
                    return;

                case "route/delete":
                    await HandleRouteDeleteAsync(context);
                    return;

                case "map.png":
                    await SendMapImageAsync(context);
                    return;

                case "character":
                    await WriteJson(context, await GetCharacterAsync(context));
                    return;

                case "character/goto":
                    await GotoCharacterAsync(context);
                    return;

                case "players":
                    await WriteJson(context, await GetPlayersAsync(context));
                    return;

                case "templates":
                    await WriteJson(context, GetTemplates(context));
                    return;

                case "regions":
                    await WriteJson(context, await GetRegionsAsync(context));
                    return;

                case "regions/export":
                    await WriteJson(context, await ExportRegionsAsync(context));
                    return;

                default:
                    await WriteJson(
                        context,
                        new { error = "Unknown spawn endpoint." },
                        404);
                    return;
            }
        }

        // ============================================================
        //  REGIONS
        // ============================================================

        //
        // The outlines the spawn manager draws, and the same per-region
        // counts the export files hold - both answered by SpawnRegions so
        // the map and the files cannot describe different splits.
        //
        private static Task<object> GetRegionsAsync(HttpContext context)
        {
            string mapName = CanonicalMap(context.Request.Query["map"]);

            return GameThread.Run<object>(() =>
            {
                try
                {
                    Map map = ResolveMap(mapName);

                    if (map == null)
                    {
                        return new { error = $"Unknown map '{mapName}'." };
                    }

                    SpawnRegions.Snapshot snapshot =
                        SpawnRegions.Describe(map, JsonSpawnerEngine.Definitions.Values);

                    //
                    // This line is what tells an empty overlay apart from a
                    // broken one: zero shapes here means the shard has no
                    // region geometry to draw, not that the browser failed.
                    //
                    // A cached answer is one the geometry has not changed for,
                    // so it prints nothing and a page left open on a four
                    // second refresh does not fill the console.
                    //
                    if (!snapshot.Cached)
                    {
                        Console.WriteLine(
                            $"[SpawnWebApi] Regions {mapName}: {snapshot.Regions.Count} shapes, " +
                            $"{snapshot.Unnamed} unnamed regions skipped, " +
                            $"{snapshot.Wilderness} unregioned nodes, default " +
                            $"'{(string.IsNullOrEmpty(snapshot.DefaultRegion) ? "(none)" : snapshot.DefaultRegion)}'");
                    }

                    return new
                    {
                        map = new
                        {
                            name = mapName,
                            width = map.Width,
                            height = map.Height
                        },
                        defaultRegion = snapshot.DefaultRegion,
                        unnamed = snapshot.Unnamed,
                        wilderness = snapshot.Wilderness,
                        regions = snapshot.Regions
                    };
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[SpawnWebApi] Regions {mapName} failed: {ex}");

                    return new { error = $"Region lookup failed: {ex.Message}" };
                }
            });
        }

        //
        // Writes Spawns/regions/<map>/<region>.json. The engine keeps reading
        // Spawns/all_spawns.json, so this is a mirror for authors, never a
        // second source of truth.
        //
        private static Task<object> ExportRegionsAsync(HttpContext context)
        {
            string mapName = CanonicalMap(context.Request.Query["map"]);

            return GameThread.Run<object>(() =>
            {
                Map map = ResolveMap(mapName);

                if (map == null)
                {
                    return new { error = $"Unknown map '{mapName}'." };
                }

                SpawnRegions.ExportResult result = SpawnRegions.Export(
                    map,
                    JsonSpawnerEngine.Definitions.Values,
                    Core.BaseDirectory);

                return new
                {
                    map = result.Map,
                    directory = result.Directory,
                    nodes = result.Nodes,
                    files = result.Files
                };
            });
        }

        // ============================================================
        //  MAPS
        // ============================================================

        private static Task<object> GetMapsAsync()
        {
            return GameThread.Run<object>(() =>
            {
                var maps = new List<object>();

                foreach (string name in MapNames)
                {
                    Map map = ResolveMap(name);

                    if (map == null)
                    {
                        continue;
                    }

                    int nodes =
                        JsonSpawnerEngine.Definitions.Values.Count(
                            d => string.Equals(
                                d.MapName,
                                name,
                                StringComparison.OrdinalIgnoreCase));

                    maps.Add(new
                    {
                        name,
                        width = map.Width,
                        height = map.Height,
                        nodes
                    });
                }

                return new { maps };
            });
        }

        // ============================================================
        //  NODES
        // ============================================================

        private static Task<object> GetNodesAsync(HttpContext context)
        {
            string mapName = CanonicalMap(context.Request.Query["map"]);

            return GameThread.Run<object>(() =>
            {
                Map map = ResolveMap(mapName);

                if (map == null)
                {
                    return new
                    {
                        error = $"Unknown map '{mapName}'."
                    };
                }

                var nodes = new List<NodeSummary>();

                foreach (SpawnDefinition definition in
                    JsonSpawnerEngine.Definitions.Values)
                {
                    if (!string.Equals(
                            definition.MapName,
                            mapName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    nodes.Add(new NodeSummary
                    {
                        Id = definition.Id,
                        RouteId = definition.RouteId,
                        X = definition.Location.X,
                        Y = definition.Location.Y,
                        Z = definition.Location.Z,
                        Radius = definition.Radius,
                        Entries = definition.SpawnEntries?.Count ?? 0,
                        Progressive = definition.IsProgressive,
                        Scheduled = definition.Scheduled,
                        ScheduleOpen = SpawnSchedule.IsOpen(definition, DateTime.UtcNow),
                        Templates = (definition.SpawnEntries ?? new List<SpawnEntry>())
                            .Where(e => e != null &&
                                        !String.IsNullOrWhiteSpace(e.TemplateName))
                            .Select(e => e.TemplateName.Trim())
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                            .ToArray()
                    });
                }

                nodes.Sort((a, b) => String.CompareOrdinal(a.Id, b.Id));

                return new
                {
                    map = new
                    {
                        name = mapName,
                        width = map.Width,
                        height = map.Height
                    },
                    nodes
                };
            });
        }

        private static async Task HandleNodeAsync(HttpContext context)
        {
            if (HttpMethods.IsPost(context.Request.Method))
            {
                NodeDetail detail = await ReadNodeAsync(context);

                if (detail == null)
                {
                    await WriteJson(
                        context,
                        new { error = "Malformed node payload." },
                        400);

                    return;
                }

                object result = await GameThread.Run(() => SaveNode(detail));

                await WriteJson(context, result);
                return;
            }

            string id = context.Request.Query["id"];

            if (String.IsNullOrWhiteSpace(id))
            {
                await WriteJson(
                    context,
                    new { error = "Missing node id." },
                    400);

                return;
            }

            object node = await GameThread.Run<object>(() => GetNode(id));

            if (node == null)
            {
                await WriteJson(
                    context,
                    new { error = $"Node '{id}' not found." },
                    404);

                return;
            }

            await WriteJson(context, node);
        }

        private static NodeDetail GetNode(string id)
        {
            if (!JsonSpawnerEngine.Definitions.TryGetValue(
                    id,
                    out SpawnDefinition definition))
            {
                return null;
            }

            var detail = new NodeDetail
            {
                Id = definition.Id,
                RouteId = definition.RouteId,
                ArrivalEvent = definition.ArrivalEvent,
                FailureEvent = definition.FailureEvent,
                FailureTimeoutSeconds = definition.FailureTimeout > TimeSpan.Zero
                    ? definition.FailureTimeout.TotalSeconds
                    : 0,
                Map = definition.MapName,
                X = definition.Location.X,
                Y = definition.Location.Y,
                Z = definition.Location.Z,
                Radius = definition.Radius,
                HomeRange = definition.HomeRange,
                HomeRangeIsRelative = definition.HomeRangeIsRelative,
                MinDelaySeconds = definition.MinDelay.TotalSeconds,
                MaxDelaySeconds = definition.MaxDelay.TotalSeconds,
                Progressive = definition.IsProgressive,
                TotalCap = definition.TotalCap,
                Scheduled = definition.Scheduled,
                ScheduleStart = UtcText(definition.ScheduleStart),
                ScheduleEnd = UtcText(definition.ScheduleEnd),
                ScheduleRepeat = definition.ScheduleRepeat,
                ScheduleRepeatHours = definition.ScheduleRepeatHours,
                ScheduleRepeatUnit = definition.ScheduleRepeatUnit,
                ScheduleRepeatCount = definition.ScheduleRepeatCount,
                ScheduleRuleOrdinal = definition.ScheduleRuleOrdinal,
                ScheduleRuleWeekday = definition.ScheduleRuleWeekday,
                ScheduleRuleMonth = definition.ScheduleRuleMonth,
                TierAdvancementKills = definition.TierAdvancementKills == null
                    ? new Dictionary<int, int>()
                    : new Dictionary<int, int>(definition.TierAdvancementKills),
                Entries = new List<EntryDetail>()
            };

            foreach (SpawnEntry entry in definition.SpawnEntries)
            {
                //
                // Kills to leave this entry's tier, from the node-wide
                // map. Shown per row because that is how the tier is
                // picked; written back to the same map on save.
                //
                int tier = entry.Tier < 1 ? 1 : entry.Tier;
                int kills = 0;

                if (definition.TierAdvancementKills != null &&
                    definition.TierAdvancementKills.TryGetValue(tier, out int required))
                {
                    kills = required;
                }

                detail.Entries.Add(new EntryDetail
                {
                    EntryId = entry.EntryId,
                    Template = entry.TemplateName,
                    Min = entry.MinCount,
                    Max = entry.MaxCount,
                    Weight = entry.Weight,
                    Tier = entry.Tier,
                    Kills = kills,
                    Stack = entry.SpawnAsStack,
                    Args = entry.SpawnArguments?.ToList()
                        ?? new List<string>(),
                    Properties = entry.Properties == null
                        ? new Dictionary<string, string>(
                            StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(
                            entry.Properties,
                            StringComparer.OrdinalIgnoreCase)
                });
            }

            return detail;
        }

        private static object SaveNode(NodeDetail detail)
        {
            if (!JsonSpawnerEngine.Definitions.TryGetValue(
                    detail.Id,
                    out SpawnDefinition definition))
            {
                return new
                {
                    ok = false,
                    error = $"Node '{detail.Id}' no longer exists."
                };
            }

            string mapName = CanonicalMap(detail.Map);
            Map map = ResolveMap(mapName);

            if (map == null)
            {
                return new
                {
                    ok = false,
                    error = $"Unknown map '{detail.Map}'."
                };
            }

            Point3D location = new Point3D(
                Math.Max(0, Math.Min(map.Width - 1, detail.X)),
                Math.Max(0, Math.Min(map.Height - 1, detail.Y)),
                detail.Z);

            string routeIdText = (detail.RouteId ?? String.Empty).Trim();
            string routeId = null;

            if (routeIdText.Length > 0)
            {
                if (!SpawnRouteStore.TryGet(routeIdText, out SpawnRoute route) ||
                    route.Points == null ||
                    route.Points.Count == 0)
                {
                    return new
                    {
                        ok = false,
                        error = $"Route '{routeIdText}' does not exist or has no points."
                    };
                }

                if (!String.Equals(
                        route.MapName,
                        mapName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return new
                    {
                        ok = false,
                        error = $"Route '{route.Id}' is on {route.MapName}, not {mapName}."
                    };
                }

                routeId = route.Id;
            }

            string arrivalEventText = (detail.ArrivalEvent ?? String.Empty).Trim();
            string arrivalEvent = null;

            if (arrivalEventText.Length > 0)
            {
                EventDefinition arrivalDefinition = EventDefinitions.IsValidId(arrivalEventText)
                    ? EventDefinitions.Load(arrivalEventText)
                    : null;

                if (arrivalDefinition == null)
                {
                    return new
                    {
                        ok = false,
                        error = $"Arrival event '{arrivalEventText}' is not in Encyclopedia/events/."
                    };
                }

                arrivalEvent = arrivalDefinition.Id;
            }

            string failureEventText = (detail.FailureEvent ?? String.Empty).Trim();
            string failureEvent = null;

            if (failureEventText.Length > 0)
            {
                EventDefinition failureDefinition = EventDefinitions.IsValidId(failureEventText)
                    ? EventDefinitions.Load(failureEventText)
                    : null;

                if (failureDefinition == null)
                {
                    return new
                    {
                        ok = false,
                        error = $"Failure event '{failureEventText}' is not in Encyclopedia/events/."
                    };
                }

                failureEvent = failureDefinition.Id;
            }

            //
            // Respawn delays are authored in seconds: a kill-to-respawn
            // cycle is measured against a one second queue tick.
            //
            double minSeconds = Math.Max(0, detail.MinDelaySeconds);
            double maxSeconds = Math.Max(minSeconds, detail.MaxDelaySeconds);

            //
            // Mutate in place so the active spawn state keeps
            // pointing at the same definition object.
            //
            definition.MapName = mapName;
            definition.RouteId = routeId;
            definition.ArrivalEvent = arrivalEvent;
            definition.FailureEvent = failureEvent;
            definition.FailureTimeout = detail.FailureTimeoutSeconds > 0
                ? TimeSpan.FromSeconds(detail.FailureTimeoutSeconds)
                : TimeSpan.Zero;
            definition.Location = location;
            definition.Radius = Math.Max(0, detail.Radius);
            definition.HomeRange = Math.Max(0, detail.HomeRange);
            definition.HomeRangeIsRelative = detail.HomeRangeIsRelative;
            definition.MinDelay = TimeSpan.FromSeconds(minSeconds);
            definition.MaxDelay = TimeSpan.FromSeconds(maxSeconds);
            definition.IsProgressive = detail.Progressive;

            //
            // The node total: 0 is "no total", any positive number is the
            // population the fill holds and draws from by entry weight.
            //
            definition.TotalCap = Math.Max(0, detail.TotalCap);

            //
            // The window. The page sends UTC; an empty window means the
            // node is not scheduled, which is the same state as a node that
            // predates the field, so all five go back to their defaults.
            //
            bool scheduled = detail.Scheduled;

            DateTime scheduleStart = DateTime.MinValue;
            DateTime scheduleEnd = DateTime.MinValue;
            bool scheduleRepeat = false;
            double repeatHours = 0.0;
            string repeatUnit = null;
            int repeatCount = 0;
            int ruleOrdinal = 0;
            string ruleWeekday = null;
            int ruleMonth = 0;

            if (scheduled)
            {
                if (!TryParseUtc(detail.ScheduleStart, out scheduleStart) ||
                    !TryParseUtc(detail.ScheduleEnd, out scheduleEnd))
                {
                    return new
                    {
                        ok = false,
                        error = "A scheduled node needs a start and an end."
                    };
                }

                if (scheduleEnd <= scheduleStart)
                {
                    return new
                    {
                        ok = false,
                        error = "The window must end after it starts."
                    };
                }

                scheduleRepeat = detail.ScheduleRepeat;

                if (scheduleRepeat)
                {
                    //
                    // A date rule is the more specific answer, so it
                    // takes the repeat and the period is not stored
                    // beside it.
                    //
                    if (detail.ScheduleRuleOrdinal > 0)
                    {
                        if (detail.ScheduleRuleOrdinal > 5)
                        {
                            return new
                            {
                                ok = false,
                                error = "The rule ordinal must be 1 to 5."
                            };
                        }

                        if (!SpawnSchedule.TryParseWeekday(
                                detail.ScheduleRuleWeekday,
                                out _))
                        {
                            return new
                            {
                                ok = false,
                                error = "A date rule needs a weekday, such as tuesday or weekend."
                            };
                        }

                        if (detail.ScheduleRuleMonth < 0 ||
                            detail.ScheduleRuleMonth > 12)
                        {
                            return new
                            {
                                ok = false,
                                error = "The rule month must be 0 for every month, or 1 to 12."
                            };
                        }

                        ruleOrdinal = detail.ScheduleRuleOrdinal;
                        ruleWeekday = detail.ScheduleRuleWeekday.Trim();
                        ruleMonth = detail.ScheduleRuleMonth;
                    }
                    else
                    {
                        string unit = SpawnSchedule.NormalizeUnit(detail.ScheduleRepeatUnit);

                        if (unit == SpawnSchedule.UnitHour)
                        {
                            repeatHours = detail.ScheduleRepeatHours;

                            if (repeatHours <= 0.0)
                            {
                                return new
                                {
                                    ok = false,
                                    error = "An hours period must be a number of hours above 0."
                                };
                            }
                        }
                        else
                        {
                            repeatCount = detail.ScheduleRepeatCount;

                            if (repeatCount < 1)
                            {
                                return new
                                {
                                    ok = false,
                                    error = $"A {unit} period needs a count of 1 or more."
                                };
                            }

                            repeatUnit = unit;
                        }
                    }
                }
            }

            definition.Scheduled = scheduled;
            definition.ScheduleStart = scheduleStart;
            definition.ScheduleEnd = scheduleEnd;
            definition.ScheduleRepeat = scheduleRepeat;
            definition.ScheduleRepeatHours = repeatHours;
            definition.ScheduleRepeatUnit = repeatUnit;
            definition.ScheduleRepeatCount = repeatCount;
            definition.ScheduleRuleOrdinal = ruleOrdinal;
            definition.ScheduleRuleWeekday = ruleWeekday;
            definition.ScheduleRuleMonth = ruleMonth;

            definition.SpawnEntries = MergeEntries(
                definition,
                detail.Entries);

            //
            // Tier advancement is stored once per tier, keyed off the
            // entries the editor just saved. Zero (or absent) means the
            // node stays in that tier, which is what GetRequiredKills
            // already expects.
            //
            var tierKills = new Dictionary<int, int>();

            foreach (EntryDetail entry in detail.Entries ?? new List<EntryDetail>())
            {
                if (entry == null)
                {
                    continue;
                }

                int tier = entry.Tier < 1 ? 1 : entry.Tier;

                if (entry.Kills > 0)
                {
                    tierKills[tier] = entry.Kills;
                }
            }

            definition.TierAdvancementKills = tierKills;

            JsonSpawnerEngine.MoveProxyObject(detail.Id, location, map);

            //
            // Force a full respawn: the node rebuilds its population
            // from the edited entries, so nothing stale is left
            // behind and new entries appear immediately.
            //
            int removed = JsonSpawnerEngine.RespawnNode(detail.Id);

            //
            // The editor mutates the definition in place, so tell the
            // content registry before the node is saved.
            //
            SpawnContentSource.Refresh(definition);

            bool queued = JsonSpawnerEngine.ForceSaveDatabase();

            Console.WriteLine(
                $"[SpawnWebApi] Saved node '{detail.Id}' " +
                $"(map={mapName}, {location}, " +
                $"entries={definition.SpawnEntries.Count}, " +
                $"removed={removed})");

            return new
            {
                ok = true,
                id = detail.Id,
                entries = definition.SpawnEntries.Count,
                respawned = removed,
                queued,
                message = queued
                    ? "Spawn node saved and respawned."
                    : "Spawn node updated in memory, but the shard did not write " +
                      "Spawns/all_spawns.json because the file changed on disk. " +
                      "Run [JsonReload to adopt that file or [JsonSave to overwrite it."
            };
        }

        //
        // Reuse existing entries by id so the counts and the
        // attachments already in the world keep pointing at the same
        // entry objects; replacing them blinds the engine to the
        // creatures it has already spawned.
        //
        private static List<SpawnEntry> MergeEntries(
            SpawnDefinition definition,
            List<EntryDetail> source)
        {
            var existing = new Dictionary<string, SpawnEntry>(
                StringComparer.OrdinalIgnoreCase);

            if (definition.SpawnEntries != null)
            {
                foreach (SpawnEntry old in definition.SpawnEntries)
                {
                    if (old != null &&
                        !String.IsNullOrWhiteSpace(old.EntryId))
                    {
                        existing[old.EntryId] = old;
                    }
                }
            }

            var entries = new List<SpawnEntry>();
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            foreach (EntryDetail item in source ?? new List<EntryDetail>())
            {
                if (item == null ||
                    String.IsNullOrWhiteSpace(item.Template))
                {
                    continue;
                }

                string entryId = String.IsNullOrWhiteSpace(item.EntryId)
                    ? Guid.NewGuid().ToString()
                    : item.EntryId.Trim();

                if (!seen.Add(entryId))
                {
                    entryId = Guid.NewGuid().ToString();
                    seen.Add(entryId);
                }

                if (!existing.TryGetValue(entryId, out SpawnEntry entry))
                {
                    entry = new SpawnEntry { EntryId = entryId };
                }

                entry.EntryId = entryId;
                entry.TemplateName = item.Template.Trim();
                entry.MinCount = Math.Max(1, item.Min);
                entry.MaxCount = Math.Max(1, item.Max);
                entry.Weight = Math.Max(0, item.Weight);
                entry.Tier = item.Tier < 1 ? 1 : item.Tier;
                //
                // The same safeguard as the gump: a template that cannot
                // stack ignores the tick, so a stale page cannot save a
                // flag the engine would refuse to honour.
                //
                entry.SpawnAsStack =
                    item.Stack &&
                    JsonSpawnerEngine.CanStack(entry);
                entry.SpawnArguments = item.Args ?? new List<string>();
                entry.Properties = item.Properties == null
                    ? new Dictionary<string, string>(
                        StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(
                        item.Properties,
                        StringComparer.OrdinalIgnoreCase);

                if (entry.MaxCount < entry.MinCount)
                {
                    entry.MaxCount = entry.MinCount;
                }

                entries.Add(entry);
            }

            return entries;
        }

        private static async Task DeleteNodeAsync(HttpContext context)
        {
            string id = context.Request.Query["id"];

            if (String.IsNullOrWhiteSpace(id))
            {
                await WriteJson(
                    context,
                    new { error = "Missing node id." },
                    400);

                return;
            }

            object result = await GameThread.Run<object>(() =>
            {
                if (!JsonSpawnerEngine.Definitions.ContainsKey(id))
                {
                    return new
                    {
                        ok = false,
                        error = $"Node '{id}' not found."
                    };
                }

                JsonSpawnerProxy proxy = JsonSpawnerEngine.GetProxy(id);

                JsonSpawnerEngine.DeleteNode(id);

                if (proxy != null && !proxy.Deleted)
                {
                    proxy.Delete();
                }

                return new
                {
                    ok = true,
                    message = $"Node '{id}' deleted."
                };
            });

            await WriteJson(context, result);
        }

        // ============================================================
        //  MOVE / CREATE
        // ============================================================

        private static async Task MoveNodeAsync(HttpContext context)
        {
            MoveNodeRequest request =
                await ReadJsonAsync<MoveNodeRequest>(context);

            if (request == null ||
                String.IsNullOrWhiteSpace(request.Id))
            {
                await WriteJson(
                    context,
                    new { error = "Malformed move payload." },
                    400);

                return;
            }

            object result = await GameThread.Run(() => MoveNode(request));

            await WriteJson(context, result);
        }

        private static object MoveNode(MoveNodeRequest request)
        {
            if (!JsonSpawnerEngine.Definitions.TryGetValue(
                    request.Id,
                    out SpawnDefinition definition))
            {
                return new
                {
                    ok = false,
                    error = $"Node '{request.Id}' no longer exists."
                };
            }

            string mapName = String.IsNullOrWhiteSpace(request.Map)
                ? definition.MapName
                : CanonicalMap(request.Map);

            Map map = ResolveMap(mapName);

            if (map == null)
            {
                return new
                {
                    ok = false,
                    error = $"Unknown map '{request.Map}'."
                };
            }

            if (!String.IsNullOrWhiteSpace(definition.RouteId) &&
                SpawnRouteStore.TryGet(definition.RouteId, out SpawnRoute moveRoute) &&
                moveRoute != null &&
                !String.Equals(
                    moveRoute.MapName,
                    mapName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return new
                {
                    ok = false,
                    error = $"Route '{moveRoute.Id}' is on {moveRoute.MapName}, not {mapName}. Clear or change the node's Route ID first."
                };
            }

            int x = Math.Max(0, Math.Min(map.Width - 1, request.X));
            int y = Math.Max(0, Math.Min(map.Height - 1, request.Y));
            int preferredZ = request.Z ?? definition.Location.Z;

            //
            // Dragging a pin onto a hill or into a building must not
            // leave the node buried below the surface.
            //
            Point3D location = new Point3D(
                x,
                y,
                TileValidator.ResolveSurfaceHeight(map, x, y, preferredZ));

            definition.MapName = mapName;
            definition.Location = location;

            JsonSpawnerEngine.MoveProxyObject(
                request.Id,
                location,
                map);

            //
            // Rebuild the node where the pin now sits so its
            // creatures follow it instead of clinging to the old
            // location.
            //
            JsonSpawnerEngine.RespawnNode(request.Id);

            SpawnContentSource.Refresh(definition);

            bool queued = JsonSpawnerEngine.ForceSaveDatabase();

            Console.WriteLine(
                $"[SpawnWebApi] Moved node '{request.Id}' " +
                $"to {location} on {mapName}");

            return new
            {
                ok = true,
                id = request.Id,
                map = mapName,
                x = location.X,
                y = location.Y,
                z = location.Z,
                queued,
                message = queued
                    ? $"Node moved to {location} on {mapName} and respawned."
                    : "Node moved in memory, but the shard did not write " +
                      "Spawns/all_spawns.json because the file changed on disk. " +
                      "Run [JsonReload to adopt that file or [JsonSave to overwrite it."
            };
        }

        private static async Task CreateNodeAsync(HttpContext context)
        {
            CreateNodeRequest request =
                await ReadJsonAsync<CreateNodeRequest>(context);

            if (request == null)
            {
                await WriteJson(
                    context,
                    new { error = "Malformed node payload." },
                    400);

                return;
            }

            object result = await GameThread.Run(() => CreateNode(request));

            await WriteJson(context, result);
        }

        private static object CreateNode(CreateNodeRequest request)
        {
            string mapName = CanonicalMap(request.Map);
            Map map = ResolveMap(mapName);

            if (map == null)
            {
                return new
                {
                    ok = false,
                    error = $"Unknown map '{request.Map}'."
                };
            }

            int x = Math.Max(0, Math.Min(map.Width - 1, request.X));
            int y = Math.Max(0, Math.Min(map.Height - 1, request.Y));

            //
            // Placing a pin uses tile validation so the node sits on
            // the walkable surface instead of at an assumed z of 0.
            //
            Point3D location = new Point3D(
                x,
                y,
                TileValidator.ResolveSurfaceHeight(map, x, y, request.Z));

            string id = Guid.NewGuid().ToString();

            JsonSpawnerEngine.CreateNode(
                id,
                location,
                map,
                request.Radius <= 0 ? 10 : request.Radius);

            Console.WriteLine(
                $"[SpawnWebApi] Created node '{id}' " +
                $"at {location} on {mapName}");

            return new
            {
                ok = true,
                id,
                map = mapName,
                x = location.X,
                y = location.Y,
                z = location.Z,
                queued = !JsonSpawnerEngine.DatabaseWriteBlocked,
                message = $"Node created at {location} on {mapName}."
            };
        }

        //
        // A copy is a new node, not a second reference to the same one:
        // new id, new EntryIds, its own state and its own population.
        // The source is only read, so a node can be copied while it is
        // partway through a progressive run.
        //
        private static async Task CopyNodeAsync(HttpContext context)
        {
            CopyNodeRequest request =
                await ReadJsonAsync<CopyNodeRequest>(context);

            if (request == null ||
                String.IsNullOrWhiteSpace(request.Id))
            {
                await WriteJson(
                    context,
                    new { error = "Malformed copy payload." },
                    400);

                return;
            }

            object result = await GameThread.Run(() => CopyNode(request));

            await WriteJson(context, result);
        }

        private static object CopyNode(CopyNodeRequest request)
        {
            if (!JsonSpawnerEngine.Definitions.TryGetValue(
                    request.Id,
                    out SpawnDefinition source))
            {
                return new
                {
                    ok = false,
                    error = $"Node '{request.Id}' no longer exists."
                };
            }

            string mapName = String.IsNullOrWhiteSpace(request.Map)
                ? source.MapName
                : CanonicalMap(request.Map);

            Map map = ResolveMap(mapName);

            if (map == null)
            {
                return new
                {
                    ok = false,
                    error = $"Unknown map '{request.Map}'."
                };
            }

            if (!request.X.HasValue || !request.Y.HasValue)
            {
                return new
                {
                    ok = false,
                    error = "A copy needs a place to land."
                };
            }

            int x = Math.Max(0, Math.Min(map.Width - 1, request.X.Value));
            int y = Math.Max(0, Math.Min(map.Height - 1, request.Y.Value));

            //
            // The click point goes through the same surface check a
            // dragged pin gets, so a copy dropped on a hill sits on it
            // instead of inside it.
            //
            Point3D location = new Point3D(
                x,
                y,
                TileValidator.ResolveSurfaceHeight(
                    map,
                    x,
                    y,
                    request.Z ?? source.Location.Z));

            string id = Guid.NewGuid().ToString();

            SpawnDefinition copy = JsonSpawnerEngine.CopyNode(
                request.Id,
                id,
                location,
                map);

            if (copy == null)
            {
                return new
                {
                    ok = false,
                    error = $"Node '{request.Id}' could not be copied."
                };
            }

            Console.WriteLine(
                $"[SpawnWebApi] Copied node '{request.Id}' to '{id}' " +
                $"at {location} on {mapName} " +
                $"({copy.SpawnEntries.Count} entries)");

            return new
            {
                ok = true,
                id,
                source = request.Id,
                map = mapName,
                x = location.X,
                y = location.Y,
                z = location.Z,
                entries = copy.SpawnEntries.Count,
                queued = !JsonSpawnerEngine.DatabaseWriteBlocked,
                message = $"Copied '{request.Id}' to {location} on {mapName} " +
                          $"as a new node with {copy.SpawnEntries.Count} entries."
            };
        }

        // ============================================================
        //  ROUTES
        // ============================================================

        private static Task<object> GetRoutesAsync(HttpContext context)
        {
            string mapName = CanonicalMap(context.Request.Query["map"]);

            return GameThread.Run<object>(() =>
            {
                Map map = ResolveMap(mapName);

                if (map == null)
                {
                    return new
                    {
                        error = $"Unknown map '{mapName}'."
                    };
                }

                bool includeAll =
                    String.Equals(context.Request.Query["all"], "1", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(context.Request.Query["all"], "true", StringComparison.OrdinalIgnoreCase);
                IEnumerable<SpawnRoute> source = includeAll
                    ? SpawnRouteStore.All()
                    : SpawnRouteStore.ForMap(mapName);
                var routes = source
                    .Select(route => new
                    {
                        id = route.Id,
                        map = route.MapName,
                        maps = route.MapNames(),
                        points = (route.Points ?? new List<SpawnRoutePoint>())
                            .Select((point, index) => new RoutePoint
                            {
                                X = point.X,
                                Y = point.Y,
                                Z = point.Z,
                                Map = route.PointMapAt(index)
                            })
                            .ToList()
                    })
                    .ToList();

                return new
                {
                    map = new
                    {
                        name = mapName,
                        width = map.Width,
                        height = map.Height
                    },
                    routes
                };
            });
        }

        private static async Task HandleRouteAsync(HttpContext context)
        {
            if (!HttpMethods.IsPost(context.Request.Method))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use POST to save a route." },
                    405);

                return;
            }

            RoutePayload request = await ReadJsonAsync<RoutePayload>(context);

            if (request == null)
            {
                await WriteJson(
                    context,
                    new { error = "Malformed route payload." },
                    400);

                return;
            }

            object result = await GameThread.Run(() => SaveRoute(request));

            await WriteJson(context, result);
        }

        private static object SaveRoute(RoutePayload request)
        {
            if (request == null || !SpawnRouteStore.IsValidId(request.Id))
            {
                return new
                {
                    ok = false,
                    error = "Route id must be 1 to 64 letters, numbers, dashes or underscores."
                };
            }

            string id = request.Id.Trim();
            string mapName = CanonicalMap(request.Map);
            Map map = ResolveMap(mapName);

            if (map == null || map == Map.Internal)
            {
                return new
                {
                    ok = false,
                    error = $"Unknown map '{request.Map}'."
                };
            }

            List<RoutePoint> requestPoints =
                request.Points ?? new List<RoutePoint>();

            if (requestPoints.Count > SpawnRouteStore.MaxPoints)
            {
                return new
                {
                    ok = false,
                    error = $"A route can hold at most {SpawnRouteStore.MaxPoints} points."
                };
            }

            var points = new List<SpawnRoutePoint>(requestPoints.Count);

            foreach (RoutePoint point in requestPoints)
            {
                if (point == null)
                {
                    continue;
                }

                string pointMapName = String.IsNullOrWhiteSpace(point.Map)
                    ? mapName
                    : SpawnRouteStore.NormalizeMapName(point.Map);
                Map pointMap = ResolveMap(pointMapName);

                if (pointMap == null || pointMap == Map.Internal)
                {
                    return new
                    {
                        ok = false,
                        error = $"Unknown map '{point.Map}' at pin {points.Count + 1}."
                    };
                }

                int x = Math.Max(0, Math.Min(pointMap.Width - 1, point.X));
                int y = Math.Max(0, Math.Min(pointMap.Height - 1, point.Y));
                int z = TileValidator.ResolveSurfaceHeight(
                    pointMap,
                    x,
                    y,
                    point.Z);

                points.Add(
                    new SpawnRoutePoint(
                        new Point3D(x, y, z),
                        SpawnRouteStore.StoredMapName(mapName, pointMapName)));
            }

            if (points.Count > 0 &&
                !String.Equals(
                    SpawnRouteStore.NormalizeMapName(points[0].MapName) ?? mapName,
                    mapName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return new
                {
                    ok = false,
                    error = $"Pin 1 must be on start map {mapName}."
                };
            }

            string previousId = (request.PreviousId ?? String.Empty).Trim();
            bool renaming = previousId.Length > 0 &&
                !String.Equals(previousId, id, StringComparison.OrdinalIgnoreCase);
            SpawnRoute existing = null;

            if (renaming)
            {
                if (!SpawnRouteStore.TryGet(previousId, out existing) ||
                    existing == null)
                {
                    return new
                    {
                        ok = false,
                        error = $"Route '{previousId}' no longer exists."
                    };
                }

                if (SpawnRouteStore.TryGet(id, out _))
                {
                    return new
                    {
                        ok = false,
                        error = $"Route id '{id}' already exists."
                    };
                }
            }
            else
            {
                SpawnRouteStore.TryGet(id, out existing);
            }

            if (existing != null &&
                !String.Equals(
                    existing.MapName,
                    mapName,
                    StringComparison.OrdinalIgnoreCase))
            {
                foreach (SpawnDefinition definition in JsonSpawnerEngine.Definitions.Values)
                {
                    if (definition != null &&
                        String.Equals(
                            definition.RouteId,
                            existing.Id,
                            StringComparison.OrdinalIgnoreCase) &&
                        !String.Equals(
                            definition.MapName,
                            mapName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return new
                        {
                            ok = false,
                            error = $"Route '{existing.Id}' is used by node '{definition.Id}' on {definition.MapName}. Clear its Route ID before changing the route map."
                        };
                    }
                }
            }

            string previousMap = existing == null ? mapName : existing.MapName;
            bool geometryChanged = existing == null ||
                !SameRoutePoints(
                    existing.Points,
                    previousMap,
                    points,
                    mapName);

            if (renaming)
            {
                SpawnRouteStore.Remove(existing.Id);
                existing.Id = id;
            }
            else if (existing == null)
            {
                existing = new SpawnRoute
                {
                    Id = id
                };
            }

            existing.MapName = mapName;
            existing.Points = points;
            SpawnRouteStore.Put(existing);

            bool saved = SpawnRouteStore.Save();
            bool databaseDirty = false;
            int redirected = 0;

            foreach (SpawnDefinition definition in JsonSpawnerEngine.Definitions.Values.ToList())
            {
                if (definition == null)
                {
                    continue;
                }

                if (renaming &&
                    String.Equals(
                        definition.RouteId,
                        previousId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    definition.RouteId = existing.Id;
                    databaseDirty = true;
                    SpawnContentSource.Refresh(definition);
                    InvasionRoute.SetRouteIdForNode(definition.Id, existing.Id);
                }

                if (geometryChanged &&
                    String.Equals(
                        definition.RouteId,
                        existing.Id,
                        StringComparison.OrdinalIgnoreCase))
                {
                    redirected += InvasionRoute.ApplyNode(definition.Id);
                }
            }

            if (databaseDirty)
            {
                JsonSpawnerEngine.ForceSaveDatabase();
            }

            Console.WriteLine(
                $"[SpawnWebApi] Saved route '{existing.Id}' on {mapName} " +
                $"({points.Count} point(s), redirected={redirected})");

            string message = renaming
                ? $"Route '{previousId}' renamed to '{existing.Id}'."
                : $"Route '{existing.Id}' saved with {points.Count} point(s).";

            return new
            {
                ok = true,
                id = existing.Id,
                map = existing.MapName,
                points = existing.Points
                    .Select((point, index) => new RoutePoint
                    {
                        X = point.X,
                        Y = point.Y,
                        Z = point.Z,
                        Map = existing.PointMapAt(index)
                    })
                    .ToList(),
                redirected,
                saved,
                message = saved
                    ? message
                    : message + " The route file could not be written; it is only in memory."
            };
        }

        private static async Task HandleRoutePointAsync(HttpContext context)
        {
            if (!HttpMethods.IsPost(context.Request.Method))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use POST to edit a route point." },
                    405);

                return;
            }

            RoutePointPayload request = await ReadJsonAsync<RoutePointPayload>(context);

            if (request == null)
            {
                await WriteJson(
                    context,
                    new { error = "Malformed route point payload." },
                    400);

                return;
            }

            object result = await GameThread.Run(() => SaveRoutePoint(request));

            await WriteJson(context, result);
        }

        private static object SaveRoutePoint(RoutePointPayload request)
        {
            if (request == null || !SpawnRouteStore.IsValidId(request.Id))
            {
                return new
                {
                    ok = false,
                    error = "Route id must be 1 to 64 letters, numbers, dashes or underscores."
                };
            }

            string id = request.Id.Trim();
            string action = (request.Action ?? String.Empty).Trim().ToLowerInvariant();

            if (action != "append" &&
                action != "move" &&
                action != "insert" &&
                action != "delete")
            {
                return new
                {
                    ok = false,
                    error = "Unknown route point action."
                };
            }

            string mapName = SpawnRouteStore.NormalizeMapName(request.Map);

            if (mapName == null)
            {
                return new
                {
                    ok = false,
                    error = $"Unknown map '{request.Map}'."
                };
            }

            Map map = ResolveMap(mapName);

            if (map == null || map == Map.Internal)
            {
                return new
                {
                    ok = false,
                    error = $"Unknown map '{request.Map}'."
                };
            }

            SpawnRoute existing = null;
            SpawnRouteStore.TryGet(id, out existing);

            if (existing == null && action != "append")
            {
                return new
                {
                    ok = false,
                    error = $"Route '{id}' no longer exists."
                };
            }

            Point3D point = default;

            if (action != "delete")
            {
                if (request.Point == null)
                {
                    return new
                    {
                        ok = false,
                        error = "Missing route point."
                    };
                }

                int x = Math.Max(0, Math.Min(map.Width - 1, request.Point.X));
                int y = Math.Max(0, Math.Min(map.Height - 1, request.Point.Y));
                int z = TileValidator.ResolveSurfaceHeight(
                    map,
                    x,
                    y,
                    request.Point.Z);

                point = new Point3D(x, y, z);
            }

            bool created = existing == null;
            List<SpawnRoutePoint> original = existing == null || existing.Points == null
                ? new List<SpawnRoutePoint>()
                : existing.Points
                    .Select(value => new SpawnRoutePoint(
                        new Point3D(value.X, value.Y, value.Z),
                        value.MapName))
                    .ToList();

            if (created)
            {
                existing = new SpawnRoute
                {
                    Id = id,
                    MapName = mapName
                };
            }

            if (!SpawnRouteStore.TryEditRoutePoint(
                    existing,
                    action,
                    request.Index,
                    point,
                    mapName,
                    out string error))
            {
                return new
                {
                    ok = false,
                    error
                };
            }

            List<SpawnRoutePoint> points = existing.Points;
            bool geometryChanged = created ||
                !SameRoutePoints(original, existing.MapName, points, existing.MapName);

            SpawnRouteStore.Put(existing);

            bool saved = SpawnRouteStore.Save();
            int redirected = 0;

            if (geometryChanged)
            {
                foreach (SpawnDefinition definition in JsonSpawnerEngine.Definitions.Values.ToList())
                {
                    if (definition != null &&
                        String.Equals(
                            definition.RouteId,
                            existing.Id,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        redirected += InvasionRoute.ApplyNode(definition.Id);
                    }
                }
            }

            Console.WriteLine(
                $"[SpawnWebApi] Edited route '{existing.Id}' on {mapName} " +
                $"({action}, {points.Count} point(s), redirected={redirected})");

            string message;

            switch (action)
            {
                case "append":
                    message = $"Route '{existing.Id}' pin {points.Count} added.";
                    break;

                case "move":
                    message = $"Route '{existing.Id}' pin {request.Index + 1} moved.";
                    break;

                case "insert":
                    message = $"Route '{existing.Id}' pin {request.Index + 1} restored.";
                    break;

                default:
                    message = $"Route '{existing.Id}' pin removed ({points.Count} left).";
                    break;
            }

            return new
            {
                ok = true,
                id = existing.Id,
                map = existing.MapName,
                points = existing.Points
                    .Select((pointValue, index) => new RoutePoint
                    {
                        X = pointValue.X,
                        Y = pointValue.Y,
                        Z = pointValue.Z,
                        Map = existing.PointMapAt(index)
                    })
                    .ToList(),
                redirected,
                saved,
                message = saved
                    ? message
                    : message + " The route file could not be written; it is only in memory."
            };
        }

        private static bool SameRoutePoints(
            List<SpawnRoutePoint> first,
            string firstMap,
            List<SpawnRoutePoint> second,
            string secondMap)
        {
            int firstCount = first == null ? 0 : first.Count;
            int secondCount = second == null ? 0 : second.Count;

            if (firstCount != secondCount)
            {
                return false;
            }

            for (int i = 0; i < firstCount; i++)
            {
                string firstPointMap =
                    SpawnRouteStore.NormalizeMapName(first[i].MapName) ?? firstMap;
                string secondPointMap =
                    SpawnRouteStore.NormalizeMapName(second[i].MapName) ?? secondMap;

                if (first[i].X != second[i].X ||
                    first[i].Y != second[i].Y ||
                    first[i].Z != second[i].Z ||
                    !String.Equals(
                        firstPointMap,
                        secondPointMap,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        private static async Task HandleRouteDeleteAsync(HttpContext context)
        {
            if (!HttpMethods.IsPost(context.Request.Method))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use POST to delete a route." },
                    405);

                return;
            }

            string id = context.Request.Query["id"];

            if (String.IsNullOrWhiteSpace(id))
            {
                await WriteJson(
                    context,
                    new { error = "Missing route id." },
                    400);

                return;
            }

            object result = await GameThread.Run(() => DeleteRoute(id));

            await WriteJson(context, result);
        }

        private static object DeleteRoute(string id)
        {
            if (!SpawnRouteStore.TryGet(id, out SpawnRoute route) || route == null)
            {
                return new
                {
                    ok = false,
                    error = $"Route '{id}' no longer exists."
                };
            }

            List<string> usedBy = JsonSpawnerEngine.Definitions.Values
                .Where(definition => definition != null &&
                                     String.Equals(
                                         definition.RouteId,
                                         route.Id,
                                         StringComparison.OrdinalIgnoreCase))
                .Select(definition => definition.Id)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (usedBy.Count > 0)
            {
                string listed = String.Join(", ", usedBy.Take(8));

                if (usedBy.Count > 8)
                {
                    listed += $" and {usedBy.Count - 8} more";
                }

                return new
                {
                    ok = false,
                    error = $"Route '{route.Id}' is used by spawn node(s): {listed}. Clear their Route ID first."
                };
            }

            SpawnRouteStore.Remove(route.Id);

            bool saved = SpawnRouteStore.Save();

            Console.WriteLine(
                $"[SpawnWebApi] Deleted route '{route.Id}'");

            return new
            {
                ok = true,
                id = route.Id,
                saved,
                message = saved
                    ? $"Route '{route.Id}' deleted."
                    : $"Route '{route.Id}' removed in memory, but Spawns/routes.json could not be written."
            };
        }

        // ============================================================
        //  MAP IMAGE
        // ============================================================

        private static async Task SendMapImageAsync(HttpContext context)
        {
            string mapName = CanonicalMap(context.Request.Query["map"]);

            string path = await Task.Run(
                () => SpawnMapRenderer.RenderPng(mapName));

            if (path == null)
            {
                await WriteJson(
                    context,
                    new
                    {
                        error =
                            "Ultima Online client data was not found. " +
                            "Set CustomPath in Config/DataPath.cfg."
                    },
                    503);

                return;
            }

            byte[] png = File.ReadAllBytes(path);

            context.Response.StatusCode = 200;
            context.Response.ContentType = "image/png";
            context.Response.Headers["Cache-Control"] = "max-age=60";

            await context.Response.Body.WriteAsync(png, 0, png.Length);
        }

        // ============================================================
        //  TEMPLATES
        // ============================================================

        private static object GetTemplates(HttpContext context)
        {
            string query = context.Request.Query["q"];

            string[] templates = _templates ?? (_templates = BuildTemplates());

            IEnumerable<string> matches = templates;

            if (!String.IsNullOrWhiteSpace(query))
            {
                string needle = query.Trim();

                matches = templates.Where(
                    t => t.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            return new
            {
                templates = matches.Take(25).ToArray()
            };
        }

        private static string[] BuildTemplates()
        {
            var names = new List<string>();

            Assembly[] assemblies = ScriptCompiler.Assemblies;

            if (assemblies == null)
            {
                return names.ToArray();
            }

            foreach (Assembly assembly in assemblies)
            {
                Type[] types;

                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.Where(t => t != null).ToArray();
                }

                foreach (Type type in types)
                {
                    if (type == null ||
                        !type.IsClass ||
                        type.IsAbstract ||
                        type.IsGenericTypeDefinition)
                    {
                        continue;
                    }

                    if (!typeof(Mobile).IsAssignableFrom(type) &&
                        !typeof(Item).IsAssignableFrom(type))
                    {
                        continue;
                    }

                    names.Add(type.Name);
                }
            }

            //
            // Encyclopedia definitions are spawnable too, and their ids
            // are what a spawn node's template should name.
            //
            foreach (string id in DefinitionSpawner.DefinitionIds())
            {
                names.Add(id);
            }

            return names
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        // ============================================================
        //  CHARACTER
        // ============================================================

        //
        // The character the signed in account is currently playing, so
        // the editor can track them and move them with a map click.
        //
        private static Task<object> GetCharacterAsync(HttpContext context)
        {
            string username = WebSessions.FromRequest(context)?.Username;

            return GameThread.Run<object>(() =>
            {
                Mobile character = FindOnlineCharacter(username);

                if (character == null)
                {
                    return new
                    {
                        online = false
                    };
                }

                return new
                {
                    online = true,
                    name = character.Name,
                    map = character.Map?.Name ?? String.Empty,
                    x = character.X,
                    y = character.Y,
                    z = character.Z
                };
            });
        }

        //
        // Every character currently logged into the shard, so the map
        // can show other players next to the spawn nodes.
        //
        private static Task<object> GetPlayersAsync(HttpContext context)
        {
            string username = WebSessions.FromRequest(context)?.Username;

            return GameThread.Run<object>(() =>
            {
                Mobile self = FindOnlineCharacter(username);

                var players = new List<object>();

                foreach (NetState state in NetState.Instances)
                {
                    Mobile mobile = state.Mobile;

                    if (mobile == null ||
                        mobile.Deleted ||
                        mobile.Map == null ||
                        mobile.Map == Map.Internal)
                    {
                        continue;
                    }

                    players.Add(new
                    {
                        name = mobile.Name,
                        map = mobile.Map.Name,
                        x = mobile.X,
                        y = mobile.Y,
                        z = mobile.Z,
                        self = mobile == self
                    });
                }

                return new { players };
            });
        }

        private static async Task GotoCharacterAsync(HttpContext context)
        {
            if (!HttpMethods.IsPost(context.Request.Method))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use POST to move." },
                    405);

                return;
            }

            GotoRequest request = await ReadJsonAsync<GotoRequest>(context);

            if (request == null)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Malformed goto payload." },
                    400);

                return;
            }

            string username = WebSessions.FromRequest(context)?.Username;

            object result = await GameThread.Run(
                () => MoveCharacter(username, request));

            await WriteJson(context, result);
        }

        private static object MoveCharacter(
            string username,
            GotoRequest request)
        {
            Mobile character = FindOnlineCharacter(username);

            if (character == null)
            {
                return new
                {
                    ok = false,
                    error = "No character of this account is logged in."
                };
            }

            Map map = ResolveMap(request.Map);

            if (map == null || map == Map.Internal)
            {
                return new
                {
                    ok = false,
                    error = $"Unknown map '{request.Map}'."
                };
            }

            int x = Math.Max(0, Math.Min(map.Width - 1, request.X));
            int y = Math.Max(0, Math.Min(map.Height - 1, request.Y));

            //
            // Keep the height the character already has when the move
            // stays on their facet, otherwise use the walkable surface.
            //
            int preferredZ = character.Map == map ? character.Z : 0;
            int z = TileValidator.ResolveSurfaceHeight(map, x, y, preferredZ);

            var location = new Point3D(x, y, z);

            if (character.Map != map)
            {
                character.MoveToWorld(location, map);
            }
            else
            {
                character.Location = location;
            }

            return new
            {
                ok = true,
                message = $"{character.Name} moved to {map.Name} ({x}, {y}, {z}).",
                name = character.Name,
                map = map.Name,
                x,
                y,
                z
            };
        }

        private static Mobile FindOnlineCharacter(string username)
        {
            if (String.IsNullOrEmpty(username))
            {
                return null;
            }

            IAccount account = Accounts.GetAccount(username);

            if (account == null)
            {
                return null;
            }

            for (int index = 0; index < account.Count; index++)
            {
                Mobile mobile = account[index];

                if (mobile != null &&
                    !mobile.Deleted &&
                    mobile.NetState != null &&
                    mobile.Map != null &&
                    mobile.Map != Map.Internal)
                {
                    return mobile;
                }
            }

            return null;
        }

        // ============================================================
        //  HELPERS
        // ============================================================

        private static string CanonicalMap(string name)
        {
            string value = (name ?? String.Empty).Trim()
                .ToLowerInvariant()
                .Replace(" ", String.Empty);

            foreach (string map in MapNames)
            {
                if (String.Equals(
                        map.ToLowerInvariant(),
                        value,
                        StringComparison.Ordinal))
                {
                    return map;
                }
            }

            return MapNames[0];
        }

        private static Map ResolveMap(string name)
        {
            switch (CanonicalMap(name).ToLowerInvariant())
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
                    return Map.Tokuno;

                case "termur":
                    return Map.TerMur;

                default:
                    return null;
            }
        }

        private static Task<NodeDetail> ReadNodeAsync(HttpContext context)
        {
            return ReadJsonAsync<NodeDetail>(context);
        }

        private static async Task<T> ReadJsonAsync<T>(HttpContext context)
            where T : class
        {
            try
            {
                using (var reader = new StreamReader(context.Request.Body))
                {
                    string body = await reader.ReadToEndAsync();

                    if (String.IsNullOrWhiteSpace(body))
                    {
                        return null;
                    }

                    return JsonSerializer.Deserialize<T>(
                        body,
                        SerializerOptions);
                }
            }
            catch
            {
                return null;
            }
        }

        private static async Task WriteJson(
            HttpContext context,
            object payload,
            int status = 200)
        {
            //
            // A page that navigated away or cancelled the request has no
            // socket left. Writing to it throws, and a response that never
            // finishes is what Kestrel reports as "application never
            // completed".
            //
            if (context.RequestAborted.IsCancellationRequested)
            {
                return;
            }

            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.Headers["Cache-Control"] = "no-store";

            await context.Response.WriteAsync(
                JsonSerializer.Serialize(payload, SerializerOptions));
        }

        // ============================================================
        //  SCHEDULE TEXT
        // ============================================================

        //
        // The page hands a window back and forth as text, never as a bare
        // number, so a browser in another time zone cannot move it. UTC
        // goes out with a Z, and comes back as UTC whether or not it has
        // one.
        //
        private static string UtcText(DateTime value)
        {
            if (value <= DateTime.MinValue)
            {
                return String.Empty;
            }

            return DateTime
                .SpecifyKind(value.ToUniversalTime(), DateTimeKind.Utc)
                .ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        }

        private static bool TryParseUtc(string text, out DateTime utc)
        {
            utc = DateTime.MinValue;

            if (String.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            if (!DateTime.TryParse(
                    text.Trim(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                    out utc))
            {
                return false;
            }

            utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);

            return true;
        }

        // ============================================================
        //  TRANSPORT
        // ============================================================

        private sealed class NodeSummary
        {
            public string Id { get; set; }

            public string RouteId { get; set; }

            public int X { get; set; }

            public int Y { get; set; }

            public int Z { get; set; }

            public int Radius { get; set; }

            public int Entries { get; set; }

            public bool Progressive { get; set; }

            public bool Scheduled { get; set; }

            public bool ScheduleOpen { get; set; }

            public string[] Templates { get; set; } = new string[0];
        }

        private sealed class GotoRequest
        {
            public string Map { get; set; }

            public int X { get; set; }

            public int Y { get; set; }
        }

        private sealed class MoveNodeRequest
        {
            public string Id { get; set; }

            public string Map { get; set; }

            public int X { get; set; }

            public int Y { get; set; }

            public int? Z { get; set; }
        }

        private sealed class CreateNodeRequest
        {
            public string Map { get; set; }

            public int X { get; set; }

            public int Y { get; set; }

            public int Z { get; set; }

            public int Radius { get; set; }
        }

        private sealed class CopyNodeRequest
        {
            public string Id { get; set; }

            public string Map { get; set; }

            public int? X { get; set; }

            public int? Y { get; set; }

            public int? Z { get; set; }
        }

        private sealed class NodeDetail
        {
            public string Id { get; set; }

            public string RouteId { get; set; }

            public string ArrivalEvent { get; set; }

            public string FailureEvent { get; set; }

            public double FailureTimeoutSeconds { get; set; }

            public string Map { get; set; }

            public int X { get; set; }

            public int Y { get; set; }

            public int Z { get; set; }

            public int Radius { get; set; }

            public int HomeRange { get; set; }

            public bool HomeRangeIsRelative { get; set; }

            public double MinDelaySeconds { get; set; }

            public double MaxDelaySeconds { get; set; }

            public bool Progressive { get; set; }

            public int TotalCap { get; set; }

            public bool Scheduled { get; set; }

            public string ScheduleStart { get; set; }

            public string ScheduleEnd { get; set; }

            public bool ScheduleRepeat { get; set; }

            public double ScheduleRepeatHours { get; set; }

            public string ScheduleRepeatUnit { get; set; }

            public int ScheduleRepeatCount { get; set; }

            public int ScheduleRuleOrdinal { get; set; }

            public string ScheduleRuleWeekday { get; set; }

            public int ScheduleRuleMonth { get; set; }

            public Dictionary<int, int> TierAdvancementKills { get; set; }
                = new Dictionary<int, int>();

            public List<EntryDetail> Entries { get; set; }
                = new List<EntryDetail>();
        }

        private sealed class RoutePayload
        {
            public string Id { get; set; }

            public string PreviousId { get; set; }

            public string Map { get; set; }

            public List<RoutePoint> Points { get; set; }
                = new List<RoutePoint>();
        }

        private sealed class RoutePointPayload
        {
            public string Id { get; set; }

            public string Map { get; set; }

            public string Action { get; set; }

            public int Index { get; set; }

            public RoutePoint Point { get; set; }
        }

        private sealed class RoutePoint
        {
            public int X { get; set; }

            public int Y { get; set; }

            public int Z { get; set; }

            public string Map { get; set; }
        }

        private sealed class EntryDetail
        {
            public string EntryId { get; set; }

            public string Template { get; set; }

            public int Min { get; set; }

            public int Max { get; set; }

            public int Weight { get; set; }

            public int Tier { get; set; }

            public int Kills { get; set; }

            public bool Stack { get; set; }

            public List<string> Args { get; set; }
                = new List<string>();

            public Dictionary<string, string> Properties { get; set; }
                = new Dictionary<string, string>();
        }
    }
}
