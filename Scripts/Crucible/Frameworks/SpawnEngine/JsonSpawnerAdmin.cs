using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using Server;
using Server.Commands;
using Server.Commands.Generic;

namespace Server.Engines.JsonSpawner
{
    public class JsonSpawnerAdmin : BaseCommand
    {
        internal static void Initialize()
        {
            //
            // Migration only.
            // BuildWorld owns reload + provisioning.
            //
            TargetCommands.Register(new MigrateSpawnsCommand());
        }

        //
        // Migration rebuilds all_spawns.json from the XML exports, which drops
        // route and invasion data that exists only in the JSON database.
        // Refuse a live write while any such node is loaded; a scratch
        // destination still runs because it does not touch the live file.
        //
        public static bool HasLiveRouteNodes(out List<string> ids)
        {
            ids = new List<string>();

            foreach (KeyValuePair<string, SpawnDefinition> pair in JsonSpawnerEngine.Definitions)
            {
                SpawnDefinition definition = pair.Value;

                if (definition == null)
                {
                    continue;
                }

                bool hasRoute =
                    definition.Route != null && definition.Route.Count > 0;
                bool invasion = string.Equals(
                    definition.Kind,
                    InvasionRoute.InvasionKind,
                    StringComparison.OrdinalIgnoreCase);

                if (hasRoute || invasion)
                {
                    ids.Add(pair.Key);
                }
            }

            ids.Sort(StringComparer.OrdinalIgnoreCase);
            return ids.Count > 0;
        }

        public static string LiveRouteWarning(List<string> ids, string operation)
        {
            string listed;

            if (ids.Count <= 8)
            {
                listed = string.Join(", ", ids);
            }
            else
            {
                listed = string.Join(", ", ids.GetRange(0, 8)) +
                         $", +{ids.Count - 8} more";
            }

            return operation +
                   $" refused: {ids.Count} live route/invasion spawn node(s) " +
                   "would be lost, because this regenerates " +
                   "Spawns/all_spawns.json from XML. Nodes: " + listed +
                   ". Use [JsonReload and [JsonSave for normal edits, or back " +
                   "up and remove the routed nodes before running this command.";
        }

        public static bool ExecuteMigrationSequence(Mobile admin)
        {
            return ExecuteMigrationSequence(admin, null, null);
        }

        //
        // No paths means the live database, which is what [MigrateSpawns has
        // always done. A source folder and a destination file point the same
        // migration somewhere else, so a full run can be read and diffed
        // without touching Spawns/all_spawns.json. `admin` may be null: the
        // result then goes to the console only, which is how the tests and a
        // console run call it.
        //
        public static bool ExecuteMigrationSequence(
            Mobile admin,
            string sourceFolder,
            string destinationFile)
        {
            if (String.IsNullOrWhiteSpace(destinationFile) &&
                HasLiveRouteNodes(out List<string> liveRoutes))
            {
                string warning =
                    LiveRouteWarning(liveRoutes, "XML to JSON migration");

                admin?.SendMessage(33, warning);
                Console.WriteLine("[JsonSpawner] " + warning);
                return false;
            }

            string stockFolder =
                ResolvePath(sourceFolder, "Spawns");

            string destinationJson =
                ResolvePath(destinationFile, "Spawns/all_spawns.json");

            admin?.SendMessage(
                0x55,
                $"XML -> JSON migration: {stockFolder} -> {destinationJson}");

            try
            {
                string destinationFolder =
                    Path.GetDirectoryName(destinationJson);

                if (!String.IsNullOrEmpty(destinationFolder))
                {
                    Directory.CreateDirectory(destinationFolder);
                }

                bool success =
                    XmlToNativeJsonConverter
                        .RunPrioritizedLayeredMigration(
                            stockFolder,
                            destinationJson);

                if (success)
                {
                    admin?.SendMessage(
                        1152,
                        $"Migration complete. JSON written to {destinationJson}.");
                }
                else
                {
                    admin?.SendMessage(
                        33,
                        $"Migration failed. See the console. Source: {stockFolder}");
                }

                return success;
            }
            catch (Exception ex)
            {
                admin?.SendMessage(
                    33,
                    $"Migration failed: {ex.Message}");

                return false;
            }
        }

        //
        // A relative path is taken from the shard's own folder, so
        // "[MigrateSpawns scratch scratch.json" lands beside the executable
        // and not in whatever folder the console was started from.
        //
        public static string ResolvePath(string value, string fallback)
        {
            string path =
                String.IsNullOrWhiteSpace(value)
                    ? fallback
                    : value.Trim();

            return Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(Path.Combine(Core.BaseDirectory, path));
        }
    }

    // ============================================================
    // XML -> JSON MIGRATION ONLY
    // ============================================================
    public class MigrateSpawnsCommand : BaseCommand
    {
        public MigrateSpawnsCommand()
        {
            AccessLevel = AccessLevel.Administrator;

            Supports =
                CommandSupport.Simple |
                CommandSupport.Self;

            Commands = new[] { "MigrateSpawns" };

            ObjectTypes = ObjectTypes.All;

            Usage = "MigrateSpawns [<sourceFolder> <destinationFile>]";

            Description =
                "Runs the XML -> JSON migration only. With no arguments it " +
                "rewrites Spawns/all_spawns.json; with a source folder and a " +
                "destination file it writes there instead, which is how a " +
                "full migration is tested without touching the live database.";

            ListOptimized = true;
        }

        public override void ExecuteList(
            CommandEventArgs e,
            ArrayList list)
        {
            Execute(e, null);
        }

        public override void Execute(
            CommandEventArgs e,
            object obj)
        {
            JsonSpawnerAdmin.ExecuteMigrationSequence(
                e.Mobile,
                e.Length > 0 ? e.GetString(0) : null,
                e.Length > 1 ? e.GetString(1) : null);
        }
    }
}
