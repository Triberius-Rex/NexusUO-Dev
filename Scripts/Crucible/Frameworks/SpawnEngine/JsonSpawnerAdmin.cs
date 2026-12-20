// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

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
            bool liveDestination = String.IsNullOrWhiteSpace(destinationFile);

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
                            destinationJson,
                            liveDestination
                                ? JsonSpawnerEngine.Definitions.Values
                                : null);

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
