using System;
using System.IO;
using System.Collections;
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
            if (admin == null)
            {
                return false;
            }

            admin.SendMessage(
                0x55,
                "Starting XML -> JSON migration...");

            string stockFolder =
                Path.Combine(
                    Core.BaseDirectory,
                    "Spawns");

            string destinationJson =
                Path.Combine(
                    Core.BaseDirectory,
                    "Spawns/all_spawns.json");

            try
            {
                bool success =
                    XmlToNativeJsonConverter
                        .RunPrioritizedLayeredMigration(
                            stockFolder,
                            destinationJson);

                if (success)
                {
                    admin.SendMessage(
                        1152,
                        "Migration complete. JSON database saved.");

                    admin.SendMessage(
                        1152,
                        "Run [BuildWorld to provision the migrated definitions.");
                }
                else
                {
                    admin.SendMessage(
                        33,
                        "Migration failed.");
                }

                return success;
            }
            catch (Exception ex)
            {
                admin.SendMessage(
                    33,
                    $"Migration failed: {ex.Message}");

                return false;
            }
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

            Usage = "MigrateSpawns";

            Description =
                "Runs the XML -> JSON migration only.";

            ListOptimized = true;
        }

        public override void ExecuteList(
            CommandEventArgs e,
            ArrayList list)
        {
            JsonSpawnerAdmin.ExecuteMigrationSequence(
                e.Mobile);
        }

        public override void Execute(
            CommandEventArgs e,
            object obj)
        {
            JsonSpawnerAdmin.ExecuteMigrationSequence(
                e.Mobile);
        }
    }
}
