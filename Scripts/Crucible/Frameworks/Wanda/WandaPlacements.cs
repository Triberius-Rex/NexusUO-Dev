// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Server.Crucible.Frameworks.Wanda
{
    //
    // One placement of a stored scene: the items it put in the world and,
    // when it was scheduled, the window it lives in.
    //
    // The state file is Saves/Wanda/placements.json. The scenes themselves
    // are never copied: PlaceItems loads the shard's own copy with
    // WandaScenes.Load and builds every item from that document alone.
    //
    public sealed class WandaPlacement
    {
        public string SceneId { get; set; } = String.Empty;

        public string SceneName { get; set; } = String.Empty;

        public string PlacedBy { get; set; } = String.Empty;

        public string PlacedAt { get; set; } = String.Empty;

        public bool Scheduled { get; set; }

        public string ScheduleStart { get; set; } = String.Empty;

        public string ScheduleEnd { get; set; } = String.Empty;

        //
        // True while the items are in the world. A scheduled placement that
        // waits for its start has no items and Active is false.
        //
        public bool Active { get; set; }

        //
        // The serials of the items this placement created, so removal works
        // after a restart or a world save without scanning the world.
        //
        public List<int> Serials { get; set; } = new List<int>();
    }

    public sealed class WandaPlacementState
    {
        public int Version { get; set; } = 1;

        public List<WandaPlacement> Placements { get; set; } = new List<WandaPlacement>();
    }

    //
    // A read-only view of one placement for the API and the command list.
    //
    public sealed class WandaPlacementInfo
    {
        public string SceneId { get; set; } = String.Empty;

        public bool Scheduled { get; set; }

        public string Start { get; set; } = String.Empty;

        public string End { get; set; } = String.Empty;

        public string State { get; set; } = "placed";

        public int Items { get; set; }

        public string PlacedBy { get; set; } = String.Empty;

        public string PlacedAt { get; set; } = String.Empty;
    }

    //
    // Places and removes stored Wanda scenes in the world.
    //
    // Every item carries the facet the plugin recorded at staging time, so
    // one placement covers every map the scene uses: facet 1 is Trammel,
    // 0 is Felucca, 2 Ilshenar, 3 Malas, 4 Tokuno and 5 TerMur, which are
    // the maps' MapID values (the number the client sends in its map-change
    // packet). No command or route takes a map argument.
    //
    // A placement can carry a schedule window, the same shape a one-off
    // spawn node uses: the items go in at the start and are removed when
    // the window ends, and the placement record goes with them. The
    // ScanTimer rechecks the wall clock every five seconds, and Initialize
    // reconciles once at boot so a restart inside a window keeps the
    // placement and one that ran past its end is cleaned up.
    //
    // All of this runs on the game thread. The web routes reach it through
    // GameThread.Run; commands already run there.
    //
    public static class WandaPlacements
    {
        public const int ScanSeconds = 5;

        public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

        private static readonly Dictionary<string, WandaPlacement> _placements =
            new Dictionary<string, WandaPlacement>(StringComparer.OrdinalIgnoreCase);

        //
        // Scenes that could not be placed on a scan. Logged once rather than
        // every tick; cleared as soon as the scene places.
        //
        private static readonly HashSet<string> _warned =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static Timer _timer;

        public static string StatePath =>
            Path.Combine(Core.BaseDirectory, "Saves", "Wanda", "placements.json");

        public static int Count => _placements.Count;

        [CallPriority(1600)]
        public static void Initialize()
        {
            Load();
            AdoptOrphans();
            Reconcile();

            if (_timer == null)
            {
                _timer = new ScanTimer();
                _timer.Start();
            }

            if (_placements.Count > 0)
            {
                Console.WriteLine(
                    $"[Wanda] {_placements.Count} placement(s) restored from " +
                    "Saves/Wanda/placements.json.");
            }
        }

        // ============================================================
        //  PUBLIC SURFACE
        // ============================================================

        //
        // The facet number a Wanda item carries is the map's MapID, the
        // value the client receives in the 0xBF 0x08 map-change packet.
        //
        public static Map MapForFacet(int facet)
        {
            Map[] maps = Map.Maps;

            if (maps == null)
            {
                return null;
            }

            for (int i = 0; i < maps.Length; i++)
            {
                Map map = maps[i];

                if (map != null && map != Map.Internal && map.MapID == facet)
                {
                    return map;
                }
            }

            return null;
        }

        public static bool IsPlaced(string sceneId)
        {
            return !String.IsNullOrEmpty(sceneId) && _placements.ContainsKey(sceneId);
        }

        public static Dictionary<string, WandaPlacementInfo> Overview()
        {
            var overview = new Dictionary<string, WandaPlacementInfo>(
                StringComparer.OrdinalIgnoreCase);

            DateTime now = DateTime.UtcNow;

            foreach (WandaPlacement placement in _placements.Values)
            {
                overview[placement.SceneId] = Describe(placement, now);
            }

            return overview;
        }

        public static WandaPlacementInfo Describe(string sceneId)
        {
            if (String.IsNullOrEmpty(sceneId) ||
                !_placements.TryGetValue(sceneId, out WandaPlacement placement))
            {
                return null;
            }

            return Describe(placement, DateTime.UtcNow);
        }

        private static WandaPlacementInfo Describe(WandaPlacement placement, DateTime now)
        {
            string state = "placed";

            if (placement.Scheduled &&
                TryParseUtc(placement.ScheduleStart, out DateTime start) &&
                now < start)
            {
                state = "scheduled";
            }
            else if (!placement.Active)
            {
                state = "pending";
            }

            return new WandaPlacementInfo
            {
                SceneId = placement.SceneId,
                Scheduled = placement.Scheduled,
                Start = placement.ScheduleStart,
                End = placement.ScheduleEnd,
                State = state,
                Items = placement.Serials == null ? 0 : placement.Serials.Count,
                PlacedBy = placement.PlacedBy,
                PlacedAt = placement.PlacedAt
            };
        }

        //
        // Places a stored scene. The scene is read from
        // Encyclopedia/decorations/ only; nothing in the request supplies
        // an item. With scheduled true the window must be a valid pair,
        // start before end and end still ahead. A window that starts in
        // the future records the placement and the scan puts the items in
        // when it opens; otherwise the items go in now.
        //
        public static bool TryPlace(
            string sceneId,
            string actor,
            bool scheduled,
            DateTime startUtc,
            DateTime endUtc,
            out string error,
            out int placed)
        {
            error = null;
            placed = 0;

            string id = (sceneId ?? String.Empty).Trim().ToLowerInvariant();

            if (!WandaScenes.IsValidId(id))
            {
                error = "Invalid scene id.";
                return false;
            }

            WandaScene scene = WandaScenes.Load(id);

            if (scene == null)
            {
                error = $"No decoration scene named '{id}' in Encyclopedia/decorations/.";
                return false;
            }

            if (!WandaScenes.Validate(scene.Items, out error))
            {
                return false;
            }

            if (_placements.ContainsKey(id))
            {
                error = $"Scene '{id}' is already placed. Remove it first.";
                return false;
            }

            DateTime now = DateTime.UtcNow;

            if (scheduled)
            {
                if (startUtc == DateTime.MinValue || endUtc == DateTime.MinValue)
                {
                    error = "A scheduled placement needs a start and an end.";
                    return false;
                }

                if (endUtc <= startUtc)
                {
                    error = "The window must end after it starts.";
                    return false;
                }

                if (endUtc <= now)
                {
                    error = "The window has already ended.";
                    return false;
                }
            }

            if (!CheckPlaceable(scene, out error))
            {
                return false;
            }

            var placement = new WandaPlacement
            {
                SceneId = scene.Id,
                SceneName = scene.Name,
                PlacedBy = actor ?? String.Empty,
                PlacedAt = FormatUtc(now),
                Scheduled = scheduled,
                ScheduleStart = scheduled ? FormatUtc(startUtc) : String.Empty,
                ScheduleEnd = scheduled ? FormatUtc(endUtc) : String.Empty
            };

            if (!scheduled || now >= startUtc)
            {
                if (!PlaceItems(scene, placement, out error))
                {
                    return false;
                }

                placed = placement.Serials.Count;
            }

            _placements[scene.Id] = placement;
            _warned.Remove(scene.Id);
            Save();

            string facets = WandaScenes.Facets(scene);

            if (placed > 0)
            {
                Console.WriteLine(
                    $"[Wanda] {scene.Id}: placed {placed} item(s) on facet " +
                    $"{facets} by {(String.IsNullOrEmpty(actor) ? "unknown" : actor)}.");
            }
            else
            {
                Console.WriteLine(
                    $"[Wanda] {scene.Id}: scheduled {FormatUtc(startUtc)} to " +
                    $"{FormatUtc(endUtc)} by " +
                    $"{(String.IsNullOrEmpty(actor) ? "unknown" : actor)}.");
            }

            return true;
        }

        //
        // Removes a placement: every item it created is deleted, the record
        // is dropped and the state file is written. Works for a scheduled
        // placement that has not opened yet as well.
        //
        public static bool TryRemove(string sceneId, out string error, out int removed)
        {
            error = null;
            removed = 0;

            string id = (sceneId ?? String.Empty).Trim().ToLowerInvariant();

            if (!WandaScenes.IsValidId(id))
            {
                error = "Invalid scene id.";
                return false;
            }

            if (!_placements.TryGetValue(id, out WandaPlacement placement))
            {
                error = $"Scene '{id}' is not placed.";
                return false;
            }

            removed = DeleteItems(placement);

            _placements.Remove(id);
            _warned.Remove(id);
            Save();

            Console.WriteLine($"[Wanda] {id}: removed {removed} item(s).");

            return true;
        }

        public static string FormatUtc(DateTime value)
        {
            if (value <= DateTime.MinValue)
            {
                return String.Empty;
            }

            return DateTime
                .SpecifyKind(value.ToUniversalTime(), DateTimeKind.Utc)
                .ToString(TimeFormat, CultureInfo.InvariantCulture);
        }

        public static bool TryParseUtc(string text, out DateTime utc)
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
        //  SCHEDULE SCAN
        // ============================================================

        private sealed class ScanTimer : Timer
        {
            public ScanTimer()
                : base(
                    TimeSpan.FromSeconds(ScanSeconds),
                    TimeSpan.FromSeconds(ScanSeconds))
            {
            }

            protected override void OnTick()
            {
                try
                {
                    CheckSchedules();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Wanda] schedule scan failed: {ex.Message}");
                }
            }
        }

        //
        // One pass over the placements. A scheduled placement whose window
        // ended is cleaned up and dropped; one whose window opened gets its
        // items; an unscheduled placement that has no items yet is filled.
        //
        private static void CheckSchedules()
        {
            if (_placements.Count == 0)
            {
                return;
            }

            DateTime now = DateTime.UtcNow;

            foreach (WandaPlacement placement in _placements.Values.ToList())
            {
                if (placement.Scheduled)
                {
                    DateTime start = DateTime.MinValue;
                    DateTime end = DateTime.MinValue;

                    bool valid =
                        TryParseUtc(placement.ScheduleStart, out start) &&
                        TryParseUtc(placement.ScheduleEnd, out end) &&
                        end > start;

                    if (!valid)
                    {
                        int lost = DeleteItems(placement);

                        _placements.Remove(placement.SceneId);
                        _warned.Remove(placement.SceneId);
                        Save();

                        Console.WriteLine(
                            $"[Wanda] {placement.SceneId}: window is not valid; " +
                            $"removed {lost} item(s) and dropped the placement.");

                        continue;
                    }

                    if (now >= end)
                    {
                        int removed = DeleteItems(placement);

                        _placements.Remove(placement.SceneId);
                        _warned.Remove(placement.SceneId);
                        Save();

                        Console.WriteLine(
                            $"[Wanda] {placement.SceneId}: window ended; " +
                            $"removed {removed} item(s) and dropped the placement.");

                        continue;
                    }

                    if (now >= start && !placement.Active)
                    {
                        Fill(placement);
                    }

                    continue;
                }

                if (!placement.Active)
                {
                    Fill(placement);
                }
            }
        }

        //
        // Runs at boot: a placement already in the state file either still
        // has its items in the world, or the world it belongs to is gone
        // (a restored save, for example) and the scene is placed again.
        // A window that ended while the shard was down is cleaned up here
        // without putting anything in the world.
        //
        private static void Reconcile()
        {
            if (_placements.Count == 0)
            {
                return;
            }

            DateTime now = DateTime.UtcNow;
            bool changed = false;

            foreach (WandaPlacement placement in _placements.Values.ToList())
            {
                if (placement.Scheduled)
                {
                    DateTime start = DateTime.MinValue;
                    DateTime end = DateTime.MinValue;

                    bool valid =
                        TryParseUtc(placement.ScheduleStart, out start) &&
                        TryParseUtc(placement.ScheduleEnd, out end) &&
                        end > start;

                    if (!valid)
                    {
                        DeleteItems(placement);
                        _placements.Remove(placement.SceneId);
                        changed = true;

                        Console.WriteLine(
                            $"[Wanda] {placement.SceneId}: window is not valid; " +
                            "dropped the placement.");

                        continue;
                    }

                    if (now >= end)
                    {
                        int removed = DeleteItems(placement);

                        _placements.Remove(placement.SceneId);
                        changed = true;

                        Console.WriteLine(
                            $"[Wanda] {placement.SceneId}: window ended while the " +
                            $"shard was down; removed {removed} item(s) and dropped " +
                            "the placement.");

                        continue;
                    }

                    if (now < start)
                    {
                        continue;
                    }
                }

                if (placement.Active)
                {
                    int live = PruneSerials(placement);

                    if (live > 0)
                    {
                        continue;
                    }

                    placement.Active = false;
                    changed = true;
                }

                if (Fill(placement))
                {
                    changed = true;
                }
            }

            if (changed)
            {
                Save();
            }
        }

        //
        // Recovers a scene whose placement record was lost while its items
        // stayed in the world (for example, a save before Saves/Wanda was
        // held across the backup). This only runs when the state file is
        // absent: a file that exists is the normal path. Every item must
        // match the stored scene exactly: a plain, immovable, visible ground
        // item with the same facet, position, graphic and hue. A partial
        // match is left alone.
        //
        private static void AdoptOrphans()
        {
            if (File.Exists(StatePath) || World.Items == null || World.Items.Count == 0)
            {
                return;
            }

            List<WandaScene> scenes = WandaScenes.All();

            if (scenes.Count == 0)
            {
                return;
            }

            var candidates =
                new Dictionary<(int Facet, int X, int Y, int Z, int Graphic, int Hue), List<int>>();

            foreach (Item item in World.Items.Values)
            {
                if (item == null ||
                    item.Deleted ||
                    item.Parent != null ||
                    item.Movable ||
                    !item.Visible ||
                    item.GetType() != typeof(Item))
                {
                    continue;
                }

                Map map = item.Map;

                if (map == null || map == Map.Internal)
                {
                    continue;
                }

                var key = (map.MapID, item.X, item.Y, item.Z, item.ItemID, item.Hue);

                if (!candidates.TryGetValue(key, out List<int> serials))
                {
                    serials = new List<int>();
                    candidates[key] = serials;
                }

                serials.Add(item.Serial.Value);
            }

            foreach (WandaScene scene in scenes)
            {
                if (!WandaScenes.Validate(scene.Items, out _))
                {
                    continue;
                }

                var need =
                    new Dictionary<(int Facet, int X, int Y, int Z, int Graphic, int Hue), int>();

                bool complete = true;

                foreach (WandaItem entry in scene.Items)
                {
                    var key = (entry.Facet, entry.X, entry.Y, entry.Z, entry.Graphic, entry.Hue);

                    need.TryGetValue(key, out int count);
                    count++;
                    need[key] = count;

                    if (!candidates.TryGetValue(key, out List<int> serials) ||
                        serials.Count < count)
                    {
                        complete = false;
                        break;
                    }
                }

                if (!complete)
                {
                    continue;
                }

                var matched = new List<int>(scene.Items.Count);

                foreach (WandaItem entry in scene.Items)
                {
                    var key = (entry.Facet, entry.X, entry.Y, entry.Z, entry.Graphic, entry.Hue);
                    List<int> serials = candidates[key];

                    matched.Add(serials[0]);
                    serials.RemoveAt(0);
                }

                _placements[scene.Id] = new WandaPlacement
                {
                    SceneId = scene.Id,
                    SceneName = scene.Name,
                    PlacedAt = FormatUtc(DateTime.UtcNow),
                    Active = true,
                    Serials = matched
                };

                Console.WriteLine(
                    $"[Wanda] {scene.Id}: adopted {matched.Count} existing item(s) " +
                    "from the world after a lost placement record.");
            }

            if (_placements.Count > 0)
            {
                Save();
            }
        }

        //
        // Places a placement's scene. Returns true when the state changed.
        // A missing scene or a refused placement is logged once and left
        // for the next scan.
        //
        private static bool Fill(WandaPlacement placement)
        {
            WandaScene scene = WandaScenes.Load(placement.SceneId);
            string error = null;

            if (scene == null ||
                !WandaScenes.Validate(scene.Items, out error) ||
                !CheckPlaceable(scene, out error) ||
                !PlaceItems(scene, placement, out error))
            {
                if (_warned.Add(placement.SceneId))
                {
                    Console.WriteLine(
                        $"[Wanda] {placement.SceneId}: could not place: " +
                        $"{(String.IsNullOrEmpty(error) ? "no scene document" : error)}");
                }

                return false;
            }

            _warned.Remove(placement.SceneId);
            Save();

            Console.WriteLine(
                $"[Wanda] {placement.SceneId}: placed {placement.Serials.Count} " +
                "item(s) for the open window.");

            return true;
        }

        // ============================================================
        //  ITEMS
        // ============================================================

        //
        // Every item is checked before anything is created: a facet with no
        // map or a position outside the map's bounds refuses the whole
        // scene, so a placement is never half in the world.
        //
        private static bool CheckPlaceable(WandaScene scene, out string error)
        {
            error = null;

            for (int i = 0; i < scene.Items.Count; i++)
            {
                WandaItem entry = scene.Items[i];
                string at = "Item " + (i + 1) + ": ";
                Map map = MapForFacet(entry.Facet);

                if (map == null)
                {
                    error = at + "facet " + entry.Facet +
                            " has no map on this shard (0 Felucca, 1 Trammel, " +
                            "2 Ilshenar, 3 Malas, 4 Tokuno, 5 TerMur).";
                    return false;
                }

                if (entry.X < 0 || entry.X >= map.Width ||
                    entry.Y < 0 || entry.Y >= map.Height)
                {
                    error = at + "position " + entry.X + "," + entry.Y +
                            " is outside " + map.Name + " (" +
                            map.Width + " x " + map.Height + ").";
                    return false;
                }

                if (!CheckGround(entry, map, at, out error))
                {
                    return false;
                }
            }

            return true;
        }

        //
        // How far below the land and above the highest surface an item may
        // sit. An item on a house floor has no static tile under it, so the
        // ceiling is generous enough for several floors; a value outside the
        // range is buried or floating where no item could have been staged.
        //
        public const int MaxBelowGround = 20;
        public const int MaxAboveSurface = 60;

        private static bool CheckGround(
            WandaItem entry,
            Map map,
            string at,
            out string error)
        {
            error = null;

            if (map.Tiles == null)
            {
                return true;
            }

            int ground = map.GetAverageZ(entry.X, entry.Y);
            int top = ground;

            try
            {
                LandTile land = map.Tiles.GetLandTile(entry.X, entry.Y);

                if (land.Z > top)
                {
                    top = land.Z;
                }

                foreach (StaticTile tile in map.Tiles.GetStaticTiles(entry.X, entry.Y, true))
                {
                    int surface = tile.Z + tile.Height;

                    if (surface > top)
                    {
                        top = surface;
                    }
                }
            }
            catch (Exception)
            {
                // Tile data that is missing for this facet cannot judge the
                // height; the bounds check above already passed.
                return true;
            }

            if (entry.Z < ground - MaxBelowGround || entry.Z > top + MaxAboveSurface)
            {
                error = at + "height z " + entry.Z + " does not fit the ground at " +
                        entry.X + "," + entry.Y + " on " + map.Name + " (the ground is " +
                        ground + " to " + top + ").";
                return false;
            }

            return true;
        }

        private static bool PlaceItems(
            WandaScene scene,
            WandaPlacement placement,
            out string error)
        {
            error = null;

            var created = new List<Item>(scene.Items.Count);

            try
            {
                foreach (WandaItem entry in scene.Items)
                {
                    Map map = MapForFacet(entry.Facet);

                    if (map == null)
                    {
                        error = "facet " + entry.Facet + " has no map on this shard.";
                        break;
                    }

                    var item = new Item(entry.Graphic)
                    {
                        Hue = entry.Hue,
                        Movable = false
                    };

                    item.MoveToWorld(new Point3D(entry.X, entry.Y, entry.Z), map);

                    created.Add(item);
                }
            }
            catch (Exception ex)
            {
                error = "The scene could not be placed: " + ex.Message;
            }

            if (error != null)
            {
                foreach (Item item in created)
                {
                    if (!item.Deleted)
                    {
                        item.Delete();
                    }
                }

                return false;
            }

            placement.Serials = created.Select(item => item.Serial.Value).ToList();
            placement.Active = true;

            return true;
        }

        private static int DeleteItems(WandaPlacement placement)
        {
            int removed = 0;

            if (placement != null &&
                placement.Serials != null &&
                World.Items != null)
            {
                foreach (int serial in placement.Serials)
                {
                    if (World.Items.TryGetValue(serial, out Item item) &&
                        item != null &&
                        !item.Deleted)
                    {
                        item.Delete();
                        removed++;
                    }
                }
            }

            if (placement != null)
            {
                placement.Serials.Clear();
                placement.Active = false;
            }

            return removed;
        }

        //
        // Drops serials that no longer resolve to a live item and returns
        // how many are still there.
        //
        private static int PruneSerials(WandaPlacement placement)
        {
            if (placement.Serials == null)
            {
                placement.Serials = new List<int>();
                return 0;
            }

            int live = 0;

            for (int i = placement.Serials.Count - 1; i >= 0; i--)
            {
                if (World.Items.TryGetValue(placement.Serials[i], out Item item) &&
                    item != null &&
                    !item.Deleted)
                {
                    live++;
                    continue;
                }

                placement.Serials.RemoveAt(i);
            }

            return live;
        }

        // ============================================================
        //  STATE FILE
        // ============================================================

        private static void Load()
        {
            _placements.Clear();
            _warned.Clear();

            try
            {
                if (!File.Exists(StatePath))
                {
                    return;
                }

                WandaPlacementState state = JsonSerializer.Deserialize<WandaPlacementState>(
                    File.ReadAllText(StatePath),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (state == null || state.Placements == null)
                {
                    return;
                }

                foreach (WandaPlacement placement in state.Placements)
                {
                    if (placement == null || !WandaScenes.IsValidId(placement.SceneId))
                    {
                        continue;
                    }

                    placement.SceneId = placement.SceneId.ToLowerInvariant();

                    if (placement.Serials == null)
                    {
                        placement.Serials = new List<int>();
                    }

                    if (placement.SceneName == null)
                    {
                        placement.SceneName = placement.SceneId;
                    }

                    _placements[placement.SceneId] = placement;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Wanda] could not read placements: {ex.Message}");
            }
        }

        private static void Save()
        {
            try
            {
                var state = new WandaPlacementState();

                foreach (WandaPlacement placement in _placements.Values.ToList())
                {
                    state.Placements.Add(placement);
                }

                string path = StatePath;

                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path));

                string temporary = path + ".tmp";

                File.WriteAllText(
                    temporary,
                    JsonSerializer.Serialize(
                        state,
                        new JsonSerializerOptions { WriteIndented = true }));

                File.Move(temporary, path, true);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Wanda] could not write placements: {ex.Message}");
            }
        }
    }
}
