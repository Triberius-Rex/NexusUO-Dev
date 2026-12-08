using Server.Commands;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Server.Misc
{
    public static class AutoSave
    {
        private static readonly string[] m_Backups =
        {
            "Third Backup",
            "Second Backup",
            "Most Recent"
        };

        //
        // How the audit trail is named in the console. Path.Combine so the
        // separator matches every other path in these warnings instead of the
        // forward slash a literal "Saves/Crucible" would print on Windows.
        //
        private static readonly string Trail = Path.Combine("Saves", "Crucible");

        private static readonly TimeSpan m_Delay;
        private static readonly TimeSpan m_Warning;

        private static readonly Timer m_Timer;

        public static bool SavesEnabled { get; set; }

        static AutoSave()
        {
            SavesEnabled = Config.Get("AutoSave.Enabled", true);

            m_Delay = Config.Get("AutoSave.Frequency", TimeSpan.FromMinutes(5.0));
            m_Warning = Config.Get("AutoSave.WarningTime", TimeSpan.Zero);

            m_Timer = Timer.DelayCall(m_Delay - m_Warning, m_Delay, Tick);
            m_Timer.Stop();
        }

        public static void Initialize()
        {
            m_Timer.Start();

            CommandSystem.Register("SetSaves", AccessLevel.Administrator, SetSaves_OnCommand);
        }

        [Usage("SetSaves <true | false>")]
        [Description("Enables or disables automatic shard saving.")]
        public static void SetSaves_OnCommand(CommandEventArgs e)
        {
            if (e.Length == 1)
            {
                SavesEnabled = e.GetBoolean(0);

                e.Mobile.SendMessage("Saves have been {0}.", SavesEnabled ? "enabled" : "disabled");
            }
            else
                e.Mobile.SendMessage("Format: SetSaves <true | false>");
        }

        public static void Save(bool saveLegacyBackup = false)
        {
            if (AutoRestart.Restarting || CreateWorld.WorldCreating)
                return;

            //
            // Wait before the backup, not after. Backup moves Saves/ into the
            // rotation, and a threaded save that is still flushing keeps
            // handles open inside that tree - which is exactly the
            // "Access to the path '...\\Saves' is denied" failure. Nothing
            // between here and World.Save() starts a write, so one wait still
            // covers the save that follows.
            //
            World.WaitForWriteCompletion();

            RunBackup("Backups");

            if (saveLegacyBackup)
            {
                World.Save(true, new BackupStrategy());
                RunBackup("DailyBackups");
            }

            bool saveSuccessful = World.Save(true, new ThreadedSaveStrategy());

            if (!saveSuccessful)
            {
                RunBackup("FailedSaves");
                World.Save(true, new BackupStrategy());
            }
        }

        private static void RunBackup(string folder)
        {
            try
            {
                if (!Backup(folder))
                    Console.WriteLine($"WARNING: Automatic backup FAILED to {folder}");
            }
            catch (Exception e)
            {
                Console.WriteLine("WARNING: Automatic backup FAILED to folder {0}:\n{1}", folder, e);
                Diagnostics.ExceptionLogging.LogException(e);
            }
        }

        private static void Tick()
        {
            if (!SavesEnabled || AutoRestart.Restarting || CreateWorld.WorldCreating)
                return;

            if (m_Warning == TimeSpan.Zero)
                Save();
            else
            {
                int s = (int)m_Warning.TotalSeconds;
                int m = s / 60;
                s %= 60;

                if (m > 0 && s > 0)
                    World.Broadcast(0x35, false, "The world will save in {0} minute{1} and {2} second{3}.", m, m != 1 ? "s" : "", s, s != 1 ? "s" : "");
                else if (m > 0)
                    World.Broadcast(0x35, false, "The world will save in {0} minute{1}.", m, m != 1 ? "s" : "");
                else
                    World.Broadcast(0x35, false, "The world will save in {0} second{1}.", s, s != 1 ? "s" : "");

                Timer.DelayCall(m_Warning, () => Save());
            }
        }

        private static bool Backup(string rootFolder)
        {
            if (m_Backups.Length == 0)
                return false;

            string root = Path.Combine(Core.BaseDirectory, $"{rootFolder}/Automatic");

            if (!Directory.Exists(root))
                Directory.CreateDirectory(root);

            string tempRoot = Path.Combine(Core.BaseDirectory, $"{rootFolder}/Temp");
            string heldCrucible = Path.Combine(tempRoot, "Crucible");

            if (Directory.Exists(tempRoot))
            {
                //
                // A held copy only outlives its own run when the copy back
                // failed, so finding one here means the trail could not be
                // restored last time. Move it somewhere durable before Temp/ is
                // cleared: deleting it would destroy the only remaining copy at
                // the moment it is needed for recovery.
                //
                if (Directory.Exists(heldCrucible))
                    Preserve(heldCrucible, rootFolder, "Crucible");

                Directory.Delete(tempRoot, true);
            }

            string mostRecent = Path.Combine(root, m_Backups[m_Backups.Length - 1]);
            string saves = Path.Combine(Core.BaseDirectory, "Saves");
            string crucible = Path.Combine(saves, "Crucible");
            string pending = Path.Combine(root, "Saves-Pending");

            //
            // A pending folder means the previous run moved Saves/ aside but
            // could not promote it into the rotation, so nothing was rotated
            // and the slot is free. Put it back before anything else; if the
            // slot is occupied, keep the copy under Recovered/ rather than
            // letting this run collide with it.
            //
            if (Directory.Exists(pending))
            {
                if (Directory.Exists(mostRecent))
                    Preserve(pending, rootFolder, "Saves");
                else
                    MoveWithRetry(pending, mostRecent, 6);
            }

            //
            // Move Saves/ aside *before* the rotation. The rotation shifts and
            // deletes the oldest folder, so rotating first meant every refused
            // move still cost a backup: on 2026-12-08 three failed attempts
            // left a single folder. A refused move now aborts here with every
            // existing backup untouched.
            //
            if (Directory.Exists(saves))
                MoveWithRetry(saves, pending, 6);

            //
            // The Crucible audit trail and its version history travel with
            // Saves/, but they are not world state: World.Save does not write
            // them back once the move above has taken them, so the live trail
            // has to be put back or the log restarts after every backup.
            //
            // The copy is held from the moved tree and copied back after the
            // promotion, which keeps it continuous on disk while the backup
            // keeps the log as it stood at that save. Holding it before the
            // move would leave a stale copy behind whenever the move was
            // refused.
            //
            bool holdCrucible = Directory.Exists(Path.Combine(pending, "Crucible"));

            if (holdCrucible)
            {
                try
                {
                    CopyTree(Path.Combine(pending, "Crucible"), heldCrucible);
                }
                catch (Exception e)
                {
                    holdCrucible = false;

                    Console.WriteLine($"WARNING: could not hold {Trail} for the backup: {e.Message}");
                    Diagnostics.ExceptionLogging.LogException(e);
                }
            }

            //
            // Put the trail back before the rotation, not after it. The rotation
            // can throw (it moves folders around the same tree), and restoring
            // afterwards meant a failed rotation also left the live log missing
            // until the next run.
            //
            if (holdCrucible)
            {
                try
                {
                    CopyTree(heldCrucible, crucible);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"WARNING: {Trail} was not restored after the backup: {e.Message}");
                    Diagnostics.ExceptionLogging.LogException(e);
                }
            }

            string[] existing = Directory.GetDirectories(root);

            bool anySuccess = existing.Length == 0;

            for (int i = 0; i < m_Backups.Length; ++i)
            {
                DirectoryInfo dir = Match(existing, m_Backups[i]);

                if (dir == null)
                {
                    continue;
                }

                if (i > 0)
                {
                    try
                    {
                        dir.MoveTo(Path.Combine(root, m_Backups[i - 1]));

                        anySuccess = true;
                    }
                    catch (Exception e) { Diagnostics.ExceptionLogging.LogException(e); }
                }
                else
                {
                    //
                    // Rename the oldest out of the rotation before deleting it,
                    // so a half-finished delete never leaves a folder that still
                    // looks like a backup. The name is unique because Temp/ is no
                    // longer free at this point - the trail is held inside it -
                    // and moving onto Temp/ itself threw "Cannot create ...
                    // because a file or directory with the same name already
                    // exists".
                    //
                    string discard = Path.Combine(
                        tempRoot,
                        $"Oldest-{DateTime.UtcNow:yyyyMMddTHHmmssfff}Z");

                    try
                    {
                        Directory.CreateDirectory(tempRoot);
                        dir.MoveTo(discard);
                    }
                    catch (Exception e) { Diagnostics.ExceptionLogging.LogException(e); }

                    try
                    {
                        if (Directory.Exists(discard))
                            Directory.Delete(discard, true);
                    }
                    catch (Exception e) { Diagnostics.ExceptionLogging.LogException(e); }
                }
            }

            if (Directory.Exists(pending))
                MoveWithRetry(pending, mostRecent, 6);

            if (holdCrucible)
            {
                //
                // Cleaning up is not part of restoring it (that happens above,
                // before the rotation). Sharing one try meant a held copy that
                // could not be deleted - a scanner or watcher holding one of its
                // files - was reported as "not restored" while the live tree was
                // already complete.
                //
                try
                {
                    if (Directory.Exists(heldCrucible))
                        Directory.Delete(heldCrucible, true);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"WARNING: the held copy of {Trail} could not be cleaned up: {e.Message}");
                    Diagnostics.ExceptionLogging.LogException(e);
                }
            }

            if (Directory.Exists(mostRecent))
                CopyContent(mostRecent);

            return anySuccess;
        }

        //
        // The content documents live outside Saves/, so a world backup that
        // only moves Saves/ is a backup of the world as it is, not of the
        // world as it was made. They are copied into the same "Most Recent"
        // folder, which means the existing rotation carries them with the save
        // they belong to: three backups, three matching content snapshots.
        //
        // Content is small next to a world save, and copying it whole avoids
        // the only alternative worth considering - deciding which files
        // changed - which would need a hash store and would still have to walk
        // every file to decide. Config/ is deliberately not copied: a config
        // change is an operator action, and the file is in source control
        // where a rollback is visible.
        //
        private static void CopyContent(string target)
        {
            //
            // Data/ is copied beside Encyclopedia/ because the authored
            // documents resolve against it: Regions.xml names the places a
            // season is scoped to and the tribes live there, so a backup of
            // the definitions without it would restore documents that no
            // longer resolve.
            //
            CopyFolder("Encyclopedia", target);
            CopyFolder("Data", target);
        }

        private static void CopyFolder(string name, string target)
        {
            string source = Path.Combine(Core.BaseDirectory, name);

            if (!Directory.Exists(source))
                return;

            string destination = Path.Combine(target, name);

            string[] files;

            try
            {
                files = Directory.GetFiles(source, "*", SearchOption.AllDirectories);
            }
            catch (Exception e)
            {
                Console.WriteLine($"WARNING: content backup could not read {name}: {e.Message}");
                Diagnostics.ExceptionLogging.LogException(e);
                return;
            }

            int failed = 0;

            foreach (string file in files)
            {
                string relative = file.Substring(source.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                if (relative.Length == 0)
                    continue;

                string copy = Path.Combine(destination, relative);

                try
                {
                    string folder = Path.GetDirectoryName(copy);

                    if (!string.IsNullOrEmpty(folder))
                        Directory.CreateDirectory(folder);

                    File.Copy(file, copy, true);
                }
                catch (Exception e)
                {
                    failed++;
                    Diagnostics.ExceptionLogging.LogException(e);
                }
            }

            if (failed > 0)
                Console.WriteLine($"WARNING: content backup missed {failed} of {files.Length} file(s) in {target}");
        }

        //
        // Directory.Move throws IOException or UnauthorizedAccessException when
        // another process holds a handle anywhere under the tree - an editor's
        // file watcher, an on-access scanner, a sync client - which surfaces as
        // "Access to the path '...\\Saves' is denied." Those handles are held
        // for milliseconds, so a short retry turns a skipped backup into a
        // delayed one. The last attempt is left to throw: the caller logs the
        // failure and Saves/ stays where it is, which is the safe outcome.
        //
        private static void MoveWithRetry(string source, string destination, int attempts)
        {
            for (int attempt = 1; ; ++attempt)
            {
                try
                {
                    Directory.Move(source, destination);
                    return;
                }
                catch (Exception e) when (
                    attempt < attempts &&
                    (e is IOException || e is UnauthorizedAccessException))
                {
                    Thread.Sleep(300);
                }
            }
        }

        //
        // A held copy of Saves/Crucible is deleted after a successful restore,
        // so one still sitting in Temp/ means the copy back threw. Keep it under
        // <rootFolder>/Recovered/ with a UTC stamp instead of letting the next
        // backup's Temp cleanup take it: the audit trail is the record of what
        // changed, and the live tree no longer has it.
        //
        private static void Preserve(string source, string rootFolder, string label)
        {
            try
            {
                string recovered = Path.Combine(
                    Core.BaseDirectory,
                    rootFolder,
                    "Recovered",
                    $"{label}-{DateTime.UtcNow:yyyyMMddTHHmmssZ}");

                Directory.CreateDirectory(Path.GetDirectoryName(recovered));
                Directory.Move(source, recovered);

                Console.WriteLine(
                    $"WARNING: {label} could not be restored; the copy is kept at {recovered}");
            }
            catch (Exception e)
            {
                Console.WriteLine($"WARNING: could not preserve the {label} copy: {e.Message}");
                Diagnostics.ExceptionLogging.LogException(e);
            }
        }

        //
        // CopyTree copies one directory onto another. It is the same walk
        // CopyFolder does, but between two arbitrary paths instead of a named
        // shard-root tree, so Backup can hold a folder aside and put it back.
        // The caller owns the failure handling: one exception aborts the copy.
        //
        private static void CopyTree(string source, string destination)
        {
            Directory.CreateDirectory(destination);

            char[] trim =
            {
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar
            };

            foreach (string directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(
                    Path.Combine(destination, directory.Substring(source.Length).TrimStart(trim)));
            }

            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                CopyFile(
                    file,
                    Path.Combine(destination, file.Substring(source.Length).TrimStart(trim)));
            }
        }

        //
        // A single file inside the trail can be open for a moment - the audit
        // append, a scanner, a watcher - and File.Copy then throws. Retrying the
        // one file keeps a whole tree copy from failing over a millisecond.
        //
        private static void CopyFile(string source, string destination, int attempts = 4)
        {
            for (int attempt = 1; ; ++attempt)
            {
                try
                {
                    File.Copy(source, destination, true);
                    return;
                }
                catch (Exception e) when (
                    attempt < attempts &&
                    (e is IOException || e is UnauthorizedAccessException))
                {
                    Thread.Sleep(150);
                }
            }
        }

        private static DirectoryInfo Match(IReadOnlyList<string> paths, string match)
        {
            for (int i = 0; i < paths.Count; ++i)
            {
                DirectoryInfo info = new DirectoryInfo(paths[i]);

                if (info.Name.StartsWith(match))
                    return info;
            }

            return null;
        }
    }
}
