// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server.Commands;
using Server.Crucible.Frameworks.Diagnostics;
using Server.Crucible.Frameworks.Prototyping;
using Server.Engines.XmlSpawner2;
using Server.Mobiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static Server.Config;

using Server.Crucible.Content;

namespace Server.Engines.JsonSpawner
{

    public static class SpawnTrace
    {
        public static bool Enabled = false;

        public static void Write(string message)
        {
            if (Enabled)
            {
                Console.WriteLine(message);
            }
        }
    }
    public static class JsonSpawnerEngine
    {
        //
        // ============================================================
        //  DATABASE + STATE
        // ============================================================
        //

        public static readonly Dictionary<string, SpawnDefinition> Definitions =
            new Dictionary<string, SpawnDefinition>(StringComparer.OrdinalIgnoreCase);

        public static readonly Dictionary<string, ActiveSpawnState> ActiveStates =
            new Dictionary<string, ActiveSpawnState>(StringComparer.OrdinalIgnoreCase);

        public static readonly Dictionary<object, (string Id, ActiveSpawnState State, string EntryId)> Ownership =
            new Dictionary<object, (string Id, ActiveSpawnState State, string EntryId)>();

        public static readonly List<PendingRespawnNode> RespawnQueue =
            new List<PendingRespawnNode>();

        //
        // Template name -> "is an Item". Items and mobiles share the
        // entry schema, so this decides which lifecycle applies.
        //
        private static readonly Dictionary<string, bool> ItemTemplates =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        private static bool _initialized;

        //
        // Write time of Spawns/all_spawns.json as this shard last saw it:
        // set after a load and after our own write. Anything newer on disk
        // is another editor, and their copy must survive our next save.
        //
        private static DateTime _lastDefinitionWriteTime;

        //
        // Saves are coalesced: an edit marks the set pending and the
        // SaveWatcher writes once per window, so dragging a pin or
        // saving several entries is one rewrite instead of one per action.
        //
        private static bool _savePending;
        private static DateTime _savePendingSince;
        private static bool _externalChangeDetected;
        private static SaveWatcher _saveWatcher;

        //
        // Content of the file as this shard last saw it. The mtime alone
        // is not enough here: this tree lives in OneDrive, and a sync
        // client can touch the file without changing a byte.
        //
        private static string _lastKnownHash;
        private static DateTime _lastSaveFailureUtc;

        //
        // Measured on the current database: 6,415 nodes, 9.34 MB
        // indented, 36-66 ms for the indented serialize plus write.
        //
        private const int SaveCoalesceMilliseconds = 1000;
        private const int DatabaseWriteAttempts = 3;

        private static readonly Dictionary<string, string> DefinitionHashes =
            new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);

        private static readonly string DatabasePath =
            Path.Combine(Core.BaseDirectory, "Spawns/all_spawns.json");

        //
        // ============================================================
        //  INITIALIZE ENGINE
        // ============================================================
        //

        internal static void Initialize()
        {
            

            if (_initialized)
                return;

            _initialized = true;

            Debug("Initialize()");

            //
            // Items have no death event. A spawned item is retired when
            // it leaves the world (picked up or dropped into a
            // container) or when it is deleted.
            //
            EventSink.ItemParentChanged += HandleItemParentChanged;
            EventSink.ItemDeleted += HandleItemDeleted;

            SpawnRouteStore.Load();

            LoadDatabaseStreaming();

            ReconcileWorld();

            CleanupLeakedVoidCreatures();

            EventSink.AfterWorldSave -= HandleVoidCleanupAfterWorldSave;
            EventSink.AfterWorldSave += HandleVoidCleanupAfterWorldSave;

            //
            // NavPoints are not serialized, so a saved invasion resumes
            // its route here rather than after the first respawn.
            //
            InvasionRoute.ApplyAll();

            //
            // ResetAndReload() runs this again outside the startup
            // sequence; keep the content registry on the same set.
            //
            SpawnContentSource.RefreshAll();

            Timer.DelayCall(
                TimeSpan.FromSeconds(1),
                ProcessRespawnQueue);

            //
            // The SaveWatcher drives both halves of save safety: flushing
            // a coalesced save, and noticing a file changed underneath us.
            // A last-moment flush on shutdown keeps an edit made in the
            // second before the shard stopped.
            //
            //
            // ResetAndReload() runs this method again, so the subscription
            // and the watcher are made idempotent: a reset must not leave a
            // second timer ticking beside the first.
            //
            EventSink.Shutdown -= HandleShutdown;
            EventSink.Shutdown += HandleShutdown;

            if (_saveWatcher == null)
            {
                _saveWatcher = new SaveWatcher();
                _saveWatcher.Start();
            }

            //
            // ResetAndReload() reaches here again; the same idempotence as
            // the save watcher applies, or a reset leaves a second scan
            // running beside the first.
            //
            if (_proximityWatcher == null)
            {
                _proximityWatcher = new ProximityWatcher();
                _proximityWatcher.Start();
            }

            //
            // Scheduled nodes have no event to wait for: a window opens
            // and closes on the wall clock. The watcher is the clock, and
            // the same idempotence rule as above applies to ResetAndReload.
            //
            if (_scheduleWatcher == null)
            {
                _scheduleWatcher = new ScheduleWatcher();
                _scheduleWatcher.Start();
            }

            //
            // Taming has no event to subscribe to, so it is polled. Same
            // idempotence rule as the proximity and save watchers.
            //
            if (_tameWatcher == null)
            {
                _tameWatcher = new TameWatcher();
                _tameWatcher.Start();
            }

            WatchDatabase();
        }
        private static void ReconcileWorld()
        {
            foreach (var def in Definitions.Values)
            {
                var proxy = GetProxy(def.Id);

                if (proxy == null)
                {
                    ColdStart(def);
                }
                else
                {
                    WarmStart(proxy, def);
                }
            }

            //
            // Single-pass ownership rebuild.
            //
            DateTime start = DateTime.UtcNow;

            RebuildOwnershipGlobal();

            SpawnTrace.Write($"Ownership Rebuild: {(DateTime.UtcNow - start).TotalMilliseconds} ms");

            DateTime validationstart = DateTime.UtcNow;

            ValidatePopulation();

            SpawnTrace.Write($"Population Validation: {(DateTime.UtcNow - validationstart).TotalMilliseconds} ms");
        }      

        //
        // Somebody else wrote Spawns/all_spawns.json. Their edit is newer
        // than our set, so saves are blocked until an operator chooses:
        // [JsonReload adopts the file, [JsonSave replaces it with ours.
        // The check is repeated before every write as well, because a
        // save can land inside the watcher's one second window.
        //
        public static void CheckDefinitionChanges()
        {
            if (_externalChangeDetected || !DatabaseChangedOnDisk())
            {
                return;
            }

            _externalChangeDetected = true;

            Console.WriteLine(
                "[JsonSpawner] Spawns/all_spawns.json changed on disk since this shard " +
                "loaded or last wrote it (modified " +
                File.GetLastWriteTimeUtc(DatabasePath).ToString("u") + "). " +
                "Spawn saves are blocked so that edit is not overwritten. " +
                "Run [JsonReload to adopt the file, or [JsonSave to replace it " +
                "with this shard's in-memory set.");
        }

        //
        // True when the in-memory set is no longer what the file holds:
        // the guard behind every write and the signal the web editor
        // reports as "queued" / "not persisted".
        //
        public static bool DatabaseWriteBlocked =>
            _externalChangeDetected || DatabaseChangedOnDisk();
        private static void ColdStart(SpawnDefinition def)
        {
            var proxy =
                new JsonSpawnerProxy(
                    def.Id,
                    $"JsonSpawner:{def.Id}");

            proxy.BeginInitialization();

            proxy.MoveToWorld(
                def.Location,
                def.Map);

            proxy.EndInitialization();

            ActiveStates[def.Id] =
                new ActiveSpawnState(def);

            SeedInitialWorld(
                ActiveStates[def.Id]);

            Debug(
                $"ColdStart(): {def.Id}");
        }
        private static void WarmStart(
    JsonSpawnerProxy proxy,
    SpawnDefinition def)
        {
            Debug(
                $"WarmStart(): {def.Id}");

            if (!ActiveStates.ContainsKey(def.Id))
            {
                ActiveStates[def.Id] =
                    new ActiveSpawnState(def);
            }

            RegisterProxyObject(proxy);
        }
        private static void RebuildOwnershipGlobal()
        {
            SpawnTrace.Write("ENTER RebuildOwnershipGlobal");

            Ownership.Clear();

            //
            // Reset all runtime state.
            //
            foreach (var state in ActiveStates.Values)
            {
                state.ClearEntities();

                foreach (var entry in state.Definition.SpawnEntries)
                {
                    entry.CurrentCount = 0;
                }
            }

            //
            // Mobiles
            //
            foreach (Mobile mob in World.Mobiles.Values)
            {
                if (mob == null || mob.Deleted)
                {
                    continue;
                }

                var attachment =
                    XmlAttach.FindAttachment(
                        mob,
                        typeof(JsonSpawnerAttachment))
                    as JsonSpawnerAttachment;

                if (attachment == null)
                {
                    continue;
                }

                if (!ActiveStates.TryGetValue(
                        attachment.SpawnerId,
                        out var state))
                {
                    continue;
                }

                Ownership[mob] =
                    (attachment.SpawnerId, state, attachment.SpawnEntryId);

                state.RegisterEntity(mob);

                var entry =
                    ResolveSpawnEntry(
                        state,
                        attachment);

                if (entry != null)
                {
                    entry.CurrentCount++;
                }
            }

            //
            // Items
            //
            foreach (Item item in World.Items.Values)
            {
                if (item == null ||
                    item.Deleted ||
                    item is JsonSpawnerProxy)
                {
                    continue;
                }

                var attachment =
                    XmlAttach.FindAttachment(
                        item,
                        typeof(JsonSpawnerAttachment))
                    as JsonSpawnerAttachment;

                if (attachment == null)
                {
                    continue;
                }

                //
                // An item inside a container or a mobile was looted
                // before the restart. It is spent: it must not count
                // toward the node's population again.
                //
                if (item.Parent != null)
                {
                    continue;
                }

                if (!ActiveStates.TryGetValue(
                        attachment.SpawnerId,
                        out var state))
                {
                    continue;
                }

                Ownership[item] =
                    (attachment.SpawnerId, state, attachment.SpawnEntryId);

                state.RegisterEntity(item);

                var entry =
                    ResolveSpawnEntry(
                        state,
                        attachment);

                if (entry != null)
                {
                    entry.CurrentCount++;
                }
            }
            SpawnTrace.Write($"Ownership Count = {Ownership.Count}");
            SpawnTrace.Write("EXIT RebuildOwnershipGlobal");
        }

        //
        // A template that cannot stack has to ignore the entry's Stack
        // flag. Without this guard a sword entry ticked Stack keeps
        // exactly one sword, because the population maths below treat a
        // stack entry as a single entity.
        //
        private static readonly Dictionary<string, bool> StackableTemplates =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        //
        // Stackable is decided by the built item, not by its type, so the
        // answer comes from building one and asking it. The probe is
        // cached per template and dropped on reload, because a definition
        // can be repointed at a different base type.
        //
        public static bool CanStack(SpawnEntry entry)
        {
            if (entry == null ||
                String.IsNullOrWhiteSpace(entry.TemplateName))
            {
                return false;
            }

            if (StackableTemplates.TryGetValue(
                    entry.TemplateName,
                    out bool cached))
            {
                return cached;
            }

            object probe = null;

            try
            {
                probe = CreateEntity(entry);

                if (probe is Item item)
                {
                    StackableTemplates[entry.TemplateName] =
                        item.Stackable;

                    return item.Stackable;
                }

                //
                // A creature cannot stack. A template that did not
                // resolve is not cached: the definition may be authored
                // later, and caching false would outlive the fix.
                //
                if (probe != null)
                {
                    StackableTemplates[entry.TemplateName] = false;
                }

                return false;
            }
            catch
            {
                return false;
            }
            finally
            {
                //
                // In the world the moment it is constructed, so it has to
                // go again whatever happened above.
                //
                if (probe is Mobile mob)
                    mob.Delete();
                else if (probe is Item built)
                    built.Delete();
            }
        }

        //
        // The authored flag means something only for a template that can
        // actually stack, so every reader asks this instead of the raw
        // flag. The gump, the web save and the spawn path all agree on
        // the answer because they use the same probe.
        //
        public static bool UsesStack(SpawnEntry entry)
        {
            return entry != null &&
                   entry.SpawnAsStack &&
                   CanStack(entry);
        }

        //
        // Hard ceiling for an entry: the authored maximum, and one for
        // a stack spawn (the range is the stack amount there).
        //
        private static int GetMaxPopulation(SpawnEntry entry)
        {
            if (entry == null)
            {
                return 0;
            }

            if (UsesStack(entry))
            {
                return 1;
            }

            return Math.Max(1, Math.Max(entry.MinCount, entry.MaxCount));
        }

        //
        // The population a fill aims for, rolled inside the authored
        // range each time. Min 5 / Max 10 therefore seeds anywhere from
        // five to ten, and a later refill can aim for a different point
        // in the same band without ever passing the ceiling.
        //
        private static int RollPopulationTarget(SpawnEntry entry)
        {
            if (entry == null)
            {
                return 0;
            }

            if (UsesStack(entry))
            {
                return 1;
            }

            int min = Math.Max(1, entry.MinCount);
            int max = Math.Max(min, entry.MaxCount);

            return Utility.RandomMinMax(min, max);
        }

        //
        // Respawns already waiting their turn. They occupy capacity, so
        // a fill must subtract them or it will overshoot the ceiling
        // when the queued ones finally land.
        //
        private static int CountQueued(
            ActiveSpawnState state,
            SpawnEntry entry)
        {
            int count = 0;

            foreach (PendingRespawnNode node in RespawnQueue)
            {
                if (node != null &&
                    node.SpawnState == state &&
                    node.TargetEntry == entry)
                {
                    count++;
                }
            }

            return count;
        }

        //
        // ============================================================
        //  TIER HELPERS
        // ============================================================
        //

        //
        // Entries authored before tiers existed (and the gump's blank
        // fields) carry Tier 0, which never matches the base tier.
        //
        private static int NormalizeTier(SpawnEntry entry)
        {
            return entry == null || entry.Tier < 1
                ? 1
                : entry.Tier;
        }

        private static int[] GetTiers(SpawnDefinition def)
        {
            if (def?.SpawnEntries == null)
            {
                return Array.Empty<int>();
            }

            return def.SpawnEntries
                .Where(e => e != null)
                .Select(NormalizeTier)
                .Distinct()
                .OrderBy(t => t)
                .ToArray();
        }

