using System;

using Server;
using Server.Commands;

namespace Server.Misc
{
    //
    // The two backup actions a person runs: keep this world with a reason, and
    // queue a restore to run at the next start. Both live in BackupStore; these
    // are the in-game words for them.
    //
    public static class BackupCommands
    {
        public static void Initialize()
        {
            CommandSystem.Register(
                "KeepBackup",
                AccessLevel.Administrator,
                KeepBackup_OnCommand);

            CommandSystem.Register(
                "RestoreSetup",
                AccessLevel.Administrator,
                RestoreSetup_OnCommand);

            CommandSystem.Register(
                "RestoreLater",
                AccessLevel.Administrator,
                RestoreLater_OnCommand);
        }

        [Usage("KeepBackup <reason>")]
        [Description(
            "Copies the world, Encyclopedia/ and Data/ into Backups/Kept/ with " +
            "the reason in the name. No rotation removes it.")]
        private static void KeepBackup_OnCommand(CommandEventArgs e)
        {
            if (e.Length != 1)
            {
                e.Mobile.SendMessage("Format: KeepBackup <reason>");
                return;
            }

            string kept = BackupStore.Keep(e.GetString(0));

            if (kept == null)
            {
                e.Mobile.SendMessage("The backup was not made. The console says why.");
                return;
            }

            e.Mobile.SendMessage("Kept Backups/Kept/{0}.", kept);
        }

        [Usage("RestoreSetup")]
        [Description("Lists the folders a restore may name.")]
        private static void RestoreSetup_OnCommand(CommandEventArgs e)
        {
            string[] names = BackupStore.Restorable();

            if (names.Length == 0)
            {
                e.Mobile.SendMessage("No backup folder exists yet.");
                return;
            }

            e.Mobile.SendMessage("Folders a restore may name:");

            foreach (string name in names)
            {
                e.Mobile.SendMessage("  {0}", name);
            }

            if (BackupStore.HasPendingRestore)
            {
                e.Mobile.SendMessage(
                    "A restore is already queued and runs at the next start.");
            }
        }

        [Usage("RestoreLater <folder>")]
        [Description(
            "Queues a restore for the next start. The world it replaces is " +
            "kept first as kept-before-restore.")]
        private static void RestoreLater_OnCommand(CommandEventArgs e)
        {
            if (e.Length != 1)
            {
                e.Mobile.SendMessage("Format: RestoreLater <folder>");
                e.Mobile.SendMessage("Use RestoreSetup to list the folders.");
                return;
            }

            string queued = BackupStore.Queue(e.GetString(0), out string error);

            if (queued == null)
            {
                e.Mobile.SendMessage(error);
                return;
            }

            e.Mobile.SendMessage(
                "Restore of {0} is queued. Stop the shard; it runs before the " +
                "next world load.",
                queued);
        }
    }
}
