// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Diagnostics;
using System.IO;
using Server;
using Server.Commands;
using Server.Commands.Generic;

namespace Server.Engines.JsonSpawner
{
    public class JsonSpawnerCommands : BaseCommand
    {
        internal static void Initialize()
        {
            //
            // NexusUO uses TargetCommands.Register for BaseCommand subclasses.
            //
            TargetCommands.Register(new AddJsonSpawnCommand());

            //
            // Reload only.
            //
            // [BuildWorld reloads the database too, but it runs the
            // XML -> JSON migration first, which rewrites
            // Spawns/all_spawns.json from the XML files. This command
            // reads the master file back in and leaves it alone.
            //
            CommandSystem.Register(
                "JsonReload",
                AccessLevel.Administrator,
                JsonReload_OnCommand);

            //
            // The deliberate override for a blocked save: the shard's
            // in-memory set replaces the file even though the file was
            // changed underneath it.
            //
            CommandSystem.Register(
                "JsonSave",
                AccessLevel.Administrator,
                JsonSave_OnCommand);

            //
            // A node that gave up logs once and then stays quiet. This is
            // the way back without a restart, after the node has been
            // moved or its template restored.
            //
            CommandSystem.Register(
                "JsonResetNode",
                AccessLevel.Administrator,
                JsonResetNode_OnCommand);

            //
            // Read-only. A population can grow past its ceilings with no
            // node looking wrong, because the cached entry totals and
            // what is actually alive are two different numbers. This
            // prints both per node, then lists creatures whose node the
            // database no longer defines.
            //
            CommandSystem.Register(
                "SpawnAudit",
                AccessLevel.Administrator,
                SpawnAudit_OnCommand);

            //
            // The cleanup beside the audit. TileValidator used to build a
            // probe creature per spawn attempt and leave it at
            // Map.Internal, 0,0,0; this lists them, and deletes them only
            // when asked. A dry run is the default because deleting world
            // entities is not something a typo should do.
            //
            CommandSystem.Register(
                "SpawnPurge",
                AccessLevel.Administrator,
                SpawnPurge_OnCommand);

            //
            // The whole-shard rebuild. One node is `RespawnNode`, 6,414 is a
            // different animal: the pass is sliced across timer pulses, and a
            // bare dry run is the default because it resets every node's tier
            // progression.
            //
            CommandSystem.Register(
                "SpawnRespawnAll",
                AccessLevel.Administrator,
                SpawnRespawnAll_OnCommand);
        }

        [Usage("SpawnRespawnAll [confirm]")]
        [Description("Rebuilds every JSON spawn node where it stands: each node despawns what it owns, resets tier progression and fills again. A dry run unless the argument is 'confirm'. The pass is sliced across timer pulses so the shard keeps running.")]
        private static void SpawnRespawnAll_OnCommand(CommandEventArgs e)
        {
            bool run = e.Length > 0 &&
                       String.Equals(
                           e.GetString(0).Trim(),
                           "confirm",
                           StringComparison.OrdinalIgnoreCase);

            int nodes = JsonSpawnerEngine.ActiveStates.Count;
            long population = JsonSpawnerEngine.PopulationCount();

            if (!run)
            {
                string dry =
                    $"SpawnRespawnAll (dry run): {nodes} node(s), {population} creature(s) " +
                    $"would be despawned and rebuilt. Run [SpawnRespawnAll confirm to do it.";

                Console.WriteLine($"[SpawnRespawnAll] {dry}");

                e.Mobile?.SendMessage(1152, dry);

                return;
            }

            Mobile from = e.Mobile;

            bool started = JsonSpawnerEngine.RespawnAll(
                100,
                (removed, rebuilt) =>
                {
                    string done =
                        $"SpawnRespawnAll: rebuilt {nodes} node(s), removed {removed}, " +
                        $"population now {rebuilt}.";

                    Console.WriteLine($"[SpawnRespawnAll] {done}");

                    if (from != null && !from.Deleted)
                    {
                        from.SendMessage(1152, done);
                    }
                });

            if (!started)
            {
                const string busy = "SpawnRespawnAll is already running.";

                Console.WriteLine($"[SpawnRespawnAll] {busy}");

                e.Mobile?.SendMessage(33, busy);

                return;
            }

            string began =
                $"SpawnRespawnAll started: {nodes} node(s), {population} creature(s).";

            Console.WriteLine($"[SpawnRespawnAll] {began}");

            e.Mobile?.SendMessage(1152, $"{began} A message follows when it finishes.");
        }