        private static int GetBaseTier(SpawnDefinition def)
        {
            int[] tiers = GetTiers(def);

            return tiers.Length == 0 ? 1 : tiers[0];
        }

        //
        // A progressive node only keeps the entries of its current
        // tier in the world. A non-progressive node uses every entry.
        //
        private static bool IsEntryActive(
            ActiveSpawnState state,
            SpawnEntry entry)
        {
            if (state == null ||
                state.Definition == null ||
                entry == null)
            {
                return false;
            }

            if (!state.Definition.IsProgressive)
            {
                return true;
            }

            return NormalizeTier(entry) == Math.Max(1, state.CurrentTier);
        }

        //
        // "kind": "proximity" with a TriggerRange turns a node into a
        // trigger: nothing fills until a player is inside that many tiles.
        // This is the shape XmlSpawner's ProximityRange had, and it is what
        // TwistedWealdTrigger1-4 relied on.
        //
        public static bool IsProximityGated(SpawnDefinition def)
        {
            return def != null &&
                   def.TriggerRange >= 0 &&
                   string.Equals(
                       def.Kind ?? string.Empty,
                       "proximity",
                       StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsProximitySatisfied(ActiveSpawnState state)
        {
            SpawnDefinition def = state?.Definition;

            if (!IsProximityGated(def))
            {
                return true;
            }

            Map map = def.Map;

            if (map == null || map == Map.Internal)
            {
                return false;
            }

            IPooledEnumerable eable = map.GetMobilesInRange(def.Location, def.TriggerRange);

            try
            {
                foreach (Mobile m in eable)
                {
                    if (m != null && m.Player && m.Alive && m.Map == map)
                    {
                        return true;
                    }
                }
            }
            finally
            {
                eable.Free();
            }

            return false;
        }

        //
        // Clears a node that has given up, after an operator has moved it
        // or restored the template. Runtime-only state, so a restart does
        // the same thing.
        //
        public static void ResetAbandoned(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return;
            }

            if (ActiveStates.TryGetValue(id, out ActiveSpawnState state) &&
                state != null)
            {
                state.Abandoned = false;
                state.ConsecutiveFillFailures = 0;
            }
        }

        //
        // Shape migration. Every node in the database predates
        // SchemaVersion, so every node arrives here as v0. Bump
        // CurrentSchemaVersion and add a branch when a field needs more
        // than its default to mean the right thing for old content.
        //
        private static void MigrateNode(SpawnDefinition def)
        {
            if (def == null)
            {
                return;
            }

            if (def.SchemaVersion < 1)
            {
                // v0 -> v1: TriggerRange did not exist. -1 means "no gate",
                // which is what every historical node was, so nothing to do
                // beyond clamping a hand-typed negative.
                if (def.TriggerRange < -1)
                {
                    def.TriggerRange = -1;
                }
            }

            def.SchemaVersion = CurrentSchemaVersion;
        }

        //
        // Kills needed to leave a tier. Zero (or no entry at all) means
        // the node stays in that tier.
        //
        private static int GetRequiredKills(SpawnDefinition def, int tier)
        {
            if (def?.TierAdvancementKills == null)
            {
                return 0;
            }

            return def.TierAdvancementKills.TryGetValue(tier, out int kills) &&
                   kills > 0
                ? kills
                : 0;
        }

        //
        // Return a node to its first tier and forget partial progress.
        //
        private static void ResetProgression(ActiveSpawnState state)
        {
            if (state == null || state.Definition == null)
            {
                return;
            }

            state.CurrentTier = GetBaseTier(state.Definition);
            state.KillsInCurrentTier = 0;
            state.LastProgressiveActivity = DateTime.UtcNow;
        }

        //
        // Items and mobiles share the JSON schema, so an entry is
        // classified by its template's base type.
        //
        private static bool IsItemEntry(SpawnEntry entry)
        {
            if (entry == null ||
                String.IsNullOrWhiteSpace(entry.TemplateName))
            {
                return false;
            }

            if (ItemTemplates.TryGetValue(entry.TemplateName, out bool cached))
            {
                return cached;
            }

            //
            // A definition declares its own kind, so a spawn node can
            // point at one without the engine guessing from a class.
            //
            if (DefinitionSpawner.TryFind(
                    entry.TemplateName,
                    out string definitionPath))
            {
                bool definedItem =
                    DefinitionSpawner.IsItemDefinition(definitionPath);

                ItemTemplates[entry.TemplateName] = definedItem;

                return definedItem;
            }

            Type t = ScriptCompiler.FindTypeByName(entry.TemplateName);

            bool isItem =
                t != null && typeof(Item).IsAssignableFrom(t);

            ItemTemplates[entry.TemplateName] = isItem;

            return isItem;
        }
        //
        // Spawning can fail (unknown template, blocked tile, mobile
        // deleted on arrival). Retry a few times, then give up so one
        // bad entry can never spin the server at boot.
        //
        private const int MaxSpawnAttempts = 3;

        //
        // A proximity node is polled, not scheduled: fill only while a
        // player is inside its TriggerRange. Two seconds is the walk-in
        // window, and the walk is over the handful of trigger nodes, not
        // the whole database.
        //
        private const int ProximityScanSeconds = 2;

        //
        // How often a scheduled node checks its window. Five seconds is
        // well inside a minute-wide window and the scan only tests a flag
        // on each node, so it does not walk the world.
        //
        private const int ScheduleScanSeconds = 5;

        //
        // How often a tamed creature is noticed and released. Nothing
        // breaks if this is slow: the slot is freed a few seconds late
        // and the replacement waits on the node's own delay anyway. The
        // scan walks each node's own LiveEntities, never the world.
        //
        private const int TameScanSeconds = 5;

        //
        // Failed fills in a row before a node stops trying. Ten is
        // roughly ten respawn cycles: long enough that a transient
        // blockage is not punished, short enough that a node underwater
        // stops burning attempts within a play session.
        //
        private const int AbandonAfterFailedFills = 10;

        //
        // Shape version stamped on every loaded node. Bump this and add a
        // case to MigrateNode() whenever SpawnDefinition gains a field that
        // older nodes cannot express.
        //
        private const int CurrentSchemaVersion = 1;

        private static ProximityWatcher _proximityWatcher;

        private static TameWatcher _tameWatcher;

        private static ScheduleWatcher _scheduleWatcher;

        private static string _lastSpawnError;

        //
        // Nodes whose repeat could not name a next window, so the scan
        // says so once instead of every five seconds. A rule that asks
        // for the 5th of a weekday in a month that never has one is the
        // only way to reach this.
        //
        private static readonly HashSet<string> _stuckSchedules =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static void FillPopulation(
            ActiveSpawnState state,
            SpawnEntry entry)
        {
            FillPopulation(state, entry, false);
        }

        //
        // Fill up to the rolled target, never past MaxCount, and always
        // allow for respawns already queued. `singleRespawn` is used by
        // the queue: the node that just fired is owed at least one
        // creature, and may take any spare capacity it can reach.
        //
        private static void FillPopulation(
            ActiveSpawnState state,
            SpawnEntry entry,
            bool singleRespawn)
        {
            //
            // A scheduled node fills only inside its window. This gate is
            // the one place every fill passes: the initial reconcile, the
            // web editor's respawn, the respawn queue and the proximity
            // scan all reach here, so a closed node stays empty whichever
            // path asks. A node without a window is always open.
            //
            if (!SpawnSchedule.IsOpen(state?.Definition, DateTime.UtcNow))
            {
                return;
            }

            //
            // A node with a TotalCap is a pool, not one slot per entry, so
            // an entry cannot be filled on its own: the free slots belong
            // to the node and the pick is weighted across all of it.
            //
            if (state?.Definition != null && state.Definition.TotalCap > 0)
            {
                FillCappedPool(state);

                return;
            }

            if (!IsEntryActive(state, entry))
            {
                return;
            }

            if (state.Abandoned)
            {
                return;
            }

            //
            // A proximity node is inert until someone walks up. The
            // ProximityWatcher comes back for it; ReconcileWorld, the
            // respawn queue and [JsonReload do not.
            //
            if (!IsProximitySatisfied(state))
            {
                return;
            }

            int max = GetMaxPopulation(entry);

            if (max <= 0)
            {
                return;
            }

            int queued = CountQueued(state, entry);
            int room = max - entry.CurrentCount - queued;

            if (room <= 0)
            {
                return;
            }

            int target = RollPopulationTarget(entry);
            int wanted = target - entry.CurrentCount - queued;

            wanted = singleRespawn
                ? Math.Max(1, wanted)
                : Math.Max(0, wanted);

            wanted = Math.Min(wanted, room);

            if (wanted <= 0)
            {
                return;
            }

            int failures = 0;

            _lastSpawnError = null;

            while (wanted > 0 && failures < MaxSpawnAttempts)
            {
                int before = entry.CurrentCount;

                SpawnEntity(state, entry);

                if (entry.CurrentCount > before)
                {
                    failures = 0;
                    wanted--;
                }
                else
                {
                    failures++;
                }
            }

            if (wanted <= 0)
            {
                state.ConsecutiveFillFailures = 0;

                return;
            }

            state.ConsecutiveFillFailures++;

            Console.WriteLine(
                $"[JsonSpawner] {state.Definition?.Id}: " +
                $"{entry.TemplateName} at {entry.CurrentCount}/" +
                $"{target} ({room} room, {queued} queued) " +
                $"after {MaxSpawnAttempts} failed attempts " +
                $"({_lastSpawnError ?? "no error reported"}).");

            if (state.ConsecutiveFillFailures >= AbandonAfterFailedFills &&
                !state.Abandoned)
            {
                state.Abandoned = true;

                Console.WriteLine(
                    $"[JsonSpawner] {state.Definition?.Id}: abandoned after " +
                    $"{state.ConsecutiveFillFailures} consecutive failed fills. " +
                    "Move the node, fix the template, or clear the flag in the " +
                    "spawn manager; this is reset by a restart as well.");
            }
        }

        //
        // Fill a node that has a TotalCap. The cap is what the node holds,
        // not one creature per entry, so each free slot is drawn from the
        // whole pool by SpawnEntry.Weight: a 19-object pool with a cap of 3
        // keeps three, and the objects the author marked probable are the
        // ones that turn up. Every entry still obeys its own MaxCount, so a
        // weight can never push one template past the number its author
        // allowed.
        //
        private static void FillCappedPool(ActiveSpawnState state)
        {
            SpawnDefinition def = state?.Definition;

            if (def == null || def.TotalCap <= 0)
            {
                return;
            }

            if (state.Abandoned || !IsProximitySatisfied(state))
            {
                return;
            }

            _lastSpawnError = null;

            int failures = 0;

            while (failures < MaxSpawnAttempts &&
                   GetNodePopulation(state) < def.TotalCap)
            {
                SpawnEntry pick = PickWeighted(state);

                //
                // Every entry is at its own MaxCount, so the pool is as
                // full as its entries allow. Nothing failed.
                //
                if (pick == null)
                {
                    break;
                }

                int before = pick.CurrentCount;

                SpawnEntity(state, pick);

                failures = pick.CurrentCount > before
                    ? 0
                    : failures + 1;
            }

            //
            // Only MaxSpawnAttempts failures in a row reach here as a
            // failure. A full pool and an exhausted one both clear the
            // counter.
            //
            if (failures < MaxSpawnAttempts)
            {
                state.ConsecutiveFillFailures = 0;

                return;
            }

            state.ConsecutiveFillFailures++;

            Console.WriteLine(
                $"[JsonSpawner] {def.Id}: pool at {GetNodePopulation(state)}/" +
                $"{def.TotalCap} after {MaxSpawnAttempts} failed attempts " +
                $"({_lastSpawnError ?? "no error reported"}).");

            if (state.ConsecutiveFillFailures >= AbandonAfterFailedFills &&
                !state.Abandoned)
            {
                state.Abandoned = true;

                Console.WriteLine(
                    $"[JsonSpawner] {def.Id}: abandoned after " +
                    $"{state.ConsecutiveFillFailures} consecutive failed fills. " +
                    "Move the node, fix the template, or clear the flag in the " +
                    "spawn manager; this is reset by a restart as well.");
            }
        }

        //
        // Live plus queued, over the whole node. A queued respawn already
        // reserves its slot, so a pool cannot overshoot when it lands.
        //
        private static int GetNodePopulation(ActiveSpawnState state)
        {
            int total = 0;

            List<SpawnEntry> entries =
                state?.Definition?.SpawnEntries;

            if (entries == null)
            {
                return 0;
            }

            foreach (SpawnEntry entry in entries)
            {
                if (entry == null)
                {
                    continue;
                }

                total += entry.CurrentCount + CountQueued(state, entry);
            }

            return total;
        }

        //
        // One slot of a capped pool, chosen by weight in a single pass.
        // The key is an exponential draw scaled by the weight, so the
        // smallest key is a weighted pick; a weight of zero or less counts
        // as 1, which is flat behaviour. Entries at their own MaxCount, or
        // outside the active tier, are not candidates.
        //
        private static SpawnEntry PickWeighted(ActiveSpawnState state)
        {
            SpawnEntry pick = null;
            double best = double.MaxValue;

            foreach (SpawnEntry entry in state.Definition.SpawnEntries)
            {
                if (entry == null ||
                    !IsEntryActive(state, entry) ||
                    entry.CurrentCount + CountQueued(state, entry) >=
                    GetMaxPopulation(entry))
                {
                    continue;
                }

                int weight = entry.Weight > 0 ? entry.Weight : 1;
                double roll = 1.0 - Utility.RandomDouble();
                double key = -Math.Log(roll <= 0.0 ? 1e-9 : roll) / weight;

                if (key < best)
                {
                    best = key;
                    pick = entry;
                }
            }

            return pick;
        }

        private static void ValidatePopulation()
        {
                        SpawnTrace.Write("ENTER ValidatePopulation");

            SpawnTrace.Write($"ValidatePopulation: States={ActiveStates.Count}");

            //
            // Tamed creatures go before the fill, so a slot freed here is
            // queued on the normal delay rather than refilled at once.
            //
            ReleaseControlledCreatures();

            foreach (var state in ActiveStates.Values)
            {
                foreach (var entry
                    in state.Definition.SpawnEntries)
                {
                    FillPopulation(state, entry);
                }          
            }
            
            SpawnTrace.Write("EXIT ValidatePopulation");
        }

        //
        // ============================================================
        //  STREAMING JSON LOAD (NO HANGS)
        // ============================================================
        //

        private static void LoadDatabaseStreaming()
        {
            SpawnTrace.Write($"[JsonSpawner] DatabasePath={DatabasePath}");
            Definitions.Clear();
            ActiveStates.Clear();
            Ownership.Clear();
            RespawnQueue.Clear();

            if (!File.Exists(DatabasePath))
            {
                SpawnTrace.Write("[JsonSpawner] No JSON database found.");
                return;
            }

            try
            {
                using var reader = new StreamReader(DatabasePath);
                string json = reader.ReadToEnd();

                var opts = new JsonSerializerOptions
                {

                };

                var defs = JsonSerializer.Deserialize<List<SpawnDefinition>>(json, opts);

                SpawnTrace.Write("******** JSON DESERIALIZED ********");

                if (defs != null)
                {
                    SpawnTrace.Write($"Definition Count = {defs.Count}");

                    var town = defs.Find(x => x.Id == "TownsPeople#8");

                    if (town != null)
                    {
                        SpawnTrace.Write(
                            $"TOWN CHECK: Map={town.Map?.Name}");
                    }
                }

                else if (defs == null)
                {
                    SpawnTrace.Write("[JsonSpawner] JSON database empty.");
                    return;
                }

                foreach (var def in defs)
                {
                    SpawnTrace.Write($"LOAD CHECK: Id={def.Id} Map={def.Map?.Name}");

                    if (def == null || string.IsNullOrWhiteSpace(def.Id))
                        continue;

                    MigrateNode(def);

                    Definitions[def.Id] = def;
                    ActiveStates[def.Id] = new ActiveSpawnState(def);
                }

                SpawnTrace.Write($"Definitions Deserialized = {defs.Count}");
                SpawnTrace.Write($"First Definition Map = {defs[0].Map?.Name}");

                SpawnTrace.Write($"[JsonSpawner] Loaded {Definitions.Count} definitions.");

                //
                // The file is what this shard has seen; a newer mtime from
                // here on means an external edit. Any pending save was
                // either just flushed by Reload() or deliberately dropped
                // in favour of the file.
                //
                _lastDefinitionWriteTime = File.GetLastWriteTimeUtc(DatabasePath);
                _lastKnownHash = HashOfFile(DatabasePath);
                _externalChangeDetected = false;
                _savePending = false;
            }
            catch (Exception ex)
            {
                SpawnTrace.Write($"[JsonSpawner] JSON load failed: {ex.Message}");
            }
        }

        //
        // ============================================================
        //  DEFINITION CHANGE DETECTION
        // ============================================================
        //
        // CheckDefinitionChanges() (defined beside ReconcileWorld) is the
        // single implementation, and SaveWatcher calls it once a second.
        // The earlier CheckForDefinitionChanges() / ReconcileChangedNodes()
        // pair was a second copy of the same idea, had no callers, and
        // reloaded without Reconciling the world, so it was removed rather
        // than wired up twice.
        //
        private static Map ResolveMap(string mapName)
        {
            switch ((mapName ?? String.Empty).Trim().ToLowerInvariant())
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
                case "ter mur":
                    return Map.TerMur;

                default:
                    SpawnTrace.Write(
                        $"[JsonSpawner] Unknown map '{mapName}'");

                    return Map.Internal;
            }
        }
        public static void Reload()
        {
            Debug("Reload()");

            //
            // A coalesced save still waiting in memory is newer than the
            // file, so write it before adopting the file or the edit is
            // lost. Skipped when the file changed on disk, because then
            // the file is the newer copy and the guard applies.
            //
            if (_savePending && !DatabaseChangedOnDisk())
            {
                SaveDatabaseNow(false);
            }

            SpawnRouteStore.Load();

            LoadDatabaseStreaming();

            //
            // Templates may now resolve to different types - or to
            // definitions that did not exist before - so the stackable
            // probes have to be taken again.
            //
            StackableTemplates.Clear();

            ReconcileWorld();

            //
            // The definition set was replaced wholesale, so a live
            // invasion's route has to be reapplied from the new file.
            //
            InvasionRoute.ApplyAll();

            //
            // The definition set was replaced wholesale; mirror it into
            // Crucible's content registry so reference reports and the
            // delete guard see the nodes that actually exist now.
            //
            SpawnContentSource.RefreshAll();
        }
        private static readonly bool DebugEnabled = false;

