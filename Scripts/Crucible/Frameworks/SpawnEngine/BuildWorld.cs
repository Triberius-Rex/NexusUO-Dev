using System;
using System.Diagnostics;
using Server;
using Server.Commands;

namespace Server.Engines.JsonSpawner

{
    public static class BuildWorld
    {
        internal static void Initialize()
        {
            CommandHandlers.Register(
                "BuildWorld",
                AccessLevel.Administrator,
                BuildWorld_OnCommand);
        }

        private static void BuildWorld_OnCommand(CommandEventArgs e)
        {
            Mobile admin = e.Mobile;

            if (admin == null)
            {
                return;
            }

            if (JsonSpawnerAdmin.HasLiveRouteNodes(out var liveRoutes))
            {
                string warning = JsonSpawnerAdmin.LiveRouteWarning(
                    liveRoutes,
                    "BuildWorld");

                admin.SendMessage(33, warning);
                Console.WriteLine("[BuildWorld] " + warning);
                return;
            }

            var total = Stopwatch.StartNew();

            TimeSpan migrationTime = TimeSpan.Zero;
            TimeSpan reloadTime = TimeSpan.Zero;
            TimeSpan createWorldTime = TimeSpan.Zero;
            TimeSpan fillableTime = TimeSpan.Zero;
            TimeSpan ownershipTime = TimeSpan.Zero;
            TimeSpan validationTime = TimeSpan.Zero;

            admin.SendMessage(1152, "Beginning BuildWorld pipeline...");

            try
            {
                migrationTime = ExecuteStage(
                    admin,
                    "XML Migration",
                    () =>
                    {
                        JsonSpawnerAdmin.ExecuteMigrationSequence(admin);
                    });

                reloadTime = ExecuteStage(
                    admin,
                    "Json Reload",
                    () =>
                    {
                        JsonSpawnerEngine.Reload();
                    });

                createWorldTime = ExecuteStage(
                    admin,
                    "CreateWorld",
                    () =>
                    {
                        CommandSystem.Handle(admin, "[CreateWorld nogump");
                    });               

                ownershipTime = ExecuteStage(
                    admin,
                    "Ownership Rebuild",
                    () =>
                    {
                        // TODO
                        // SpawnReconciliationEngine.RebuildOwnershipGlobal();
                    });

                validationTime = ExecuteStage(
                    admin,
                    "Population Validation",
                    () =>
                    {
                        // TODO
                        // SpawnReconciliationEngine.ValidatePopulation();
                    });

                total.Stop();

                Console.WriteLine();
                Console.WriteLine("==================================================");
                Console.WriteLine("BUILD WORLD REPORT");
                Console.WriteLine("==================================================");
                Console.WriteLine();

                Console.WriteLine($"XML Migration         : {migrationTime.TotalSeconds:F3}s");
                Console.WriteLine($"Json Reload           : {reloadTime.TotalSeconds:F3}s");
                Console.WriteLine($"CreateWorld           : {createWorldTime.TotalSeconds:F3}s");                
                Console.WriteLine($"Ownership Rebuild     : {ownershipTime.TotalMilliseconds:F3}ms");
                Console.WriteLine($"Population Validation : {validationTime.TotalMilliseconds:F3}ms");

                Console.WriteLine();
                Console.WriteLine($"TOTAL BUILD TIME      : {total.Elapsed.TotalSeconds:F3}s");
                Console.WriteLine();
                Console.WriteLine("==================================================");

                admin.SendMessage(1152, "BuildWorld completed.");
            }
            catch (Exception ex)
            {
                admin.SendMessage(
                    33,
                    $"BuildWorld failed: {ex.Message}");

                Console.WriteLine("[BuildWorld] FAILED");
                Console.WriteLine(ex);
            }
        }

        private static TimeSpan ExecuteStage(
            Mobile admin,
            string stageName,
            Action action)
        {
            admin.SendMessage(54, $"Running {stageName}...");

            var sw = Stopwatch.StartNew();

            action();

            sw.Stop();

            return sw.Elapsed;
        }
    }
}