        [Usage("SpawnPurge [confirm]")]
        [Description("Lists the mobile probes left at Map.Internal 0,0,0 with no owner (the TileValidator leak) and writes them to Logs/SpawnAudit/. A dry run unless the argument is 'confirm'.")]
        private static void SpawnPurge_OnCommand(CommandEventArgs e)
        {
            bool delete = e.Length > 0 &&
                          String.Equals(
                              e.GetString(0).Trim(),
                              "confirm",
                              StringComparison.OrdinalIgnoreCase);

            var timer = Stopwatch.StartNew();

            int found;
            int deleted;
            string reportPath;

            try
            {
                found = JsonSpawnerEngine.PurgeInternalProbes(delete, out deleted, out reportPath);
            }
            catch (Exception ex)
            {
                timer.Stop();

                Console.WriteLine(
                    $"[SpawnPurge] failed after {timer.ElapsedMilliseconds} ms: {ex}");

                e.Mobile?.SendMessage(33, $"SpawnPurge failed: {ex.Message}");

                return;
            }

            timer.Stop();

            string message = delete
                ? $"SpawnPurge: deleted {deleted} of {found} internal probe mobile(s) " +
                  $"in {timer.ElapsedMilliseconds} ms."
                : $"SpawnPurge (dry run): {found} internal probe mobile(s) found, nothing " +
                  $"deleted. Run [SpawnPurge confirm to delete them.";

            Console.WriteLine($"[SpawnPurge] {message}");
            Console.WriteLine($"[SpawnPurge] report written to {reportPath}");

            e.Mobile?.SendMessage(
                1152,
                $"{message} Report: Logs/SpawnAudit/{Path.GetFileName(reportPath)}");
        }

        [Usage("JsonSave")]
        [Description("Writes Spawns/all_spawns.json from the shard's in-memory spawn set, replacing any edit made to the file in the meantime.")]
        private static void JsonSave_OnCommand(CommandEventArgs e)
        {
            bool written = JsonSpawnerEngine.SaveDatabaseNow(true);

            string message = written
                ? $"JsonSave: wrote {JsonSpawnerEngine.Definitions.Count} definitions."
                : "JsonSave failed; see the server console.";

            Console.WriteLine("[JsonSpawner] " + message);

            e.Mobile?.SendMessage(1152, message);
        }

        [Usage("SpawnAudit [nodeId]")]
        [Description("Prints each spawn node's authored ceilings beside the population the engine counts as live, then lists mobiles whose JsonSpawnerAttachment names a node that is no longer in Spawns/all_spawns.json. With a node id or part of one, prints that node entry by entry.")]
        private static void SpawnAudit_OnCommand(CommandEventArgs e)
        {
            string filter = e.Length > 0 && !String.IsNullOrWhiteSpace(e.GetString(0))
                ? e.GetString(0).Trim()
                : null;

            var timer = Stopwatch.StartNew();

            int orphans;
            int unattached;
            string reportPath;

            try
            {
                orphans = JsonSpawnerEngine.Audit(filter, out reportPath, out unattached);
            }
            catch (Exception ex)
            {
                timer.Stop();

                Console.WriteLine(
                    $"[SpawnAudit] failed after {timer.ElapsedMilliseconds} ms: {ex}");

                e.Mobile?.SendMessage(33, $"SpawnAudit failed: {ex.Message}");

                return;
            }

            timer.Stop();

            Console.WriteLine($"[SpawnAudit] done in {timer.ElapsedMilliseconds} ms.");

            string scope = filter == null
                ? "all nodes"
                : $"nodes matching '{filter}'";

            e.Mobile?.SendMessage(
                1152,
                $"SpawnAudit ({scope}): {orphans} mobile(s) owned by a node that is " +
                $"no longer defined, {unattached} with no ownership at all. " +
                $"Report: Logs/SpawnAudit/{Path.GetFileName(reportPath)}");
        }