        private static void Debug(string msg)
        {
            if (DebugEnabled)
                SpawnTrace.Write(
                    $"[JsonSpawner] {msg}");
        }
        public static void ResetAndReload()
        {
            //
            // A reload can change a definition's base type, so the cached
            // spawn surfaces are re-probed from the new content.
            //
            TileValidator.ClearSurfaceCache();

            _initialized = false;
            Initialize();
        }
        //
        // ============================================================
        //  SAVE DATABASE
        // ============================================================
        //

        //
        // Queues a write; SaveWatcher flushes it within one window. Every
        // existing mutation path keeps calling this and can now tell
        // whether the change will reach disk: false means the file changed
        // underneath us and the write was refused.
        //
        public static bool ForceSaveDatabase()
        {
            if (DatabaseWriteBlocked)
            {
                CheckDefinitionChanges();

                Console.WriteLine(
                    "[JsonSpawner] Save skipped: Spawns/all_spawns.json changed on disk. " +
                    "Run [JsonReload to adopt that file, or [JsonSave to overwrite it.");

                return false;
            }

            if (!_savePending)
            {
                _savePending = true;
                _savePendingSince = DateTime.UtcNow;
            }

            return true;
        }

        //
        // Serializes the set and swaps it in through a temp file. A crash,
        // a full disk or a sync client can then never leave a half written
        // database: the old file survives until the move succeeds. force
        // is the operator's deliberate override of the external-change
        // guard ([JsonSave), never the default.
        //
        public static bool SaveDatabaseNow(bool force)
        {
            if (!force && DatabaseWriteBlocked)
            {
                CheckDefinitionChanges();

                return false;
            }

            try
            {
                var opts = new JsonSerializerOptions
                {
                    WriteIndented = true,

                };

                string json = JsonSerializer.Serialize(Definitions.Values.ToList(), opts);

                _lastKnownHash = WriteAtomically(DatabasePath, json);

                _savePending = false;

                if (force)
                {
                    _externalChangeDetected = false;
                }

                _lastDefinitionWriteTime = File.GetLastWriteTimeUtc(DatabasePath);

                SpawnTrace.Write("[JsonSpawner] Database saved.");

                return true;
            }
            catch (Exception ex)
            {
                SpawnTrace.Write($"[JsonSpawner] Save failed: {ex.Message}");

                //
                // The set stays pending, so the watcher retries every
                // second; throttle the log so a stuck file cannot bury
                // the console one line at a time.
                //
                if ((DateTime.UtcNow - _lastSaveFailureUtc).TotalSeconds >= 10)
                {
                    _lastSaveFailureUtc = DateTime.UtcNow;

                    Console.WriteLine($"[JsonSpawner] Save failed: {ex.Message}");
                }

                return false;
            }
        }

        private static bool DatabaseChangedOnDisk()
        {
            if (_lastDefinitionWriteTime == DateTime.MinValue ||
                !File.Exists(DatabasePath))
            {
                return false;
            }

            DateTime current = File.GetLastWriteTimeUtc(DatabasePath);

            if (current <= _lastDefinitionWriteTime)
            {
                return false;
            }

            //
            // The mtime moved; that alone does not prove the content did
            // (OneDrive, a scanner, a restore). Compare bytes, and treat a
            // touching write as our own file rather than blocking saves
            // that never needed blocking. The 9.8 MB read happens only
            // when the mtime moved, never on the hot path.
            //
            string hash = HashOfFile(DatabasePath);

            if (hash != null &&
                string.Equals(hash, _lastKnownHash, StringComparison.Ordinal))
            {
                _lastDefinitionWriteTime = current;

                return false;
            }

            return true;
        }

        private static string HashOfFile(string path)
        {
            try
            {
                return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            }
            catch (Exception ex)
            {
                SpawnTrace.Write($"[JsonSpawner] Hash failed: {ex.Message}");

                return null;
            }
        }

        private static string WriteAtomically(string path, string contents)
        {
            //
            // The temp name keeps a .json extension so the repository's
            // "*.json is content, not source" ignore rule covers the
            // half written file too.
            //
            string temp = Path.ChangeExtension(path, ".tmp.json");

            byte[] payload = new UTF8Encoding(false).GetBytes(contents);

            File.WriteAllBytes(temp, payload);

            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temp, path, true);

