using Server.Commands;
using Server.Engines.XmlSpawner2;
using Server.Mobiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using static Server.Config;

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

        public static readonly Dictionary<object, (string Id, ActiveSpawnState State)> Ownership =
            new Dictionary<object, (string Id, ActiveSpawnState State)>();

        public static readonly List<PendingRespawnNode> RespawnQueue =
            new List<PendingRespawnNode>();

        private static bool _initialized;

        private static DateTime _lastDefinitionWriteTime;
        private static bool _definitionsDirty;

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

        [CallPriority(1000)]
        public static void Initialize()
        {
            

            if (_initialized)
                return;

            _initialized = true;

            Debug("Initialize()");

            LoadDatabaseStreaming();

            ReconcileWorld();

            Timer.DelayCall(
                TimeSpan.FromSeconds(1),
                ProcessRespawnQueue);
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

        public static void CheckDefinitionChanges()
        {
            if (!File.Exists(DatabasePath))
            {
                return;
            }

            DateTime currentWriteTime =
                File.GetLastWriteTimeUtc(DatabasePath);

            if (currentWriteTime >
                _lastDefinitionWriteTime)
            {
                _definitionsDirty = true;
                _lastDefinitionWriteTime =
                    currentWriteTime;
            }
        }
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
                    (attachment.SpawnerId, state);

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

                if (!ActiveStates.TryGetValue(
                        attachment.SpawnerId,
                        out var state))
                {
                    continue;
                }

                Ownership[item] =
                    (attachment.SpawnerId, state);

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

        private static int GetPopulationTarget(SpawnEntry entry)
        {

            if (entry == null)
            {
                return 0;
            }
            //
            // Stack spawns represent
            // a single spawned entity.
            //
            if (entry.SpawnAsStack)
            {
                return 1;
            }

            //
            // Normal items and mobiles.
            //
            return entry.MinCount;
        }
        private static void ValidatePopulation()
        {
            SpawnTrace.Write("ENTER ValidatePopulation");
            SpawnTrace.Write($"ValidatePopulation: States={ActiveStates.Count}");
            foreach (var state in ActiveStates.Values)
            {
                foreach (var entry
                    in state.Definition.SpawnEntries)
                {
                    int targetPopulation =
                        GetPopulationTarget(entry);

                    while (
                        entry.CurrentCount <
                        targetPopulation)
                    {
                        SpawnEntity(
                            state,
                            entry);
                    }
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

                    Definitions[def.Id] = def;
                    ActiveStates[def.Id] = new ActiveSpawnState(def);
                }

                SpawnTrace.Write($"Definitions Deserialized = {defs.Count}");
                SpawnTrace.Write($"First Definition Map = {defs[0].Map?.Name}");

                SpawnTrace.Write($"[JsonSpawner] Loaded {Definitions.Count} definitions.");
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

        public static void CheckForDefinitionChanges()
        {
            if (!File.Exists(DatabasePath))
            {
                return;
            }

            DateTime currentWriteTime =
                File.GetLastWriteTimeUtc(DatabasePath);

            if (currentWriteTime <= _lastDefinitionWriteTime)
            {
                return;
            }

            _lastDefinitionWriteTime = currentWriteTime;
            _definitionsDirty = true;

            SpawnTrace.Write(
                "[JsonSpawner] Definition change detected.");
        }

        public static void ReconcileChangedNodes()
        {
            if (!_definitionsDirty)
            {
                return;
            }

            SpawnTrace.Write(
                "[JsonSpawner] Reloading definitions.");

            LoadDatabaseStreaming();

            _definitionsDirty = false;
        }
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

            LoadDatabaseStreaming();

            ReconcileWorld();
        }
        private const bool DebugEnabled = false;

        private static void Debug(string msg)
        {
            if (DebugEnabled)
                SpawnTrace.Write(
                    $"[JsonSpawner] {msg}");
        }
        public static void ResetAndReload()
        {
            _initialized = false;
            Initialize();
        }
        //
        // ============================================================
        //  SAVE DATABASE
        // ============================================================
        //

        public static void ForceSaveDatabase()
        {
            try
            {
                var opts = new JsonSerializerOptions
                {
                    WriteIndented = true,

                };

                string json = JsonSerializer.Serialize(Definitions.Values.ToList(), opts);
                File.WriteAllText(DatabasePath, json);

                SpawnTrace.Write("[JsonSpawner] Database saved.");
            }
            catch (Exception ex)
            {
                SpawnTrace.Write($"[JsonSpawner] Save failed: {ex.Message}");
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
                MinDelay = TimeSpan.FromMinutes(5),
                MaxDelay = TimeSpan.FromMinutes(10),
                IsProgressive = false,
                SpawnEntries = new List<SpawnEntry>(),
                TierAdvancementKills = new Dictionary<int, int>()
            };

            Definitions[id] = def;
            ActiveStates[id] = new ActiveSpawnState(def);

            ForceSaveDatabase();
        }

        //
        // ============================================================
        //  UPDATE DEFINITION
        // ============================================================
        //

        public static void UpdateSpawnDefinition(string id, SpawnDefinition updated)
        {
            Definitions[id] = updated;
            ActiveStates[id] = new ActiveSpawnState(updated);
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

            foreach (var kv in Ownership.Where(k => k.Value.Id == id).ToList())
            {
                if (kv.Key is Mobile mob)
                {
                    mob.Delete();
                }
                else if (kv.Key is Item item)
                {
                    item.Delete();
                }
                Ownership.Remove(kv.Key);
            }

            ForceSaveDatabase();
        }

        //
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
                entry == null)
            {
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

        private static object CreateEntity(SpawnEntry entry)
        {
            if (entry == null ||
                String.IsNullOrWhiteSpace(
                    entry.TemplateName))
            {
                return null;
            }

            Type t =
                ScriptCompiler.FindTypeByName(
                    entry.TemplateName);

            if (t == null)
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] Unknown template: {entry.TemplateName}");

                return null;
            }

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
                try
                {
                    var prop =
                        target.GetType().GetProperty(
                            kv.Key);

                    if (prop == null ||
                        !prop.CanWrite)
                    {
                        continue;
                    }

                    object value =
                        Convert.ChangeType(
                            kv.Value,
                            prop.PropertyType);

                    prop.SetValue(
                        target,
                        value);
                }
                catch (Exception ex)
                {
                    SpawnTrace.Write(
                        $"[JsonSpawner] Property {kv.Key} failed: {ex.Message}");
                }
            }
        }
        private static void AttachOwnership(object entity, string spawnerId, SpawnEntry entry)
        {
            if (entity == null ||
                entry == null)
            {
                return;
            }

            var attachment =
                new JsonSpawnerAttachment(
                    spawnerId,
                    entry.EntryId,
                    entry.TemplateName);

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
                    (spawnerId, state));
            }
            else
            {
                Ownership[entity] =
                    (spawnerId, state);
            }

            state.RegisterEntity(
                entity);

            entry.CurrentCount++;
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
                TileValidator.FindValidSpawnTile(
                    def.Map,
                    def.Location,
                    def.Radius,
                    entry.TemplateName);

            try
            {
                mob.MoveToWorld(
                    location,
                    def.Map);
            }
            catch (Exception ex)
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] MoveToWorld failed for " +
                    $"{entry.TemplateName}: {ex}");

                mob.Delete();
                return;
            }

            if (mob.Deleted)
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] {entry.TemplateName} " +
                    $"was deleted immediately after spawning.");

                return;
            }

            if (mob.Map == null ||
                mob.Map == Map.Internal)
            {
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

            AttachOwnership(
                mob,
                def.Id,
                entry);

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
                    TileValidator.FindValidSpawnTile(
                        def.Map,
                        def.Location,
                        def.Radius,
                        entry.TemplateName);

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
                    entry);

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
            // Distributed-item path
            //
            int quantity =
                Utility.RandomMinMax(
                    entry.MinCount,
                    entry.MaxCount);

            //
            // The original item instance
            // is only a template.
            //
            item.Delete();

            for (int i = 0;
                 i < quantity;
                 i++)
            {
                Item instance =
                    CreateEntity(entry) as Item;

                if (instance == null)
                {
                    continue;
                }

                ApplyProperties(
                    instance,
                    entry);

                Point3D location =
                    TileValidator.FindValidSpawnTile(
                        def.Map,
                        def.Location,
                        def.Radius,
                        entry.TemplateName);

                try
                {
                    instance.MoveToWorld(
                        location,
                        def.Map);
                }
                catch
                {
                    instance.Delete();
                    continue;
                }

                AttachOwnership(
                    instance,
                    def.Id,
                    entry);

                RegisterOwnership(
                    instance,
                    def.Id,
                    state,
                    entry);
            }

            SpawnTrace.Write(
                $"[JsonSpawner] Spawned {quantity} instances of " +
                $"{entry.TemplateName}");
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

            if (attachment == null)
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] Missing attachment on {mob}");

                return;
            }

            SpawnEntry entry =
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
        // ============================================================
        //  ITEM CONSUMPTION
        // ============================================================
        //

        public static void HandleItemConsumed(
    Item item)
        {
            if (item == null)
            {
                return;
            }

            if (!Ownership.TryGetValue(
                    item,
                    out var info))
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] Ownership not found for item {item}");

                return;
            }

            var state = info.State;

            Ownership.Remove(item);

            state.UnregisterEntity(item);

            var attachment =
                XmlAttach.FindAttachment(
                    item,
                    typeof(JsonSpawnerAttachment))
                as JsonSpawnerAttachment;

            if (attachment == null)
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] Missing attachment on {item}");

                return;
            }

            var entry =
                ResolveSpawnEntry(
                    state,
                    attachment);

            if (entry == null)
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] Spawn entry not found for {item}");

                return;
            }

            if (entry.CurrentCount > 0)
            {
                entry.CurrentCount--;
            }

            QueueRespawn(
                state,
                entry);

            SpawnTrace.Write(
                $"[JsonSpawner] Queued respawn for " +
                $"{entry.TemplateName}");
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

            int targetPopulation =
                GetPopulationTarget(entry);

            if (entry.CurrentCount >= targetPopulation)
            {
                return;
            }

            //
            // Prevent duplicate queued respawns
            //
            if (RespawnQueue.Any(
                    r =>
                        r.SpawnState == state &&
                        r.TargetEntry == entry))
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

                RespawnQueue.Remove(node);

                var state =
                    node.SpawnState;

                var entry =
                    node.TargetEntry;

                if (state == null ||
                    state.Definition == null ||
                    entry == null)
                {
                    continue;
                }

                int targetPopulation =
                    GetPopulationTarget(entry);

                if (entry.CurrentCount >= targetPopulation)
                {
                    continue;
                }

                SpawnEntity(
                    state,
                    entry);

                SpawnTrace.Write(
                    $"[JsonSpawner] Respawned " +
                    $"{entry.TemplateName}");
            }

            Timer.DelayCall(
                TimeSpan.FromSeconds(2),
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
                state.Definition == null)
            {
                return;
            }

            state.KillsInCurrentTier++;

            state.LastProgressiveActivity =
                DateTime.UtcNow;

            var def = state.Definition;

            if (!def.TierAdvancementKills.TryGetValue(
                    state.CurrentTier,
                    out int requiredKills))
            {
                SpawnTrace.Write(
                    $"[JsonSpawner] No advancement requirement defined for tier {state.CurrentTier}");

                return;
            }

            if (requiredKills <= 0)
            {
                return;
            }

            if (state.KillsInCurrentTier <
                requiredKills)
            {
                return;
            }

            SpawnTrace.Write(
                $"[JsonSpawner] Tier {state.CurrentTier} complete. Advancing.");

            AdvanceTier(state);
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

            //
            // Remove all currently-owned entities.
            //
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

                Ownership.Remove(entity);
            }

            state.ClearEntities();

            //
            // Remove any queued respawns belonging
            // to the outgoing tier.
            //
            RespawnQueue.RemoveAll(
                r => r != null &&
                     r.SpawnState == state);

            //
            // Advance tier.
            //
            state.CurrentTier++;

            state.KillsInCurrentTier = 0;

            state.LastProgressiveActivity =
                DateTime.UtcNow;

            //
            // Reset counts.
            //
            foreach (var entry in def.SpawnEntries)
            {
                entry.CurrentCount = 0;
            }

            //
            // Spawn entries belonging to
            // the newly-active tier.
            //
            foreach (var entry in def.SpawnEntries
                         .Where(e => e.Tier ==
                                     state.CurrentTier))
            {
                int targetPopulation =
                    GetPopulationTarget(entry);

                for (int i = 0;
                     i < targetPopulation;
                     i++)
                {
                    SpawnEntity(
                        state,
                        entry);
                }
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
                int targetPopulation =
                    GetPopulationTarget(entry);

                while (entry.CurrentCount <
                       targetPopulation)
                {
                    SpawnEntity(
                        state,
                        entry);
                }
            }
        }
        public static ActiveSpawnState GetActiveState(string id)
        {
            ActiveStates.TryGetValue(id, out var state);
            return state;
        }
    }
}