        [Usage("JsonResetNode <nodeId>")]
        [Description("Clears the abandonment flag and the failed-fill count on one spawn node so it retries without a restart. Runtime only: the database is not touched.")]
        private static void JsonResetNode_OnCommand(CommandEventArgs e)
        {
            if (e.Length < 1)
            {
                e.Mobile.SendMessage("Usage: [JsonResetNode <nodeId>");

                return;
            }

            string id = e.GetString(0).Trim();

            if (!JsonSpawnerEngine.ActiveStates.ContainsKey(id))
            {
                e.Mobile.SendMessage(33, $"No spawn node '{id}'.");

                return;
            }

            JsonSpawnerEngine.ResetAbandoned(id);

            e.Mobile.SendMessage(
                53,
                $"Node '{id}' will retry on its next fill.");
        }

        [Usage("JsonReload")]
        [Description("Reloads Spawns/all_spawns.json into the running shard without running the XML migration.")]
        private static void JsonReload_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            int before = JsonSpawnerEngine.Definitions.Count;

            var timer = Stopwatch.StartNew();

            try
            {
                JsonSpawnerEngine.Reload();
            }
            catch (Exception ex)
            {
                timer.Stop();

                Console.WriteLine(
                    $"[JsonSpawner] JsonReload failed after " +
                    $"{timer.ElapsedMilliseconds} ms: {ex}");

                from?.SendMessage(33, $"JsonReload failed: {ex.Message}");

                return;
            }

            timer.Stop();

            int after = JsonSpawnerEngine.Definitions.Count;

            Console.WriteLine(
                $"[JsonSpawner] JsonReload: {before} -> {after} definitions " +
                $"in {timer.ElapsedMilliseconds} ms " +
                $"(active states: {JsonSpawnerEngine.ActiveStates.Count}).");

            //
            // A reload only reads definitions. Proxies and creatures of a
            // node that is no longer in the file stay in the world, so
            // point the operator at a restart when the set shrank.
            //
            if (after < before)
            {
                Console.WriteLine(
                    "[JsonSpawner] JsonReload: fewer definitions than before; " +
                    "proxies and spawns of removed nodes stay in the world " +
                    "until a restart.");
            }

            Console.WriteLine(
                "[JsonSpawner] JsonReload: XML migration not run; " +
                "Spawns/all_spawns.json left unchanged.");

            from?.SendMessage(
                1152,
                $"Json spawners reloaded: {before} -> {after} definitions " +
                $"in {timer.ElapsedMilliseconds} ms.");
        }
    }

    // ============================================================
    //  MANUAL PROXY PLACEMENT COMMAND
    // ============================================================

    public class AddJsonSpawnCommand : BaseCommand
    {
        public AddJsonSpawnCommand()
        {
            AccessLevel = AccessLevel.Administrator;
            Supports = CommandSupport.Simple | CommandSupport.Self;

            Commands = new[] { "AddJsonSpawn", "AddJSpawn" };
            ObjectTypes = ObjectTypes.All;

            Usage = "AddJsonSpawn";
            Description = "Adds a JsonSpawner proxy node at the targeted location.";
        }

        public override void Execute(CommandEventArgs e, object obj)
        {
            IPoint3D p = obj as IPoint3D;
            if (p == null)
                return;

            //
            // Normalize target location
            //
            if (p is Item item)
                p = item.GetWorldTop();
            else if (p is Mobile mob)
                p = mob.Location;

            Point3D targetLoc = new Point3D(p);
            Mobile admin = e.Mobile;

            //
            // Generate unique ID
            //
            string newSpawnId = $"manual_spawn_{Guid.NewGuid().ToString()[..8]}";

            //
            // Create proxy node with readable name
            //
            JsonSpawnerProxy proxy = new JsonSpawnerProxy(newSpawnId, "Manual Json Spawner");

            //
            // Move proxy into the world FIRST
            //
            proxy.MoveToWorld(targetLoc, admin.Map);

            //
            // Create definition AFTER proxy is placed
            //
            JsonSpawnerEngine.CreateManualSpawnDefinition(newSpawnId, targetLoc, admin.Map);

            //
            // Register proxy AFTER definition exists
            //
            JsonSpawnerEngine.RegisterProxyObject(proxy);

            admin.SendMessage(1152, $"JsonSpawner proxy created with ID '{newSpawnId}'.");
            admin.SendMessage(1152, "Double-click the proxy or use [JProps to configure it.");
        }
    }
}