                    return Convert.ToHexString(SHA256.HashData(payload));
                }
                catch (IOException) when (attempt < DatabaseWriteAttempts)
                {
                    //
                    // A sync client, virus scanner or open editor can hold
                    // the target briefly. Retrying for ~450 ms beats
                    // dropping the save; it runs on the world thread, so
                    // the retry window stays short.
                    //
                    System.Threading.Thread.Sleep(150);
                }
            }
        }

        private static void WatchDatabase()
        {
            if (_savePending)
            {
                if ((DateTime.UtcNow - _savePendingSince).TotalMilliseconds <
                    SaveCoalesceMilliseconds)
                {
                    return;
                }

                SaveDatabaseNow(false);

                return;
            }

            CheckDefinitionChanges();
        }

        private static void HandleShutdown(ShutdownEventArgs e)
        {
            if (_savePending)
            {
                SaveDatabaseNow(false);
            }
        }

        //
        // One tick a second: flush a coalesced save, or look for an
        // external edit. Timers run on the world thread, the same thread
        // as every save, so no lock is involved.
        //
        //
        // The only states that need a poll. Everything else fills from
        // ReconcileWorld and from the respawn queue, both event-driven.
        //
        private sealed class ProximityWatcher : Timer
        {
            public ProximityWatcher()
                : base(
                    TimeSpan.FromSeconds(ProximityScanSeconds),
                    TimeSpan.FromSeconds(ProximityScanSeconds))
            {
            }

            protected override void OnTick()
            {
                try
                {
                    foreach (var state in ActiveStates.Values)
                    {
                        if (state?.Definition == null ||
                            state.Abandoned ||
                            !IsProximityGated(state.Definition))
                        {
                            continue;
                        }

                        if (!IsProximitySatisfied(state))
                        {
                            continue;
                        }

                        foreach (var entry in state.Definition.SpawnEntries)
                        {
                            FillPopulation(state, entry);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"[JsonSpawner] Proximity scan failed: {ex.Message}");
                }
            }
        }

        //
        // One tick every few seconds over the nodes that carry a window.
        // A node whose window is open tops itself up; a node whose window
        // closed has its creatures removed, and either waits for the next
        // window or deletes itself. The scan is a flag test per node, so
        // the cost does not depend on the size of the node.
        //
        private sealed class ScheduleWatcher : Timer
        {
            public ScheduleWatcher()
                : base(
                    TimeSpan.FromSeconds(ScheduleScanSeconds),
                    TimeSpan.FromSeconds(ScheduleScanSeconds))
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
                    Console.WriteLine(
                        $"[JsonSpawner] Schedule scan failed: {ex.Message}");
                }
            }
        }

        private static void CheckSchedules()
        {
            DateTime now = DateTime.UtcNow;

            List<string> expired = null;

            foreach (var state in ActiveStates.Values.ToList())
            {
                SpawnDefinition def = state?.Definition;

                if (!SpawnSchedule.HasWindow(def))
                {
                    continue;
                }

                if (SpawnSchedule.Expired(def, now))
                {
                    EndWindow(state);

                    if (def.ScheduleRepeat)
                    {
                        if (!SpawnSchedule.Advance(def, now))
                        {
                            if (_stuckSchedules.Add(def.Id))
                            {
                                Console.WriteLine(
                                    $"[JsonSpawner] {def.Id}: no next window for " +
                                    $"{SpawnSchedule.PeriodText(def)}; the node stays closed. " +
                                    "Fix the rule in the spawn manager.");
                            }

                            continue;
                        }

                        _stuckSchedules.Remove(def.Id);

                        ForceSaveDatabase();

                        Console.WriteLine(
                            $"[JsonSpawner] {def.Id}: window closed; " +
                            $"next window {def.ScheduleStart:u} to " +
                            $"{def.ScheduleEnd:u} ({SpawnSchedule.PeriodText(def)}).");

                        continue;
                    }

                    if (expired == null)
                        expired = new List<string>();

                    expired.Add(def.Id);

                    continue;
                }

                if (!SpawnSchedule.IsOpen(def, now))
                {
                    continue;
                }

                foreach (SpawnEntry entry in def.SpawnEntries.ToList())
                {
                    FillPopulation(state, entry);
                }
            }

            if (expired == null)
            {
                return;
            }

            //
            // A one-off node is removed the same way the node panel
            // removes one: DeleteNode first, then its world marker, so the
            // proxy cannot recreate the definition on its next move.
            //
            foreach (string id in expired)
            {
                JsonSpawnerProxy proxy = GetProxy(id);

                DeleteNode(id);

                if (proxy != null && !proxy.Deleted)
                {
                    proxy.Delete();
                }

                Console.WriteLine(
                    $"[JsonSpawner] {id}: one-off schedule expired; node deleted.");
            }
        }

        //
        // Take the creatures of a node out of the world without queueing
        // their respawn: the window closed, so the node owes nothing until
        // it opens again.
        //
        private static void EndWindow(ActiveSpawnState state)
        {
            if (state == null || state.Definition == null)
            {
                return;
            }

            foreach (var entity in state.LiveEntities.ToList())
            {
                RetireEntity(entity);
            }

            foreach (var kv in Ownership.Where(k => k.Value.State == state).ToList())
            {
                RetireEntity(kv.Key);
            }

            foreach (var entry in state.Definition.SpawnEntries)
            {
                entry.CurrentCount = 0;
            }

            state.ClearEntities();
            state.ResetRouteOutcome();

            RespawnQueue.RemoveAll(
                r => r != null && r.SpawnState == state);
        }

        //
        // Releases creatures that have become controlled since the last
        // pass. Taming is not an EventSink event in this tree, and the
        // alternatives (hooking SetControlMaster, stabling and the GM
        // command) would put framework code in Server/ for one rule.
        //
        private sealed class TameWatcher : Timer
        {
            public TameWatcher()
                : base(
                    TimeSpan.FromSeconds(TameScanSeconds),
                    TimeSpan.FromSeconds(TameScanSeconds))
            {
            }

            protected override void OnTick()
            {
                try
                {
                    ReleaseControlledCreatures();
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"[JsonSpawner] Tame scan failed: {ex.Message}");
                }
            }
        }

        private sealed class SaveWatcher : Timer
        {
            public SaveWatcher()
                : base(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1))
            {
            }

            protected override void OnTick()
            {
                try
                {
                    WatchDatabase();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[JsonSpawner] save watch failed: {ex.Message}");
                }
            }
        }

        //
        // ============================================================
        //  PROXY REGISTRATION
        // ============================================================
        //

        public static void RegisterProxyObject(JsonSpawnerProxy proxy)
        {
            if (proxy == null || string.IsNullOrWhiteSpace(proxy.SpawnerId))
                return;

            if (!Definitions.TryGetValue(proxy.SpawnerId, out var def))
                return;

            if (!ActiveStates.ContainsKey(proxy.SpawnerId))
                ActiveStates[proxy.SpawnerId] = new ActiveSpawnState(def);
        }

        public static JsonSpawnerProxy GetProxy(string id)
        {
            foreach (var item in World.Items.Values)
            {
                if (item is JsonSpawnerProxy proxy && proxy.SpawnerId == id)
                    return proxy;
            }
            return null;
        }

        //
        // ============================================================
        //  CREATE MANUAL SPAWN DEFINITION
        // ============================================================
        //

        public static void CreateManualSpawnDefinition(string id, Point3D loc, Map map)
        {
            var def = new SpawnDefinition
            {
                Id = id,
                Map = map,
                Location = loc,
                Radius = 10,
                MinDelay = TimeSpan.FromSeconds(30),
                MaxDelay = TimeSpan.FromSeconds(60),
                IsProgressive = false,
                SpawnEntries = new List<SpawnEntry>(),
                TierAdvancementKills = new Dictionary<int, int>()
            };

            Definitions[id] = def;
            ActiveStates[id] = new ActiveSpawnState(def);

            SpawnContentSource.Refresh(def);

            ForceSaveDatabase();
        }

        //
        // ============================================================
        //  UPDATE DEFINITION
        // ============================================================
        //

        public static void UpdateSpawnDefinition(
            string id,
            SpawnDefinition updated)
        {
            if (updated == null ||
                String.IsNullOrWhiteSpace(id))
            {
                return;
            }

            Definitions[id] = updated;

            SpawnContentSource.Refresh(updated);

            //
            // Keep the live runtime state. Replacing it here orphans
            // every entity the node already owns: the new state
            // starts empty, so the engine believes the node has no
            // spawns and creates duplicates.
            //
            if (ActiveStates.TryGetValue(id, out var state))
            {
                state.Definition = updated;
            }
            else
            {
                state = new ActiveSpawnState(updated);

                ActiveStates[id] = state;
            }

            RecountState(state);
        }

        //
        // Rebuild per-entry counts from the entities a node owns.
        //
        // Every spawned entity carries a JsonSpawnerAttachment, so
        // the world is authoritative: after an entry list is edited
        // in place the counts can always be recovered from it.
        //
        public static void RecountState(ActiveSpawnState state)
        {
            if (state == null ||
                state.Definition == null)
            {
                return;
            }

            foreach (var entry in state.Definition.SpawnEntries)
            {
                entry.CurrentCount = 0;
            }

            foreach (var entity in state.LiveEntities.ToList())
            {
                if (!IsEntityAlive(entity))
                {
                    state.UnregisterEntity(entity);

                    continue;
                }

                var attachment =
                    FindAttachment(entity);

                if (attachment == null)
                {
                    continue;
                }

                var entry =
                    ResolveSpawnEntry(
                        state,
                        attachment);

                if (entry != null)
                {
                    entry.CurrentCount++;
                }
            }
        }

        //
        // How many of one entry's spawns are alive right now.
        //
        // Ownership decides, not the entity's type name: an entry may
        // name an encyclopedia definition, whose creature is built on
        // whichever base type the definition declares ("orcbrawler"
        // spawns an Orc), and one node may list the same template in
        // two entries. Both cases made a type-name comparison read
        // zero live creatures for a populated entry.
        //
        public static int CountAlive(
            ActiveSpawnState state,
            SpawnEntry entry)
        {
            if (state == null || entry == null)
            {
                return 0;
            }

            int count = 0;

            foreach (object entity in state.LiveEntities.ToList())
            {
                if (!IsEntityAlive(entity))
                {
                    continue;
                }

                Ownership.TryGetValue(entity, out var info);

                SpawnEntry owned =
                    ResolveEntry(
                        state,
                        info.EntryId,
                        FindAttachment(entity));

                if (owned == entry)
                {
                    count++;
                }
            }

            return count;
        }

        private static bool IsEntityAlive(object entity)
        {
            if (entity is Mobile mob)
            {
                return !mob.Deleted;
            }

            if (entity is Item item)
            {
                //
                // A spawned item that left the world has been consumed
                // and no longer counts toward its node's population.
                //
                return !item.Deleted && item.Parent == null;
            }

            return false;
        }

        private static JsonSpawnerAttachment FindAttachment(object entity)
        {
            if (entity is Mobile mob)
            {
                return XmlAttach.FindAttachment(
                    mob,
                    typeof(JsonSpawnerAttachment)) as JsonSpawnerAttachment;
            }

            if (entity is Item item)
            {
                return XmlAttach.FindAttachment(
                    item,
                    typeof(JsonSpawnerAttachment)) as JsonSpawnerAttachment;
            }

            return null;
        }

        // ============================================================
        //  AUDIT
        // ============================================================

        //
        // [SpawnAudit's worker. A population can stand far above the
        // authored ceiling without any node looking wrong, because two
        // different numbers answer "how many are there": the cached
        // entry totals the refill obeys, and what is actually alive.
        //
        // It prints both, per node, beside the ceiling, and then sweeps
        // the world for creatures whose attachment names a node the
        // database no longer defines. Those can never be counted toward
        // capacity, refilled against or despawned by their node again,
        // so they are the first thing to look at when the world holds
        // more than the definitions allow.
        //
        //
        // The report is a file, so both creature lists are written in full: a
        // capped list cannot be cross-referenced against the world, which is
        // the whole point of running it. Only the type summary is capped.
        //
        private const int AuditUnattachedTypeLimit = 20;

        public static int Audit(
            string filter,
            out string reportPath,
            out int unattachedCount)
        {
            bool detail = !String.IsNullOrWhiteSpace(filter);

            //
            // One line per node is 6,415 lines on the current database, and a
            // detail run is more than that. The console is the wrong surface,
            // so the report goes to Logs/SpawnAudit/ and the console keeps the
            // summary.
            //
            List<string> lines = new List<string>();

            List<ActiveSpawnState> states = ActiveStates.Values
                .Where(s => s != null && s.Definition != null)
                .Where(s => !detail ||
                            s.Definition.Id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(s => s.Definition.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (detail && states.Count == 0)
            {
                lines.Add($"[SpawnAudit] no active node matches '{filter}'.");

                //
                // A definition without a state is its own finding: it
                // loaded but never reconciled, so nothing seeds it.
                //
                foreach (SpawnDefinition defined in Definitions.Values.Where(
                             d => d != null &&
                                  d.Id != null &&
                                  d.Id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    lines.Add($"[SpawnAudit]   defined but not active: {defined.Id}");
                }
            }

            int nodes = 0, entries = 0, over = 0, gaps = 0;
            long ceilingTotal = 0, countedTotal = 0, aliveTotal = 0, trackedTotal = 0;
            long ceilingMobile = 0, ceilingItem = 0;
            long countedMobile = 0, countedItem = 0;
            long aliveMobile = 0, aliveItem = 0;

            foreach (ActiveSpawnState state in states)
            {
                SpawnDefinition def = state.Definition;

                int nodeCeiling = 0, nodeCounted = 0, nodeAlive = 0, nodeQueued = 0;
                int mobCeiling = 0, mobCounted = 0, mobAlive = 0;
                int itemCeiling = 0, itemCounted = 0, itemAlive = 0;

                List<string> entryLines = detail ? new List<string>() : null;

                foreach (SpawnEntry entry in def.SpawnEntries ?? new List<SpawnEntry>())
                {
                    if (entry == null)
                    {
                        continue;
                    }

                    int ceiling = GetMaxPopulation(entry);
                    int counted = entry.CurrentCount;
                    int alive = CountAlive(state, entry);
                    int queued = CountQueued(state, entry);

                    bool itemEntry = IsItemEntry(entry);

                    nodeCeiling += ceiling;
                    nodeCounted += counted;
                    nodeAlive += alive;
                    nodeQueued += queued;

                    if (itemEntry)
                    {
                        itemCeiling += ceiling;
                        itemCounted += counted;
                        itemAlive += alive;
                    }
                    else
                    {
                        mobCeiling += ceiling;
                        mobCounted += counted;
                        mobAlive += alive;
                    }

                    entries++;

                    if (entryLines != null)
                    {
                        entryLines.Add(
                            $"[SpawnAudit]   {entry.TemplateName} " +
                            $"[{entry.MinCount}-{entry.MaxCount}] " +
                            $"kind={(itemEntry ? "item" : "mobile")} " +
                            $"ceiling={ceiling} counted={counted} alive={alive} " +
                            $"queued={queued}" +
                            (alive > ceiling ? " OVER" : String.Empty));
                    }
                }

                //
                // A capped node holds its TotalCap, not the sum of its
                // entries: the cap is the ceiling the fill obeys.
                //
                if (def.TotalCap > 0 && def.TotalCap < nodeCeiling)
                {
                    nodeCeiling = def.TotalCap;
                }

                int tracked = state.ActiveEntityCount;

                StringBuilder note = new StringBuilder();

                if (nodeAlive > nodeCeiling)
                {
                    note.Append(" OVER");
                    over++;
                }

                //
                // Alive and tracked answer the same question from two
                // sides (Ownership, and the state's own set). When they
                // differ, the state holds entities it cannot resolve to
                // any entry, which is precisely what a refill misses.
                //
                if (tracked != nodeAlive)
                {
                    note.Append(" GAP");
                    gaps++;
                }

                lines.Add(
                    $"[SpawnAudit] {def.Id} ({def.MapName}) " +
                    $"entries={def.SpawnEntries?.Count ?? 0} " +
                    $"ceiling={nodeCeiling} (mobiles={mobCeiling} items={itemCeiling}) " +
                    $"counted={nodeCounted} (mobiles={mobCounted} items={itemCounted}) " +
                    $"alive={nodeAlive} (mobiles={mobAlive} items={itemAlive}) " +
                    $"tracked={tracked} queued={nodeQueued}{note}");

                ceilingMobile += mobCeiling;
                ceilingItem += itemCeiling;
                countedMobile += mobCounted;
                countedItem += itemCounted;
                aliveMobile += mobAlive;
                aliveItem += itemAlive;

                if (entryLines != null)
                {
                    foreach (string line in entryLines)
                    {
                        lines.Add(line);
                    }
                }

                nodes++;
                ceilingTotal += nodeCeiling;
                countedTotal += nodeCounted;
                aliveTotal += nodeAlive;
                trackedTotal += tracked;
            }

            lines.Add(
                $"[SpawnAudit] nodes={nodes} entries={entries} " +
                $"ceiling={ceilingTotal} (mobiles={ceilingMobile} items={ceilingItem}) " +
                $"counted={countedTotal} (mobiles={countedMobile} items={countedItem}) " +
                $"alive={aliveTotal} (mobiles={aliveMobile} items={aliveItem}) " +
                $"tracked={trackedTotal} over-ceiling={over} gaps={gaps}");

            //
            // The other half: creatures whose node is gone. One pass
            // over the world's mobiles, keyed by the attachment, not by
            // the creature's type - an entry may spawn any base type.
            //
            List<(Mobile Mob, JsonSpawnerAttachment Attachment)> orphans =
                new List<(Mobile Mob, JsonSpawnerAttachment Attachment)>();

            Dictionary<string, int> orphanByNode =
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            //
            // Creatures with no attachment at all are the larger half: no
            // node can count them, refill against them or retire them, and
            // the orphan sweep cannot see them because there is nothing to
            // read a node id from. They are only findable by sweeping the
            // world, which is why they are counted here.
            //
            List<Mobile> unattached = new List<Mobile>();

            Dictionary<string, int> unattachedByType =
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            //
            // A second bucket for the same finding on Map.Internal. Those
            // are not world population: nothing can see them, walk up to
            // them or be attacked by them, and they load and save with the
            // world. They are the residue of a creature that was built and
            // never placed, so they belong beside the sweep, not inside the
            // facet counts.
            //
            List<Mobile> internalised = new List<Mobile>();

            Dictionary<string, int> internalisedByType =
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            int worldMobiles = 0, worldMobilesInternal = 0;

            foreach (Mobile mob in World.Mobiles.Values)
            {
                if (mob == null || mob.Deleted)
                {
                    continue;
                }

                worldMobiles++;

                bool internalisedMap = mob.Map == null || mob.Map == Map.Internal;

                if (internalisedMap)
                {
                    worldMobilesInternal++;
                }

                JsonSpawnerAttachment attachment = FindAttachment(mob);

                if (attachment == null)
                {
                    string typeName = mob.GetType().Name;

                    if (internalisedMap)
                    {
                        internalised.Add(mob);

                        internalisedByType.TryGetValue(typeName, out int seenInternal);
                        internalisedByType[typeName] = seenInternal + 1;
                    }
                    else
                    {
                        unattached.Add(mob);

                        unattachedByType.TryGetValue(typeName, out int seenType);
                        unattachedByType[typeName] = seenType + 1;
                    }

                    continue;
                }

                if (String.IsNullOrWhiteSpace(attachment.SpawnerId) ||
                    Definitions.ContainsKey(attachment.SpawnerId))
                {
                    continue;
                }

                orphans.Add((mob, attachment));

                orphanByNode.TryGetValue(attachment.SpawnerId, out int seen);
                orphanByNode[attachment.SpawnerId] = seen + 1;
            }

            lines.Add(
                $"[SpawnAudit] orphan mobiles (JsonSpawnerAttachment names a node that " +
                $"is not in the database): {orphans.Count}");

            foreach (var kv in orphanByNode
                         .OrderByDescending(k => k.Value)
                         .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                lines.Add($"[SpawnAudit]   node {kv.Key} = {kv.Value}");
            }

            foreach (var orphan in orphans
                         .OrderBy(o => o.Attachment.SpawnerId, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(o => o.Mob.Serial))
            {
                Mobile mob = orphan.Mob;

                lines.Add(
                    $"[SpawnAudit]   {mob.Serial} {mob.GetType().Name} " +
                    $"{(mob.Map == null ? "?" : mob.Map.Name)} " +
                    $"{mob.X},{mob.Y},{mob.Z} " +
                    $"node={orphan.Attachment.SpawnerId} " +
                    $"template={orphan.Attachment.TemplateName}");
            }

            lines.Add(
                $"[SpawnAudit] unattached mobiles (no JsonSpawnerAttachment at all): " +
                $"{unattached.Count + internalised.Count} of {worldMobiles} in the world " +
                $"({unattached.Count} on a facet, {internalised.Count} on Map.Internal)");

            foreach (var kv in unattachedByType
                         .OrderByDescending(k => k.Value)
                         .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
                         .Take(AuditUnattachedTypeLimit))
            {
                lines.Add($"[SpawnAudit]   {kv.Key} = {kv.Value}");
            }

            if (unattachedByType.Count > AuditUnattachedTypeLimit)
            {
                lines.Add(
                    $"[SpawnAudit]   ... {unattachedByType.Count - AuditUnattachedTypeLimit} more types not listed");
            }

            foreach (Mobile mob in unattached.OrderBy(m => m.Serial))
            {
                lines.Add(
                    $"[SpawnAudit]   {mob.Serial} {mob.GetType().Name} " +
                    $"{(mob.Map == null ? "?" : mob.Map.Name)} {mob.X},{mob.Y},{mob.Z}");
            }

            //
            // The internal half, listed separately because the answer is
            // different: these are not creatures in the world that nothing
            // owns, they are creatures that were built and never placed.
            // Grouping them with the facet list buried the real orphans
            // under 34,000 lines of 0,0,0.
            //
            lines.Add(
                $"[SpawnAudit] unattached mobiles on Map.Internal " +
                $"(built, never placed - not world population): " +
                $"{internalised.Count} of {worldMobilesInternal} internal mobiles");

            foreach (var kv in internalisedByType
                         .OrderByDescending(k => k.Value)
                         .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
                         .Take(AuditUnattachedTypeLimit))
            {
                lines.Add($"[SpawnAudit]   {kv.Key} = {kv.Value}");
            }

            if (internalisedByType.Count > AuditUnattachedTypeLimit)
            {
                lines.Add(
                    $"[SpawnAudit]   ... {internalisedByType.Count - AuditUnattachedTypeLimit} more types not listed");
            }

            foreach (Mobile mob in internalised.OrderBy(m => m.Serial))
            {
                lines.Add(
                    $"[SpawnAudit]   {mob.Serial} {mob.GetType().Name} " +
                    $"{(mob.Map == null ? "?" : mob.Map.Name)} {mob.X},{mob.Y},{mob.Z}");
            }

            unattachedCount = unattached.Count;

            reportPath = WriteAuditReport(lines, filter);

            Console.WriteLine(
                $"[SpawnAudit] nodes={nodes} ceiling={ceilingTotal} " +
                $"(mobiles={ceilingMobile} items={ceilingItem}) " +
                $"counted={countedTotal} (mobiles={countedMobile} items={countedItem}) " +
                $"over-ceiling={over} gaps={gaps} " +
                $"orphan-mobiles={orphans.Count} unattached={unattached.Count} " +
                $"internal={internalised.Count}");

            Console.WriteLine($"[SpawnAudit] report written to {reportPath}");

            return orphans.Count;
        }

        //
        // Timestamped so two runs can be compared, and named after the filter
        // when there is one. Logs/ is git-ignored and already holds the
        // shard's command, chat and auction logs.
        //
        private static string WriteAuditReport(List<string> lines, string filter)
        {
            return WriteSpawnReport("spawn-audit", "# SpawnAudit", lines, filter);
        }

        private static string WriteSpawnReport(
            string prefix,
            string title,
            List<string> lines,
            string filter)
        {
            string directory = Path.Combine(Core.BaseDirectory, "Logs", "SpawnAudit");

            Directory.CreateDirectory(directory);

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");

            string name = String.IsNullOrWhiteSpace(filter)
                ? $"{prefix}-{stamp}.txt"
                : $"{prefix}-{stamp}-{SanitizeFileNamePart(filter)}.txt";

            string path = Path.Combine(directory, name);

            lines.Insert(
                0,
                $"{title} {DateTime.Now:u}" +
                (String.IsNullOrWhiteSpace(filter)
                    ? String.Empty
                    : $" (filter: {filter})"));

            File.WriteAllLines(path, lines);

            return path;
        }

        //
        // ============================================================
        //  INTERNAL PROBE PURGE
        // ============================================================
        //

        //
        // TileValidator used to build a creature to read CanSwim/CantWalk and
        // leave it alive. Each one is a real mobile at Map.Internal, 0,0,0:
        // no attachment, no owner, not a pet, not a player. The leak is fixed
        // in TileValidator, but the probes already in the save stay in the
        // world until something deletes them - 34,736 were measured on
        // 2026-12-07.
        //
        // The filter is narrow on purpose. Internalised pets, vendors, effect
        // mobiles and boat pilots live on Map.Internal by design; what
        // separates a probe from them is that it was never placed, so it is
        // still at the exact zero point, and that nothing claims it.
        //
        public static int PurgeInternalProbes(
            bool delete,
            out int deletedCount,
            out string reportPath)
        {
            List<Mobile> candidates = new List<Mobile>();

            Dictionary<string, int> byType =
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (Mobile mob in World.Mobiles.Values)
            {
                if (!IsInternalProbe(mob))
                {
                    continue;
                }

                candidates.Add(mob);

                string typeName = mob.GetType().Name;

                byType.TryGetValue(typeName, out int seen);
                byType[typeName] = seen + 1;
            }

            int found = candidates.Count;

            //
            // Snapshot before deleting: reading World.Mobiles.Count after the
            // loop reports "32156 of 30300 mobiles", which reads as if the
            // world had 30,300 when it was swept.
            //
            int worldMobiles = World.Mobiles.Count;

            deletedCount = 0;

            if (delete)
            {
                foreach (Mobile mob in candidates)
                {
                    //
                    // Re-checked at the point of deletion: the sweep above
                    // is the only thing that has run since, but a pet that
                    // was stabled or claimed in between must still survive.
                    //
                    if (!IsInternalProbe(mob))
                    {
                        continue;
                    }

                    mob.Delete();

                    //
                    // World.OnDelete defers to the safety queue while a save
                    // or load is in flight; counting the call would report a
                    // deletion that has not happened yet.
                    //
                    if (mob.Deleted)
                    {
                        deletedCount++;
                    }
                }
            }

            List<string> lines = new List<string>();

            lines.Add(
                $"[SpawnPurge] mode={(delete ? "delete" : "dry run")} " +
                $"candidates={found} of {worldMobiles} mobiles " +
                $"(Map.Internal, 0,0,0, no attachment, no owner, not a pet)");

            foreach (var kv in byType
                         .OrderByDescending(k => k.Value)
                         .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
                         .Take(AuditUnattachedTypeLimit))
            {
                lines.Add($"[SpawnPurge]   {kv.Key} = {kv.Value}");
            }

            if (byType.Count > AuditUnattachedTypeLimit)
            {
                lines.Add(
                    $"[SpawnPurge]   ... {byType.Count - AuditUnattachedTypeLimit} more types not listed");
            }

            foreach (Mobile mob in candidates.OrderBy(m => m.Serial.Value))
            {
                //
                // Home is what tells a never-placed vendor from one that was
                // placed and later internalised: placement sets it.
                //
                string home = mob is BaseCreature creature
                    ? $" home={creature.Home}"
                    : String.Empty;

                lines.Add($"[SpawnPurge]   {mob.Serial} {mob.GetType().Name}{home}");
            }

            if (delete)
            {
                lines.Add($"[SpawnPurge] deleted {deletedCount} of {found}");
            }

            reportPath = WriteSpawnReport("spawn-purge", "# SpawnPurge", lines, null);

            return found;
        }

        private static bool IsInternalProbe(Mobile mob)
        {
            if (mob == null || mob.Deleted)
            {
                return false;
            }

            if (mob.Map != null && mob.Map != Map.Internal)
            {
                return false;
            }

            if (mob.X != 0 || mob.Y != 0 || mob.Z != 0)
            {
                return false;
            }

            if (mob.Player ||
                mob.Account != null ||
                mob.NetState != null)
            {
                return false;
            }

            if (mob is EffectMobile ||
                mob is GalleonPilot ||
                mob is PetParrot)
            {
                return false;
            }

            //
            // A vendor is only a candidate when it was never placed. Placement
            // sets Home, so a shopkeeper that was internalised later keeps its
            // shop point and is spared; the ones the tile probe built are still
            // at 0,0,0.
            //
            if (mob is BaseVendor vendor && vendor.Home != Point3D.Zero)
            {
                return false;
            }

            if (mob is PlayerVendor playerVendor && playerVendor.Owner != null)
            {
                return false;
            }

            if (GenericBuyInfo.IsDisplayCache(mob))
            {
                return false;
            }

            //
            // An attachment means a node still owns it, whatever else is
            // true about it.
            //
            if (FindAttachment(mob) != null)
            {
                return false;
            }

            if (mob is BaseCreature creature)
            {
                if (creature.IsStabled ||
                    creature.Controlled ||
                    creature.Summoned)
                {
                    return false;
                }

                if (creature.ControlMaster != null)
                {
                    return false;
                }

                if (creature.Owners != null && creature.Owners.Count > 0)
                {
                    return false;
                }
            }

            return true;
        }

        private static string SanitizeFileNamePart(string value)
        {
            char[] invalid = Path.GetInvalidFileNameChars();

            StringBuilder safe = new StringBuilder(value.Length);

            foreach (char c in value)
            {
                safe.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }

            return safe.ToString();
        }

        //
        // Take an entity out of the world on purpose: drop the
        // ownership record and the world marker first, so the
        // retirement hook does not read the delete as a looted spawn
        // and queue a replacement behind the caller's back.
        //
        public static bool RetireEntity(object entity)
        {
            if (entity == null)
            {
                return false;
            }

            Ownership.Remove(entity);

            var attachment = FindAttachment(entity);

            attachment?.Delete();

            if (entity is Mobile mob)
            {
                if (mob.Deleted)
                {
                    return false;
                }

                mob.Delete();

                return true;
            }

            if (entity is Item item)
            {
                if (item.Deleted)
                {
                    return false;
                }

                item.Delete();

                return true;
            }

            return false;
        }

        //
        // ============================================================
        //  MUTATION OWNERSHIP
        // ============================================================
        //

        //
        // A mutation replaces one creature with the next stage of the same
        // spawn entry. The node counts a slot per entry, not per mobile, so
        // the new creature takes over the old attachment and ownership
        // record. The count does not change and the old Delete is not a
        // death, so no replacement is queued.
        //
        public static bool TransferOwnership(Mobile from, Mobile to)
        {
            if (from == null || to == null || from.Deleted || to.Deleted)
            {
                return false;
            }

            var attachment = FindAttachment(from);

            if (attachment == null)
            {
                return false;
            }

            var carried =
                new JsonSpawnerAttachment(
                    attachment.SpawnerId,
                    attachment.SpawnEntryId,
                    attachment.TemplateName)
                {
                    RouteId = attachment.RouteId,
                    RouteIndex = attachment.RouteIndex,
                    RouteLeg = attachment.RouteLeg,
                    RouteProgressSeq = attachment.RouteProgressSeq,
                    ArrivalEventFired = attachment.ArrivalEventFired,
                    FailureEventFired = attachment.FailureEventFired
                };

            XmlAttach.AttachTo(to, carried);
            attachment.Delete();

            if (Ownership.TryGetValue(from, out var info))
            {
                Ownership.Remove(from);
                info.State?.UnregisterEntity(from);

                Ownership[to] = info;
                info.State?.RegisterEntity(to);
            }

            return true;
        }

        //
        // A bonus Ortanord created by a void mutation takes a slot on the
        // same spawn node and entry as the creature that produced it. The
        // attachment and ownership record make the node count it, keep that
        // count across a restart, and free the slot on its death like any
        // other occupant. A creature with no node (wild or released) has no
        // slot to give, so it gets no bonus.
        //
        public static bool AttachBonusOwnership(Mobile bonus, Mobile source)
        {
            if (bonus == null ||
                source == null ||
                bonus.Deleted ||
                source.Deleted)
            {
                return false;
            }

            JsonSpawnerAttachment sourceAttachment =
                FindAttachment(source);

            if (sourceAttachment == null ||
                String.IsNullOrWhiteSpace(sourceAttachment.SpawnerId))
            {
                return false;
            }

            if (!ActiveStates.TryGetValue(
                    sourceAttachment.SpawnerId,
                    out ActiveSpawnState state))
            {
                return false;
            }

            SpawnEntry entry =
                ResolveSpawnEntry(state, sourceAttachment);

            if (entry == null)
            {
                return false;
            }

            var attachment =
                new JsonSpawnerAttachment(
                    sourceAttachment.SpawnerId,
                    entry.EntryId,
                    bonus.GetType().Name)
                {
                    RouteId = sourceAttachment.RouteId,
                    ArrivalEventFired =
                        sourceAttachment.ArrivalEventFired ||
                        (state.ArrivalHandled && !state.FailureFired),
                    FailureEventFired =
                        sourceAttachment.FailureEventFired || state.FailureFired
                };

            XmlAttach.AttachTo(bonus, attachment);

            Ownership[bonus] =
                (sourceAttachment.SpawnerId, state, entry.EntryId);

            state.RegisterEntity(bonus);

            entry.CurrentCount++;

            return true;
        }

        //
        // One-time sweep for void creatures that mutations left behind
        // before the transfer above existed. They have no spawner
        // attachment, so no node counts them and nothing removes them.
        // The marker stops later restarts from deleting a void creature a
        // GM placed on purpose.
        //
        private const int VoidCleanupVersion = 1;

        private static readonly string VoidCleanupMarkerPath =
            Path.Combine("Saves/Misc", "void-leak-cleanup.txt");

        private static string _voidCleanupRecord;

        //
        // AutoSave moves Saves/ aside before World.Save writes a new tree, so
        // a marker moved with the old tree must be put back in the new one.
        // Writing it after a successful save keeps the marker tied to a saved
        // world that no longer has the leak: a marker that was moved into the
        // backup travels with the cleaned world, and a save that failed or a
        // stop before the first save leaves no marker, so the next boot sweeps
        // the saved leak again.
        //
        private static void HandleVoidCleanupAfterWorldSave(AfterWorldSaveEventArgs e)
        {
            if (!World.LastSaveSucceeded || String.IsNullOrEmpty(_voidCleanupRecord))
            {
                return;
            }

            WriteVoidCleanupMarker(_voidCleanupRecord);
        }

        private static void WriteVoidCleanupMarker(string record)
        {
            try
            {
                string directory = Path.GetDirectoryName(VoidCleanupMarkerPath);

                if (!String.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(VoidCleanupMarkerPath, record);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[VoidCleanup] marker write failed: {ex.Message}");
            }
        }

        private static void CleanupLeakedVoidCreatures()
        {
            if (File.Exists(VoidCleanupMarkerPath))
            {
                try
                {
                    _voidCleanupRecord = File.ReadAllText(VoidCleanupMarkerPath);
                }
                catch
                {
                    _voidCleanupRecord = $"version={VoidCleanupVersion}";
                }

                return;
            }

            List<Mobile> candidates = new List<Mobile>();

            Dictionary<string, int> byType =
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (Mobile mob in World.Mobiles.Values)
            {
                if (!IsLeakedVoidCreature(mob))
                {
                    continue;
                }

                candidates.Add(mob);

                string typeName = mob.GetType().Name;

                byType.TryGetValue(typeName, out int seen);
                byType[typeName] = seen + 1;
            }

            int deleted = 0;

            foreach (Mobile mob in candidates)
            {
                mob.Delete();

                if (mob.Deleted)
                {
                    deleted++;
                }
            }

            List<string> lines = new List<string>();

            lines.Add($"version={VoidCleanupVersion}");
            lines.Add($"utc={DateTime.UtcNow:O}");
            lines.Add($"deleted={deleted}");

            foreach (var kv in byType
                         .OrderByDescending(k => k.Value)
                         .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                lines.Add($"{kv.Key}={kv.Value}");
            }

            _voidCleanupRecord = String.Join(Environment.NewLine, lines);

            if (byType.Count > 0)
            {
                Console.WriteLine(
                    $"[VoidCleanup] deleted {deleted} leaked void creature(s): " +
                    String.Join(
                        ", ",
                        byType
                            .OrderByDescending(k => k.Value)
                            .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
                            .Select(k => $"{k.Key}={k.Value}")));
            }
            else
            {
                Console.WriteLine("[VoidCleanup] no leaked void creatures found.");
            }
        }

        private static bool IsLeakedVoidCreature(Mobile mob)
        {
            if (mob == null || mob.Deleted || mob.Player)
            {
                return false;
            }

            if (!(mob is BaseVoidCreature || mob is Ortanord))
            {
                return false;
            }

            if (FindAttachment(mob) != null || Ownership.ContainsKey(mob))
            {
                return false;
            }

            //
            // A legacy XML spawner still owns its creatures.
            //
            if (mob.Spawner != null)
            {
                return false;
            }

            if (mob is BaseCreature creature)
            {
                if (creature.Controlled ||
                    creature.Summoned ||
                    creature.IsStabled ||
                    creature.ControlMaster != null)
                {
                    return false;
                }

                if (creature.Owners != null && creature.Owners.Count > 0)
                {
                    return false;
                }
            }

            return true;
        }

        //
        // ============================================================
        //  DELETE NODE
        // ============================================================
        //

        public static void DeleteNode(string id)
        {
            Definitions.Remove(id);
            ActiveStates.Remove(id);

            SpawnContentSource.Remove(id);

            //
            // Drop queued respawns first: they hold the state object
            // and would otherwise keep spawning for a deleted node.
            //
            RespawnQueue.RemoveAll(
                r => r != null &&
                     r.SpawnState != null &&
                     r.SpawnState.Definition != null &&
                     String.Equals(
                         r.SpawnState.Definition.Id,
                         id,
                         StringComparison.OrdinalIgnoreCase));

            foreach (var kv in Ownership.Where(k => k.Value.Id == id).ToList())
            {
                RetireEntity(kv.Key);
            }

            ForceSaveDatabase();
        }

        //
        // ============================================================
        //  NODE LIFECYCLE (web editor)
        // ============================================================

        public static JsonSpawnerProxy CreateNode(
            string id,
            Point3D location,
            Map map,
            int radius)
        {
            if (String.IsNullOrWhiteSpace(id) ||
                map == null)
            {
                return null;
            }

            var def = new SpawnDefinition
            {
                Id = id,
                Map = map,
                Location = location,
                Radius = Math.Max(0, radius),
                HomeRange = Math.Max(0, radius),
                HomeRangeIsRelative = false,
                MinDelay = TimeSpan.FromSeconds(30),
                MaxDelay = TimeSpan.FromSeconds(60),
                IsProgressive = false,
                SpawnEntries = new List<SpawnEntry>(),
                TierAdvancementKills = new Dictionary<int, int>()
            };

            Definitions[id] = def;
            ActiveStates[id] = new ActiveSpawnState(def);

            MoveProxyObject(id, location, map);

            SpawnContentSource.Refresh(def);

            ForceSaveDatabase();

            return GetProxy(id);
        }

        //
        // Copy a node: the same entries, radius, delays, kind and route
        // under a new id, at a new place.
        //
        // Every entry is rebuilt field by field so each one takes the
        // EntryId its own initializer generates. That is what keeps the
        // two nodes apart: JsonSpawnerAttachment names the node by id and
        // the entry by EntryId, and CountAlive/QueueRespawn key on the
        // entry, so a shared EntryId would let one node read the other's
        // counts. The runtime state is new, so the copy starts with no
        // population, no tier progress and nothing queued.
        //
        public static SpawnDefinition CopyNode(
            string sourceId,
            string id,
            Point3D location,
            Map map)
        {
            if (String.IsNullOrWhiteSpace(sourceId) ||
                String.IsNullOrWhiteSpace(id) ||
                map == null)
            {
                return null;
            }

            if (!Definitions.TryGetValue(sourceId, out SpawnDefinition source) ||
                source == null ||
                Definitions.ContainsKey(id))
            {
                return null;
            }

            string routeId = null;

            if (!String.IsNullOrWhiteSpace(source.RouteId) &&
                SpawnRouteStore.TryGet(source.RouteId, out SpawnRoute sourceRoute) &&
                sourceRoute != null &&
                String.Equals(
                    sourceRoute.MapName,
                    map.Name,
                    StringComparison.OrdinalIgnoreCase))
            {
                routeId = sourceRoute.Id;
            }

            var copy = new SpawnDefinition
            {
                Id = id,
                Map = map,
                Location = location,
                Radius = source.Radius,
                HomeRange = source.HomeRange,
                HomeRangeIsRelative = source.HomeRangeIsRelative,
                MinDelay = source.MinDelay,
                MaxDelay = source.MaxDelay,
                IsProgressive = source.IsProgressive,
                TotalCap = source.TotalCap,
                Kind = source.Kind,
                RouteId = routeId,
                Route = source.Route == null
                    ? new List<Point3D>()
                    : new List<Point3D>(source.Route),
                RoutePatrol = source.RoutePatrol,
                ArrivalEvent = source.ArrivalEvent,
                FailureEvent = source.FailureEvent,
                FailureTimeout = source.FailureTimeout,
                TriggerRange = source.TriggerRange,
                Scheduled = source.Scheduled,
                ScheduleStart = source.ScheduleStart,
                ScheduleEnd = source.ScheduleEnd,
                ScheduleRepeat = source.ScheduleRepeat,
                ScheduleRepeatHours = source.ScheduleRepeatHours,
                ScheduleRepeatUnit = source.ScheduleRepeatUnit,
                ScheduleRepeatCount = source.ScheduleRepeatCount,
                ScheduleRuleOrdinal = source.ScheduleRuleOrdinal,
                ScheduleRuleWeekday = source.ScheduleRuleWeekday,
                ScheduleRuleMonth = source.ScheduleRuleMonth,
                SchemaVersion = source.SchemaVersion,
                SpawnEntries = new List<SpawnEntry>(),
                TierAdvancementKills = source.TierAdvancementKills == null
                    ? new Dictionary<int, int>()
                    : new Dictionary<int, int>(source.TierAdvancementKills)
            };

            foreach (SpawnEntry entry in source.SpawnEntries ?? new List<SpawnEntry>())
            {
                if (entry == null)
                {
                    continue;
                }

                copy.SpawnEntries.Add(new SpawnEntry
                {
                    TemplateName = entry.TemplateName,
                    MinCount = entry.MinCount,
                    MaxCount = entry.MaxCount,
                    Weight = entry.Weight,
                    SpawnAsStack = entry.SpawnAsStack,
                    Tier = entry.Tier,
                    SpawnArguments = entry.SpawnArguments == null
                        ? new List<string>()
                        : new List<string>(entry.SpawnArguments),
                    Properties = entry.Properties == null
                        ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(
                            entry.Properties,
                            StringComparer.OrdinalIgnoreCase)
                });
            }

            Definitions[id] = copy;
            ActiveStates[id] = new ActiveSpawnState(copy);

            MoveProxyObject(id, location, map);

            SpawnContentSource.Refresh(copy);

            ForceSaveDatabase();

            return copy;
        }

        public static void MoveProxyObject(
            string id,
            Point3D location,
            Map map)
        {
            if (String.IsNullOrWhiteSpace(id) ||
                map == null)
            {
                return;
            }

            var proxy = GetProxy(id);

            if (proxy == null || proxy.Deleted)
            {
                proxy = new JsonSpawnerProxy(
                    id,
                    $"JsonSpawner:{id}");

                proxy.BeginInitialization();

                proxy.MoveToWorld(location, map);

                proxy.EndInitialization();

                return;
            }

            if (proxy.Map == map &&
                proxy.Location == location)
            {
                return;
            }

            proxy.BeginInitialization();

            try
            {
                proxy.MoveToWorld(location, map);
            }
            finally
            {
                proxy.EndInitialization();
            }
        }

        //
        // Remove every entity owned by a node and reset its counts.
        //
        public static int DespawnNode(string id)
        {
            if (!ActiveStates.TryGetValue(id, out var state))
            {
                return 0;
            }

            int removed = 0;

            foreach (var kv in Ownership
                         .Where(k => String.Equals(
                             k.Value.Id,
                             id,
                             StringComparison.OrdinalIgnoreCase))
                         .ToList())
            {
                if (RetireEntity(kv.Key))
                {
                    removed++;
                }
            }

            state.ClearEntities();
            state.ResetRouteOutcome();

            RespawnQueue.RemoveAll(
                r => r != null &&
                     r.SpawnState == state);

            if (state.Definition != null)
            {
                foreach (var entry in state.Definition.SpawnEntries)
                {
                    entry.CurrentCount = 0;
                }
            }

            return removed;
        }

        //
        // Force a node to rebuild its population where it stands.
        // Used by the web editor on save and on pin move.
        //
        public static int RespawnNode(string id)
        {
            if (!ActiveStates.TryGetValue(id, out var state) ||
                state.Definition == null)
            {
                return 0;
            }

            int removed = DespawnNode(id);

            //
            // A rebuild starts the node over: losing or editing the
            // entries must not leave it stuck in a later tier.
            //
            ResetProgression(state);

            foreach (var entry in state.Definition.SpawnEntries)
            {
                FillPopulation(state, entry);
            }

            SpawnTrace.Write(
                $"[JsonSpawner] Respawned node {id} " +
                $"(removed {removed}, " +
                $"entries={state.Definition.SpawnEntries.Count})");

            return removed;
        }

        //
        // A whole-shard rebuild. Every active node despawns what it owns and
        // fills again, which is the same operation the web editor runs on one
        // node - 6,414 times, over ~25,000 creatures. That is far too much for
        // one world-thread call, so the pass is sliced by elapsed time and
        // resumed on the next timer pulse.
        //
        private static bool _globalRespawnRunning;

        public static bool GlobalRespawnRunning => _globalRespawnRunning;

        //
        // The engine's own idea of how many entities its nodes hold right now.
        //
        public static long PopulationCount()
        {
            long total = 0;

            foreach (ActiveSpawnState state in ActiveStates.Values)
            {
                if (state?.Definition?.SpawnEntries == null)
                {
                    continue;
                }

                foreach (SpawnEntry entry in state.Definition.SpawnEntries)
                {
                    if (entry != null)
                    {
                        total += entry.CurrentCount;
                    }
                }
            }

            return total;
        }

        //
        // `millisecondsPerPass` is the world-thread budget for one slice: the
        // pass stops as soon as it has used it, waits 10 ms, and carries on.
        // `report` runs once at the end with (removed, population now).
        //
        public static bool RespawnAll(
            int millisecondsPerPass,
            Action<int, long> report)
        {
            if (_globalRespawnRunning)
            {
                return false;
            }

            List<string> ids = ActiveStates.Keys.ToList();

            if (ids.Count == 0)
            {
                report?.Invoke(0, 0);

                return true;
            }

            _globalRespawnRunning = true;

            int index = 0;
            int removed = 0;
            int budget = Math.Max(1, millisecondsPerPass);

            Action tick = null;

            tick = () =>
            {
                long sliceStart = Core.TickCount;

                do
                {
                    try
                    {
                        removed += RespawnNode(ids[index]);
                    }
                    catch (Exception ex)
                    {
                        //
                        // One bad node must not abandon the other 6,413.
                        //
                        SpawnTrace.Write(
                            $"[JsonSpawner] Global respawn failed on " +
                            $"{ids[index]}: {ex}");
                    }

                    index++;
                }
                while (index < ids.Count &&
                       Core.TickCount - sliceStart < budget);

                if (index < ids.Count)
                {
                    Timer.DelayCall(TimeSpan.FromMilliseconds(10), tick);

                    return;
                }

                _globalRespawnRunning = false;

                report?.Invoke(removed, PopulationCount());
            };

            tick();

            return true;
        }

        // ============================================================
        //  WORLD SEEDING
        // ============================================================
        //

        private static void MaterializeProxies()
        {
            SpawnTrace.Write(
                $"[JsonSpawner] MaterializeProxies Start. Definitions={Definitions.Count}");

            foreach (var def in Definitions.Values)
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] Processing {def.Id}");

                var proxy = GetProxy(def.Id);

                if (proxy == null)
                {
                    SpawnTrace.Write(
                        $"[JsonSpawner] Creating proxy {def.Id}");

                    proxy = new JsonSpawnerProxy(
                        def.Id,
                        $"JsonSpawner:{def.Id}");

                    proxy.MoveToWorld(
                        def.Location,
                        def.Map);

                    SpawnTrace.Write(
                        $"[JsonSpawner] Created proxy {def.Id}");
                }
                else
                {
                    SpawnTrace.Write(
                        $"[JsonSpawner] Existing proxy {def.Id}");
                }
            }
        }

        private static void SeedWorldAll()
        {
            SpawnTrace.Write("[JsonSpawner] Seeding World...");
            SpawnTrace.Write($"[JsonSpawner] Seeding {ActiveStates.Count} states");

            foreach (var state in ActiveStates.Values)
            {
                SeedInitialWorld(state);
                SpawnTrace.Write($"[JsonSpawner] Seeded state for {state.Definition.Id}");
            }
        }

        public static void SeedInitialWorld(ActiveSpawnState state)
        {
            if (state == null ||
                state.Definition == null)
            {
                return;
            }

            foreach (var entry
                in state.Definition.SpawnEntries)
            {
                entry.CurrentCount = 0;
            }

            ResetProgression(state);
        }

        //
        // ============================================================
        //  SPAWN LOGIC
        // ============================================================
        //

        private static void SpawnEntity(ActiveSpawnState state, SpawnEntry entry)
        {
            SpawnTrace.Write($"SPAWN ENTITY: {entry.TemplateName}");
            if (state == null ||
                state.Definition == null ||
                entry == null ||
                !IsEntryActive(state, entry))
            {
                return;
            }

            //
            // A kind with a hook can veto the attempt before a single
            // object is constructed. No hook means no change.
            //
            if (!SpawnerHooks.BeforeSpawn(state, entry))
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] {entry.TemplateName} vetoed by the " +
                    $"{state.Definition.Kind} hook.");

                return;
            }

            object entity =
                CreateEntity(entry);

            if (entity == null)
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] Failed to create {entry.TemplateName}");

                return;
            }

            ApplyProperties(
                entity,
                entry);

            if (entity is Mobile mob)
            {
                SpawnMobile(
                    state,
                    entry,
                    mob);

                return;
            }

            if (entity is Item item)
            {
                SpawnItem(
                    state,
                    entry,
                    item);

                return;
            }

            SpawnTrace.Write(
                $"[JsonSpawner] Unsupported entity type: {entity.GetType().Name}");
        }

        //
        // Templates are class names or definition ids, and both stay
        // valid. Logging the first resolution of each name is how an
        // operator confirms which path a node took without guessing.
        //
        private static readonly HashSet<string> _loggedTemplates =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static void LogResolution(string template, string resolution)
        {
            if (!_loggedTemplates.Add(template))
            {
                return;
            }

            CrucibleLog.Detail(
                $"[JsonSpawner] Template '{template}' -> {resolution}.");
        }

        private static object CreateEntity(SpawnEntry entry)
        {
            if (entry == null ||
                String.IsNullOrWhiteSpace(
                    entry.TemplateName))
            {
                return null;
            }

            //
            // A spawn node's template may name an encyclopedia definition
            // instead of a compiled class. Try that first: a definition
            // builds the base type, its overrides, capabilities and loot.
            //
            if (DefinitionSpawner.TryCreateDefinitionEntity(
                    entry.TemplateName,
                    out object definitionEntity,
                    out string definitionError))
            {
                if (definitionEntity == null)
                {
                    _lastSpawnError =
                        $"definition '{entry.TemplateName}': {definitionError}";

                    SpawnTrace.Write(
                        $"[JsonSpawner] Definition '{entry.TemplateName}' " +
                        $"failed: {definitionError}");
                }
                else
                {
                    LogResolution(
                        entry.TemplateName,
                        "encyclopedia definition");
                }

                return definitionEntity;
            }

            Type t =
                ScriptCompiler.FindTypeByName(
                    entry.TemplateName);

            if (t == null)
            {
                _lastSpawnError =
                    $"unknown template {entry.TemplateName}";

                SpawnTrace.Write(
                    $"[JsonSpawner] Unknown template: {entry.TemplateName}");

                return null;
            }

            LogResolution(
                entry.TemplateName,
                "compiled type " + t.Name);

            try
            {
                //
                // Eodon Tribes
                //
                if (t == typeof(TribeWarrior) ||
                    t == typeof(TribeShaman) ||
                    t == typeof(TribeChieftan))
                {
                    string rawArg =
                        entry.SpawnArguments?.Count > 0
                            ? entry.SpawnArguments[0]
                            : String.Empty;

                    string tribeName =
                        rawArg.Split('/')[0].Trim();

                    EodonTribe tribe =
                        (EodonTribe)Enum.Parse(
                            typeof(EodonTribe),
                            tribeName,
                            true);

                    if (t == typeof(TribeWarrior))
                    {
                        return new TribeWarrior(tribe);
                    }

                    if (t == typeof(TribeShaman))
                    {
                        return new TribeShaman(tribe);
                    }

                    return new TribeChieftan(tribe);
                }

                //
                // Great Ape
                //
                if (t == typeof(GreatApe))
                {
                    bool teleports = false;

                    if (entry.SpawnArguments?.Count > 0)
                    {
                        bool.TryParse(
                            entry.SpawnArguments[0],
                            out teleports);
                    }

                    return new GreatApe(
                        teleports);
                }

                //
                // Default constructor path
                //
                return Activator.CreateInstance(t);
            }
            catch (Exception ex)
            {
                _lastSpawnError =
                    $"create failed: {ex.Message}";

                SpawnTrace.Write(
                    $"[JsonSpawner] CreateEntity failed for " +
                    $"{entry.TemplateName}: {ex}");

                return null;
            }
        }
        private static void ApplyProperties(
    object target,
    SpawnEntry entry)
        {
            if (target == null ||
                entry == null ||
                entry.Properties == null)
            {
                return;
            }

            foreach (var kv in entry.Properties)
            {
                //
                // A dotted name walks into an item's attribute sets
                // ("Attributes.SpellChanneling", "AosElementDamages.FireDamage"),
                // so a node can set the properties an item class exposes
                // and a creature does not.
                //
                if (!PrototypeApi.TrySetProperty(
                        target,
                        kv.Key,
                        kv.Value,
                        out string error))
                {
                    SpawnTrace.Write(
                        $"[JsonSpawner] Property {kv.Key} failed: {error}");
                }
            }
        }
        private static void AttachOwnership(object entity, string spawnerId, SpawnEntry entry, string routeId = null)
        {
            if (entity == null ||
                entry == null)
            {
                return;
            }

            bool arrivalHandled = false;
            bool failureFired = false;

            if (entity is Mobile &&
                !String.IsNullOrWhiteSpace(spawnerId) &&
                ActiveStates.TryGetValue(spawnerId, out ActiveSpawnState nodeState) &&
                nodeState != null)
            {
                arrivalHandled =
                    nodeState.ArrivalHandled && !nodeState.FailureFired;
                failureFired = nodeState.FailureFired;
            }

            var attachment =
                new JsonSpawnerAttachment(
                    spawnerId,
                    entry.EntryId,
                    entry.TemplateName)
                {
                    RouteId = String.IsNullOrWhiteSpace(routeId)
                        ? null
                        : routeId.Trim(),
                    ArrivalEventFired = arrivalHandled,
                    FailureEventFired = failureFired
                };

            if (entity is Mobile mob)
            {
                XmlAttach.AttachTo(
                    mob,
                    attachment);

                return;
            }

            if (entity is Item item)
            {
                XmlAttach.AttachTo(
                    item,
                    attachment);

                return;
            }
        }
        private static void RegisterOwnership(object entity, string spawnerId, ActiveSpawnState state, SpawnEntry entry)
        {
            if (entity == null ||
                state == null ||
                entry == null)
            {
                return;
            }

            if (!Ownership.ContainsKey(entity))
            {
                Ownership.Add(
                    entity,
                    (spawnerId, state, entry.EntryId));
            }
            else
            {
                Ownership[entity] =
                    (spawnerId, state, entry.EntryId);
            }

            state.RegisterEntity(
                entity);

            entry.CurrentCount++;

            SpawnerHooks.OnSpawned(state, entry, entity);
        }
        private static void SpawnMobile(
    ActiveSpawnState state,
    SpawnEntry entry,
    Mobile mob)
        {
            if (state == null ||
                state.Definition == null ||
                entry == null ||
                mob == null)
            {
                return;
            }

            var def = state.Definition;

            Point3D location =
                SpawnerHooks.GetSpawnPosition(
                    state,
                    entry,
                    TileValidator.FindValidSpawnTile(
                        def.Map,
                        def.Location,
                        def.Radius,
                        entry.TemplateName));

            try
            {
                mob.MoveToWorld(
                    location,
                    def.Map);
            }
            catch (Exception ex)
            {
                _lastSpawnError =
                    $"MoveToWorld failed: {ex.Message}";

                SpawnTrace.Write(
                    $"[JsonSpawner] MoveToWorld failed for " +
                    $"{entry.TemplateName}: {ex}");

                mob.Delete();
                return;
            }

            if (mob.Deleted)
            {
                _lastSpawnError =
                    $"{entry.TemplateName} was deleted on arrival";

                SpawnTrace.Write(
                    $"[JsonSpawner] {entry.TemplateName} " +
                    $"was deleted immediately after spawning.");

                return;
            }

            if (mob.Map == null ||
                mob.Map == Map.Internal)
            {
                _lastSpawnError =
                    $"{entry.TemplateName} landed on Map.Internal";

                SpawnTrace.Write(
                    $"[JsonSpawner] WARNING: " +
                    $"{entry.TemplateName} ended up on Map.Internal.");

                mob.Delete();
                return;
            }

            //
            // Apply Home / RangeHome
            //
            if (mob is BaseCreature bc)
            {
                //
                // Home is always the actual spawn position.
                //
                bc.Home = location;

                //
                // Relative mode extends movement range
                // beyond the spawn radius.
                //
                if (def.HomeRangeIsRelative)
                {
                    bc.RangeHome =
                        Math.Max(
                            0,
                            def.Radius + def.HomeRange);
                }
                else
                {
                    bc.RangeHome =
                        Math.Max(
                            0,
                            def.HomeRange);
                }

                SpawnTrace.Write(
                    $"[JsonSpawner] HomeRange Applied: " +
                    $"{entry.TemplateName} " +
                    $"Home={bc.Home} " +
                    $"RangeHome={bc.RangeHome}");
            }

            //
            // A progressive node advances its tiers on kills. A tamed
            // creature leaves the node at the moment it is tamed, so
            // allowing taming would let a player feed a tier without a
            // kill. The node wins over the template's own Tamable value,
            // which PrototypeGraph or a spawn argument may have set.
            //
            if (def.IsProgressive &&
                mob is BaseCreature untameable)
            {
                untameable.Tamable = false;
            }

            AttachOwnership(
                mob,
                def.Id,
                entry,
                def.RouteId);

            //
            // An invasion node hands each creature its route as it
            // spawns; a normal node has none and this does nothing.
            // Applied after ownership so the attachment can hold the
            // starting waypoint index.
            //
            if (mob is BaseCreature routed)
            {
                InvasionRoute.Apply(routed, def);
            }

            RegisterOwnership(
                mob,
                def.Id,
                state,
                entry);

            SpawnTrace.Write(
                $"[JsonSpawner] Spawned Mobile " +
                $"{entry.TemplateName} " +
                $"at {mob.Location} " +
                $"on {mob.Map?.Name}");
        }
        private static void SpawnItem(
    ActiveSpawnState state,
    SpawnEntry entry,
    Item item)
        {
            SpawnTrace.Write(
    $"[JsonSpawner] Item={item.GetType().Name} " +
    $"Stackable={item.Stackable} " +
    $"SpawnAsStack={entry.SpawnAsStack}");
            if (state == null ||
                state.Definition == null ||
                entry == null ||
                item == null)
            {
                return;
            }

            var def = state.Definition;

            //
            // Stack-spawn path
            //
            if (item.Stackable &&
                entry.SpawnAsStack)
            {
                int amount =
                    Utility.RandomMinMax(
                        entry.MinCount,
                        entry.MaxCount);

                item.Amount = amount;

                Point3D location =
                    TileValidator.FindValidItemTile(
                        def.Map,
                        def.Location,
                        def.Radius,
                        item);

                try
                {
                    item.MoveToWorld(
                        location,
                        def.Map);
                }
                catch (Exception ex)
                {
                    SpawnTrace.Write(
                        $"[JsonSpawner] Item placement failed: {ex}");

                    item.Delete();
                    return;
                }

                AttachOwnership(
                    item,
                    def.Id,
                    entry,
                    def.RouteId);

                RegisterOwnership(
                    item,
                    def.Id,
                    state,
                    entry);

                SpawnTrace.Write(
                    $"[JsonSpawner] Spawned Stack " +
                    $"{entry.TemplateName} " +
                    $"Amount={amount}");

                return;
            }

            //
            // Item path: one instance per call. The population target
            // decides how many exist, so a looted item is replaced on
            // its own instead of in clumps.
            //
            Point3D spawnLocation =
                TileValidator.FindValidItemTile(
                    def.Map,
                    def.Location,
                    def.Radius,
                    item);

            try
            {
                item.MoveToWorld(
                    spawnLocation,
                    def.Map);
            }
            catch (Exception ex)
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] Item placement failed: {ex}");

                item.Delete();
                return;
            }

            if (item.Deleted)
            {
                return;
            }

            AttachOwnership(
                item,
                def.Id,
                entry,
                def.RouteId);

            RegisterOwnership(
                item,
                def.Id,
                state,
                entry);

            SpawnTrace.Write(
                $"[JsonSpawner] Spawned Item " +
                $"{entry.TemplateName} " +
                $"Amount={item.Amount} at {item.Location}");
        }
        //
        // ============================================================
        //  TAME RELEASE
        // ============================================================
        //

        //
        // Taming takes a creature out of the node's ownership for good.
        //
        // It is treated as a kill for capacity purposes and nothing
        // else: the record and the attachment go, the count drops, and a
        // replacement is queued on the node's usual delay. The pet keeps
        // existing and keeps its loot; it simply stops being the node's
        // creature.
        //
        // The attachment has to go with the record. Leaving it would
        // re-adopt the pet in RebuildOwnershipGlobal, which inflates the
        // count again at every restart, and would let DeleteNode retire a
        // player's pet along with the node.
        //
        private static bool ReleaseTamedCreature(Mobile mob)
        {
            if (mob == null || mob.Deleted)
            {
                return false;
            }

            if (!Ownership.TryGetValue(
                    mob,
                    out var info))
            {
                return false;
            }

            ActiveSpawnState state = info.State;

            Ownership.Remove(mob);

            state?.UnregisterEntity(mob);

            var attachment =
                XmlAttach.FindAttachment(
                    mob,
                    typeof(JsonSpawnerAttachment))
                as JsonSpawnerAttachment;

            //
            // Resolve before the attachment is deleted: it is the last
            // fallback when the ownership record's entry id no longer
            // matches the node.
            //
            SpawnEntry entry =
                state == null
                    ? null
                    : ResolveEntry(state, info.EntryId, attachment);

            if (entry != null && entry.CurrentCount > 0)
            {
                entry.CurrentCount--;
            }

            attachment?.Delete();

            if (state != null && entry != null)
            {
                QueueRespawn(state, entry);
            }

            SpawnTrace.Write(
                $"[JsonSpawner] Released tamed {mob.Name} " +
                $"({(entry == null ? "unknown entry" : entry.TemplateName)}) " +
                $"from {info.Id}");

            //
            // Not SpawnerHooks.OnSpawnedDeath and not HandleProgressiveKill:
            // the slot comes back, the kill credit does not.
            //
            return true;
        }

        //
        // Walk each node's own creatures and release the ones that are
        // controlled. LiveEntities is per node, so this never looks at a
        // creature the engine did not spawn. The list is copied because
        // releasing mutates the set.
        //
        private static void ReleaseControlledCreatures()
        {
            foreach (var state in ActiveStates.Values)
            {
                if (state == null || state.Definition == null)
                {
                    continue;
                }

                List<Mobile> controlled = null;

                foreach (object entity in state.LiveEntities)
                {
                    if (entity is BaseCreature creature &&
                        creature.Controlled)
                    {
                        if (controlled == null)
                        {
                            controlled = new List<Mobile>();
                        }

                        controlled.Add(creature);
                    }
                }

                if (controlled == null)
                {
                    continue;
                }

                foreach (Mobile creature in controlled)
                {
                    ReleaseTamedCreature(creature);
                }
            }
        }

        //
        // ============================================================
        //  DEATH HANDLING
        // ============================================================
        //

        public static void HandleMobileDeath(
    Mobile mob)
        {
            if (mob == null)
            {
                return;
            }

            if (!Ownership.TryGetValue(
                    mob,
                    out var info))
            {
                //
                // A tamed creature left the node when it was tamed, so
                // its death frees no slot and queues no replacement. That
                // is the expected outcome, not a missing record.
                //
                if (mob is BaseCreature tamed && tamed.Controlled)
                {
                    SpawnTrace.Write(
                        $"[JsonSpawner] {mob.Name} died tamed; the node " +
                        $"already replaced it.");

                    return;
                }

                SpawnTrace.Write(
                    $"[JsonSpawner] Ownership not found for mobile {mob}");

                return;
            }

            var state = info.State;

            Ownership.Remove(mob);

            state.UnregisterEntity(mob);

            var attachment =
                XmlAttach.FindAttachment(
                    mob,
                    typeof(JsonSpawnerAttachment))
                as JsonSpawnerAttachment;

            //
            // The ownership record carries the entry id, so the
            // creature still resolves when its attachment is gone.
            //
            SpawnEntry entry =
                ResolveEntry(
                    state,
                    info.EntryId,
                    attachment);

            if (entry == null)
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] Spawn entry not found for {mob}");

                return;
            }

            if (entry.CurrentCount > 0)
            {
                entry.CurrentCount--;
            }

            QueueRespawn(
                state,
                entry);

            SpawnerHooks.OnSpawnedDeath(state, entry, mob);

            //
            // A kill in the node's active tier counts toward that
            // tier's advancement requirement.
            //
            if (state.Definition.IsProgressive)
            {
                HandleProgressiveKill(state, entry);
            }

            SpawnTrace.Write(
                $"[JsonSpawner] Queued respawn for " +
                $"{entry.TemplateName}");
        }

        private static SpawnEntry ResolveSpawnEntry(
    ActiveSpawnState state,
    JsonSpawnerAttachment attachment)
        {
            if (state == null ||
                attachment == null)
            {
                return null;
            }

            var entry =
                state.Definition.SpawnEntries
                    .FirstOrDefault(
                        e => e.EntryId ==
                             attachment.SpawnEntryId);

            //
            // Legacy compatibility
            //
            if (entry == null &&
                !String.IsNullOrWhiteSpace(
                    attachment.TemplateName))
            {
                entry =
                    state.Definition.SpawnEntries
                        .FirstOrDefault(
                            e => e.TemplateName.Equals(
                                attachment.TemplateName,
                                StringComparison.OrdinalIgnoreCase));
            }

            return entry;
        }

        //
        // Entry resolution that does not depend on the attachment
        // surviving: the ownership record's entry id comes first,
        // then the attachment, then the legacy template name.
        //
        private static SpawnEntry ResolveEntry(
            ActiveSpawnState state,
            string entryId,
            JsonSpawnerAttachment attachment)
        {
            if (state?.Definition?.SpawnEntries == null)
            {
                return null;
            }

            var entries =
                state.Definition.SpawnEntries;

            SpawnEntry entry =
                !String.IsNullOrWhiteSpace(entryId)
                    ? entries.FirstOrDefault(
                        e => e.EntryId == entryId)
                    : null;

            if (entry != null)
            {
                return entry;
            }

            if (attachment != null)
            {
                entry =
                    entries.FirstOrDefault(
                        e => e.EntryId ==
                             attachment.SpawnEntryId);

                if (entry != null)
                {
                    return entry;
                }

                if (!String.IsNullOrWhiteSpace(
                        attachment.TemplateName))
                {
                    entry =
                        entries.FirstOrDefault(
                            e => e.TemplateName.Equals(
                                attachment.TemplateName,
                                StringComparison.OrdinalIgnoreCase));
                }
            }

            return entry;
        }

        //
        // ============================================================
        //  ITEM CONSUMPTION
        // ============================================================
        //

        //
        // An item leaves the world when it is picked up or dropped into
        // a container. Items have no death event, so that parent change
        // is what retires the spawn.
        //
        public static void HandleItemParentChanged(ItemParentChangedEventArgs e)
        {
            if (e == null ||
                e.Item == null ||
                e.Item.Deleted)
            {
                return;
            }

            //
            // World -> container/mobile only. Items nudged around the
            // ground or stacked into a pile stay alive.
            //
            if (e.OldParent != null ||
                e.Item.Parent == null)
            {
                return;
            }

            ConsumeSpawnedItem(e.Item);
        }

        //
        // Deleting a spawned item (decay, staff cleanup) retires it the
        // same way a pickup does.
        //
        public static void HandleItemDeleted(ItemDeletedEventArgs e)
        {
            if (e == null || e.Item == null)
            {
                return;
            }

            ConsumeSpawnedItem(e.Item);
        }

        public static void HandleItemConsumed(Item item)
        {
            ConsumeSpawnedItem(item);
        }

        private static void ConsumeSpawnedItem(Item item)
        {
            if (item == null)
            {
                return;
            }

            Ownership.TryGetValue(
                item,
                out var info);

            var attachment = FindAttachment(item);

            bool isMarked =
                info.State != null ||
                !String.IsNullOrWhiteSpace(info.Id) ||
                attachment != null;

            //
            // The world marker is durable, the ownership map is not:
            // recover the node and entry from the attachment whenever
            // the runtime record has been lost (reload, state rebuild).
            //
            string spawnerId =
                !String.IsNullOrWhiteSpace(info.Id)
                    ? info.Id
                    : attachment?.SpawnerId;

            string entryId =
                !String.IsNullOrWhiteSpace(info.EntryId)
                    ? info.EntryId
                    : attachment?.SpawnEntryId;

            var state = info.State;

            if (state == null &&
                !String.IsNullOrWhiteSpace(spawnerId))
            {
                ActiveStates.TryGetValue(
                    spawnerId,
                    out state);

                if (state != null)
                {
                    CrucibleLog.Detail(
                        $"[JsonSpawner] Recovered {item} for node " +
                        $"{spawnerId} from its attachment");
                }
            }

            Ownership.Remove(item);

            state?.UnregisterEntity(item);

            var entry =
                ResolveEntry(
                    state,
                    entryId,
                    attachment);

            //
            // The item is no longer a spawn. Drop the marker so a world
            // rebuild cannot adopt it again.
            //
            attachment?.Delete();

            if (state == null || entry == null)
            {
                //
                // Only a marked item is worth reporting: every other
                // item in the world passes through here when it is
                // looted, consumed or decayed.
                //
                if (isMarked)
                {
                    CrucibleLog.Detail(
                        $"[JsonSpawner] {item} left the world without a " +
                        $"spawn entry (node={spawnerId ?? "unknown"})");
                }

                return;
            }

            if (entry.CurrentCount > 0)
            {
                entry.CurrentCount--;
            }

            QueueRespawn(
                state,
                entry);

            CrucibleLog.Detail(
                $"[JsonSpawner] Consumed {entry.TemplateName} on node " +
                $"{state.Definition?.Id}, respawn queued " +
                $"({state.Definition?.MinDelay.TotalSeconds}-" +
                $"{state.Definition?.MaxDelay.TotalSeconds}s)");
        }

        //
        // ============================================================
        //  RESPAWN QUEUE
        // ============================================================
        //

        private static void QueueRespawn(
    ActiveSpawnState state,
    SpawnEntry entry)
        {
            if (state == null ||
                state.Definition == null ||
                entry == null)
            {
                return;
            }

            if (!IsEntryActive(state, entry))
            {
                return;
            }

            int max = GetMaxPopulation(entry);
            int queued = CountQueued(state, entry);

            //
            // Every pending respawn reserves a slot, so capacity is
            // alive + queued, not just alive. One queue node per death
            // is kept: the fill that runs when they fire reads the
            // remaining queue and never passes the ceiling.
            //
            if (entry.CurrentCount + queued >= max)
            {
                return;
            }

            var def = state.Definition;

            var node =
                new PendingRespawnNode
                {
                    SpawnState = state,
                    TargetEntry = entry,
                    ExecutionTime =
                        DateTime.UtcNow +
                        Utility.RandomMinMax(
                            def.MinDelay,
                            def.MaxDelay)
                };

            RespawnQueue.Add(node);

            SpawnTrace.Write(
                $"[JsonSpawner] Respawn queued: " +
                $"{entry.TemplateName}");
        }
        private static void ProcessRespawnQueue()
        {
            DateTime now =
                DateTime.UtcNow;

            foreach (var node in RespawnQueue.ToList())
            {
                if (node == null)
                {
                    continue;
                }

                if (now < node.ExecutionTime)
                {
                    continue;
                }

                var state =
                    node.SpawnState;

                var entry =
                    node.TargetEntry;

                if (state == null ||
                    state.Definition == null ||
                    entry == null ||
                    !IsEntryActive(state, entry))
                {
                    RespawnQueue.Remove(node);

                    continue;
                }

                //
                // A dead or gated node keeps its respawn. It stays in the
                // queue (so its slot stays reserved) and the proximity
                // watcher is what brings it back, not this pass.
                //
                if (state.Abandoned || !IsProximitySatisfied(state))
                {
                    continue;
                }

                RespawnQueue.Remove(node);

                //
                // Anything still queued reserves its own slot, so the
                // node that just fired only takes what is left and
                // never pushes the entry past its maximum.
                //
                //
                // No ceiling test here. FillPopulation already applies the
                // entry's MaxCount, the queued moves and the node's own
                // total, and a fill that cannot place anything places
                // nothing.
                //
                int before =
                    GetNodePopulation(state);

                //
                // FillPopulation retries a failed placement, so one
                // blocked tile cannot lose the spawn for good. It is
                // told this is a queued respawn, so at least one
                // creature comes back even if the roll lands low.
                //
                FillPopulation(
                    state,
                    entry,
                    true);

                int gained =
                    GetNodePopulation(state) - before;

                if (gained > 0)
                {
                    string figure =
                        state.Definition?.TotalCap > 0
                            ? $"pool {GetNodePopulation(state)}/" +
                              $"{state.Definition.TotalCap}"
                            : $"{entry.CurrentCount}/" +
                              $"{GetMaxPopulation(entry)}";

                    CrucibleLog.Detail(
                        $"[JsonSpawner] Respawned {entry.TemplateName} " +
                        $"x{gained} on node {state.Definition?.Id} ({figure})");
                }
                //
                // Nothing is printed when nothing was gained. A fill that
                // tried and placed nothing already says why on its own
                // line, with the attempt count and the last error. A fill
                // refused because the window closed, or because the slot
                // was refilled while this one waited, is not a failure at
                // all, so a second line would be wrong as well as noisy.
                //
            }

            //
            // One check per second, matching the scale respawn delays
            // are authored in now.
            //
            Timer.DelayCall(
                TimeSpan.FromSeconds(1),
                ProcessRespawnQueue);
        }

        //
        // ============================================================
        //  PROGRESSIVE LOGIC
        // ============================================================
        //

        private static void HandleProgressiveKill(
            ActiveSpawnState state,
            SpawnEntry entry)
        {
            if (state == null ||
                state.Definition == null ||
                entry == null)
            {
                return;
            }

            var def = state.Definition;

            if (!def.IsProgressive)
            {
                return;
            }

            int tier = Math.Max(1, state.CurrentTier);

            //
            // Only the tier the node is currently in advances; stray
            // kills from other tiers are ignored.
            //
            if (NormalizeTier(entry) != tier)
            {
                return;
            }

            state.KillsInCurrentTier++;

            state.LastProgressiveActivity =
                DateTime.UtcNow;

            int requiredKills = GetRequiredKills(def, tier);

            SpawnTrace.Write(
                $"[JsonSpawner] {def.Id}: tier {tier} kill " +
                $"{state.KillsInCurrentTier}/{requiredKills}");

            if (requiredKills <= 0 ||
                state.KillsInCurrentTier < requiredKills)
            {
                return;
            }

            SpawnTrace.Write(
                $"[JsonSpawner] {def.Id}: tier {tier} complete " +
                $"({state.KillsInCurrentTier} kills). Advancing.");

            AdvanceTier(state);
        }

        //
        // Remove every entity a node owns, releasing ownership
        // first: deleting an item raises the consumed hook, which
        // must not queue a respawn for the tier being retired.
        //
        private static void EjectEntities(ActiveSpawnState state)
        {
            if (state == null)
            {
                return;
            }

            foreach (var entity in state.LiveEntities.ToList())
            {
                RetireEntity(entity);
            }

            state.ClearEntities();
        }

        private static void AdvanceTier(
    ActiveSpawnState state)
        {
            if (state == null ||
                state.Definition == null)
            {
                return;
            }

            var def = state.Definition;

            if (!def.IsProgressive)
            {
                return;
            }

            int[] tiers = GetTiers(def);

            if (tiers.Length == 0)
            {
                return;
            }

            int current = Math.Max(1, state.CurrentTier);

            //
            // Move to the next tier that actually has entries. When
            // the last tier is finished the node cycles back to its
            // base tier instead of running dry and never respawning.
            //
            int next = tiers.FirstOrDefault(t => t > current);

            if (next == 0)
            {
                next = tiers[0];
            }

            EjectEntities(state);

            RespawnQueue.RemoveAll(
                r => r != null &&
                     r.SpawnState == state);

            foreach (var entry in def.SpawnEntries)
            {
                entry.CurrentCount = 0;
            }

            state.CurrentTier = next;

            state.KillsInCurrentTier = 0;

            state.LastProgressiveActivity =
                DateTime.UtcNow;

            //
            // FillPopulation respects the active tier, keeps the
            // retry/backoff behaviour and reports failures.
            //
            foreach (var entry in def.SpawnEntries)
            {
                FillPopulation(state, entry);
            }

            SpawnTrace.Write(
                $"[JsonSpawner] Advanced node " +
                $"{def.Id} to tier {state.CurrentTier}");
        }

        //
        // ============================================================
        //  PUBLIC HELPERS
        // ============================================================
        //
        public static void ReconcileNode(string id)
        {
            if (!ActiveStates.TryGetValue(
                    id,
                    out var state))
            {
                return;
            }

            foreach (var entry in state.Definition.SpawnEntries)
            {
                FillPopulation(state, entry);
            }
        }
        public static ActiveSpawnState GetActiveState(string id)
        {
            ActiveStates.TryGetValue(id, out var state);
            return state;
        }
    }
}
