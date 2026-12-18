using Server.Commands;
using Server.Crucible;
using System;
using System.Collections.Generic;
using System.Globalization;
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
        // A second history is a second copy of the same three worlds. A
        // failed-save copy is a fallback, not history, so it keeps one slot
        // and replaces it. Three kept worlds stay three kept worlds.
        //
        private static readonly string[] m_SingleBackup = { "Most Recent" };

        //
        // Folders under Saves/ that are not world state. The backup moves the
        // whole Saves/ tree aside and World.Save writes none of these back, so
        // each one is held from the moved tree and copied back, or it is gone
        // from the live shard at every save. The Crucible trail restarted its
        // log that way, and the event state did worse: after one save
        // Saves/Events was empty, so held prizes and an unfinished run were
        // lost on the next restart. Wanda placement state is the same: the
        // scene items stay in the world, but Saves/Wanda/placements.json was
        // lost on the first save, so the page showed the scene as not placed
        // and Remove could not find its items.
        //
        private static readonly string[] HeldFolders = { "Crucible", "Events", "Wanda" };

        //
        // How many dated content folders are kept. The fifth week's save
        // deletes the oldest, so the window rolls instead of growing.
        //
        //
        // How many daily definition snapshots are kept in DailyBackups/. A
        // snapshot is Encyclopedia/ plus Data/, about 2.5 MB here, so a month
        // costs about 75 MB and outlives the three world snapshots by weeks.
        //
        public const int DefaultContentDaysKept = 30;

        //
        // How much one backup folder may hold, in whole megabytes, and how
        // many crash copies and failed-restore copies are kept. The rotation
        // keeps three world snapshots whatever the budget allows, so the
        // budget can only remove the oldest snapshots, never the newest.
        //
        // A snapshot is 63 to 73 MB here, so the three of them are over
        // 200 MB before anything else. Backups/Crashed gained a 55 MB copy on
        // every crash and Backups/Recovered a copy on every failed restore,
        // and nothing ever removed either one: those two are what grew without
        // end, and the count below is the part that always applies.
        //
        public const int DefaultBackupMaxMB = 1024;

        private static readonly int m_BackupMaxMB;
        private static readonly int m_KeepCrashed;
        private static readonly int m_KeepRecovered;
        private static readonly int m_ContentDaysKept;

        //
        // Whether a save takes a snapshot at all, and how close together two
        // snapshots may be. A snapshot is a full copy of the world, so its
        // cost grows with the world while its value is the same whether it is
        // taken every save or once an hour. A demo that wipes the world every
        // hour needs none of them; a large shard wants few, not many.
        //
        // Zero means "every save", which is the behaviour before these keys.
        //
        private static readonly bool m_BackupsEnabled;
        private static readonly TimeSpan m_BackupFrequency;

        private static DateTime m_LastBackup = DateTime.MinValue;

        private static readonly TimeSpan m_Delay;
        private static readonly TimeSpan m_Warning;

        private static readonly Timer m_Timer;

        public static bool SavesEnabled { get; set; }

        static AutoSave()
        {
            SavesEnabled = Config.Get("AutoSave.Enabled", true);

            m_Delay = Config.Get("AutoSave.Frequency", TimeSpan.FromMinutes(5.0));
            m_Warning = Config.Get("AutoSave.WarningTime", TimeSpan.Zero);

            m_BackupMaxMB = Config.Get("AutoSave.BackupMaxMB", DefaultBackupMaxMB);
            m_KeepCrashed = Config.Get("AutoSave.KeepCrashedCopies", 3);
            m_KeepRecovered = Config.Get("AutoSave.KeepRecoveredCopies", 3);
            m_ContentDaysKept = Config.Get("AutoSave.ContentDaysKept", DefaultContentDaysKept);

            m_BackupsEnabled = Config.Get("AutoSave.BackupsEnabled", true);
            m_BackupFrequency = Config.Get("AutoSave.BackupFrequency", TimeSpan.Zero);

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

        //
        // Returns false when no save reached the disk: the world was in a state
        // that refuses saving, or the save failed. A stop path reads this through
        // TrySave, which reports the failure and lets the caller stay up.
        //
        public static bool Save()
        {
            if (AutoRestart.Restarting || CreateWorld.WorldCreating)
                return false;

            //
            // Wait before the backup, not after. Backup moves Saves/ into the
            // rotation, and a threaded save that is still flushing keeps
            // handles open inside that tree - which is exactly the
            // "Access to the path '...\\Saves' is denied" failure. Nothing
            // between here and World.Save() starts a write, so one wait still
            // covers the save that follows.
            //
            World.WaitForWriteCompletion();

            //
            // The snapshot is the expensive part of a save: it copies the whole
            // world. Whether it runs is therefore a schedule decision, not a
            // save decision, and both keys below default to the old behaviour
            // (a snapshot on every save).
            //
            if (ShouldBackup() && RunBackup("Backups", m_Backups))
                m_LastBackup = DateTime.UtcNow;

            //
            // The definitions change by hand, a few times a week, and a world
            // snapshot is gone after three saves. DailyBackups is that second
            // scale: one dated copy of Encyclopedia/ and Data/ per day, kept
            // for a month, so a bad document found next week is still here.
            // It holds no world, because a world restore comes from the three
            // snapshots in Backups/.
            //
            if (m_BackupsEnabled)
                CopyDailyContent();

            bool saveSuccessful = World.Save(true, new ThreadedSaveStrategy());

            if (!saveSuccessful)
            {
                RunBackup("FailedSaves", m_SingleBackup);
                saveSuccessful = World.Save(true, new BackupStrategy());
            }

            return saveSuccessful;
        }

        //
        // The save a stop path runs before it ends the process: save, report a
        // failure or a throw once, and let the caller stop only on true. The
        // console's "shutdown"/"restart" and a shutdown.request file share it,
        // so no save means no stop there. AutoRestart still stops regardless -
        // see the gaps in Documentation/Engineering/shutdown-request.md.
        //
        public static bool TrySave()
        {
            //
            // The states Save refuses are not failures: nothing was attempted,
            // so the failed-save warning would name a copy that is not there.
            //
            if (CreateWorld.WorldCreating)
            {
                Console.WriteLine(
                    "WARNING: the world is still being created; nothing was saved " +
                    "and the shard stays up.");

                return false;
            }

            if (AutoRestart.Restarting)
            {
                Console.WriteLine(
                    "WARNING: a restart is already in progress; nothing was saved again.");

                return false;
            }

            try
            {
                if (Save())
                {
                    return true;
                }

                Console.WriteLine(
                    "WARNING: the world save failed; the shard stays up. " +
                    $"The last good copy is under Backups{Path.DirectorySeparatorChar}" +
                    $"Automatic{Path.DirectorySeparatorChar}Most Recent.");
            }
            catch (Exception e)
            {
                Console.WriteLine(
                    $"WARNING: the world save threw ({e.Message}); the shard stays up.");

                Diagnostics.ExceptionLogging.LogException(e);
            }

            return false;
        }

        //
        // The result says whether a snapshot was promoted, so the caller can
        // leave the clock where it was after a failure and try again on the
        // next save instead of waiting out the whole interval.
        //
        private static bool RunBackup(string folder, string[] slots)
        {
            try
            {
                if (!Backup(folder, slots))
                {
                    Console.WriteLine($"WARNING: Automatic backup FAILED to {folder}");

                    return false;
                }

                return true;
            }
            catch (Exception e)
            {
                Console.WriteLine("WARNING: Automatic backup FAILED to folder {0}:\n{1}", folder, e);
                Diagnostics.ExceptionLogging.LogException(e);

                return false;
            }
        }

        //
        // True when this save takes a snapshot. BackupsEnabled=False skips the
        // rotation entirely and the save still writes Saves/; a demo that
        // throws the world away does not need a copy of it. BackupFrequency
        // spaces the copies out: with one hour set, a shard that saves every
        // fifteen minutes copies four times less often and the three kept
        // snapshots cover three hours instead of forty-five minutes.
        //
        private static bool ShouldBackup()
        {
            if (!m_BackupsEnabled)
                return false;

            if (m_BackupFrequency <= TimeSpan.Zero)
                return true;

            return m_LastBackup == DateTime.MinValue ||
                   DateTime.UtcNow - m_LastBackup >= m_BackupFrequency;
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

        private static bool Backup(string rootFolder, string[] slots)
        {
            if (slots.Length == 0)
                return false;

            string root = Path.Combine(Core.BaseDirectory, $"{rootFolder}/Automatic");

            if (!Directory.Exists(root))
                Directory.CreateDirectory(root);

            string tempRoot = Path.Combine(Core.BaseDirectory, $"{rootFolder}/Temp");

            if (Directory.Exists(tempRoot))
            {
                //
                // A held copy only outlives its own run when the copy back
                // failed, so finding one here means that folder could not be
                // restored last time. Move it somewhere durable before Temp/ is
                // cleared: deleting it would destroy the only remaining copy at
                // the moment it is needed for recovery.
                //
                foreach (string name in HeldFolders)
                {
                    string heldCopy = Path.Combine(tempRoot, name);

                    if (Directory.Exists(heldCopy))
                        Preserve(heldCopy, rootFolder, name);
                }

                Directory.Delete(tempRoot, true);
            }

            string mostRecent = Path.Combine(root, slots[slots.Length - 1]);
            string saves = Path.Combine(Core.BaseDirectory, "Saves");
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
                    MoveOrCopyTree(pending, mostRecent);
            }

            //
            // Move Saves/ aside *before* the rotation. The rotation shifts and
            // deletes the oldest folder, so rotating first meant every refused
            // move still cost a backup: on 2026-12-08 three failed attempts
            // left a single folder. The move happens here, before anything has
            // rotated, so a run that cannot produce a snapshot leaves every
            // existing backup untouched.
            //
            // A move is refused outright while anything holds a handle
            // anywhere under the tree - a sync client, a scanner, an open
            // editor, or a handle the shard itself is holding - and on
            // 2026-12-08 the running shard held Saves/Crucible, so the move
            // was denied every fifteen minutes and no backup was taken at all.
            // The backup only needs a snapshot, not exclusive access, so a
            // refused move falls back to moving the children one at a time,
            // and copies only a child that refuses as well: the rotation, the
            // promotion and the retention are unchanged, and Saves/ simply
            // stays live for the world save to overwrite.
            //
            var movedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (Directory.Exists(saves))
            {
                try
                {
                    MoveWithRetry(saves, pending, 6);

                    foreach (string name in HeldFolders)
                    {
                        if (Directory.Exists(Path.Combine(pending, name)))
                            movedFolders.Add(name);
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    //
                    // One plain line, not ExceptionLogging. That helper always
                    // prints a red "Caught Exception:" block, and anyone
                    // reading the console reads that as a failed backup even
                    // though the copy below is the backup. A refusal that the
                    // copy does not survive rethrows into RunBackup, which
                    // still reports it the loud way.
                    //
                    Console.WriteLine(
                        $"WARNING: Saves could not be moved aside ({e.Message}); moving its contents instead.");

                    //
                    // A pending folder that is still here means the recovery
                    // step above could not put the previous run back. Moving
                    // into it would blend two saves in one folder, so this run
                    // gives up instead.
                    //
                    if (Directory.Exists(pending))
                        throw;

                    //
                    // The container can be refused while everything inside it
                    // is free, which is what this machine does: Directory.Move
                    // of Saves/ is denied in a millisecond with no process
                    // holding it, while all 20 children rename fine one at a
                    // time. Moving the children costs milliseconds and leaves
                    // the same snapshot in Saves-Pending, so the 63 MB tree is
                    // never copied for a refusal on the container alone. A child
                    // that refuses as well is copied on its own, and the live
                    // copy of it stays where it is.
                    //
                    List<string> movedChildren = new List<string>();

                    try
                    {
                        Directory.CreateDirectory(pending);

                        foreach (string child in Directory.GetFileSystemEntries(saves))
                        {
                            string name = Path.GetFileName(child);
                            string target = Path.Combine(pending, name);

                            try
                            {
                                if (Directory.Exists(child))
                                    MoveWithRetry(child, target, 6);
                                else
                                    MoveFileWithRetry(child, target, 6);

                                movedChildren.Add(name);

                                if (IsHeldFolder(name))
                                    movedFolders.Add(name);
                            }
                            catch (Exception childError) when (
                                childError is IOException || childError is UnauthorizedAccessException)
                            {
                                Console.WriteLine(
                                    $"WARNING: {name} could not be moved aside ({childError.Message}); copying it instead.");

                                if (Directory.Exists(child))
                                    CopyTree(child, target);
                                else
                                    CopyFile(child, target);
                            }
                        }
                    }
                    catch
                    {
                        //
                        // Put back what already moved, so Saves/ is whole again,
                        // and drop the partial snapshot: a folder holding some
                        // of the save would be promoted as though it were all of
                        // it. Nothing is deleted that Saves/ does not have.
                        //
                        for (int i = 0; i < movedChildren.Count; ++i)
                        {
                            string name = movedChildren[i];

                            try
                            {
                                MoveWithRetry(
                                    Path.Combine(pending, name),
                                    Path.Combine(saves, name),
                                    6);
                            }
                            catch (Exception restore)
                            {
                                Diagnostics.ExceptionLogging.LogException(restore);
                            }
                        }

                        try
                        {
                            if (Directory.Exists(pending))
                                Directory.Delete(pending, true);
                        }
                        catch (Exception cleanup)
                        {
                            Diagnostics.ExceptionLogging.LogException(cleanup);
                        }

                        throw;
                    }
                }
            }

            //
            // The Crucible audit trail, its version history and the event state
            // travel with Saves/, but they are not world state: World.Save does
            // not write them back once the move above has taken them, so each
            // live copy has to be put back or it is gone after every backup. The
            // audit trail restarted; the event state lost its held prizes and its
            // unfinished runs, which the next restart then paid out from an empty
            // record.
            //
            // The copy is held from the moved tree and copied back after the
            // promotion, which keeps it continuous on disk while the backup
            // keeps it as it stood at that save. Holding it before the move
            // would leave a stale copy behind whenever the move was refused.
            //
            // A copied backup needs no hold: the move never took the live copy,
            // so copying it back would overwrite whatever the shard wrote while
            // the copy was running.
            //
            var restoredFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string name in HeldFolders)
            {
                if (!movedFolders.Contains(name) ||
                    !Directory.Exists(Path.Combine(pending, name)))
                {
                    continue;
                }

                bool held = HoldAndRestoreTrail(
                    Path.Combine(pending, name),
                    Path.Combine(tempRoot, name),
                    Path.Combine(saves, name),
                    Path.Combine("Saves", name),
                    out bool whole);

                if (held && whole)
                    restoredFolders.Add(name);
            }

            string[] existing = Directory.GetDirectories(root);

            bool anySuccess = existing.Length == 0;

            for (int i = 0; i < slots.Length; ++i)
            {
                DirectoryInfo dir = Match(existing, slots[i]);

                if (dir == null)
                {
                    continue;
                }

                if (i > 0)
                {
                    try
                    {
                        dir.MoveTo(Path.Combine(root, slots[i - 1]));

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

            RemoveStaleSlots(root, slots);

            if (Directory.Exists(pending))
                MoveOrCopyTree(pending, mostRecent);

            foreach (string name in restoredFolders)
            {
                //
                // Cleaning up is not part of restoring it (that happens above,
                // before the rotation). Sharing one try meant a held copy that
                // could not be deleted - a scanner or watcher holding one of its
                // files - was reported as "not restored" while the live tree was
                // already complete.
                //
                // The delete only runs when the copy back succeeded. A failed
                // restore keeps the held copy in Temp/, which the next run moves
                // to Recovered/ instead of deleting it with the rest of Temp/.
                //
                string heldCopy = Path.Combine(tempRoot, name);

                try
                {
                    if (Directory.Exists(heldCopy))
                        Directory.Delete(heldCopy, true);
                }
                catch (Exception e)
                {
                    Console.WriteLine(
                        $"WARNING: the held copy of {Path.Combine("Saves", name)} could not be cleaned up: {e.Message}");

                    Diagnostics.ExceptionLogging.LogException(e);
                }
            }

            if (Directory.Exists(mostRecent))
                CopyContent(mostRecent);

            PruneBackups(rootFolder);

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

        //
        // One dated copy of the authored content per day, kept in a rolling
        // window. The name is today's date, so the first save after midnight
        // writes DailyBackups/<yyyy-MM-dd>/ and every later save that day finds
        // the folder and does nothing: a restart-heavy day still leaves one.
        // It is a definition snapshot only - Encyclopedia/ and Data/ - because
        // a world restore comes from Backups/, and a crashed shard is restored
        // from there once it is stopped.
        //
        private static void CopyDailyContent()
        {
            string root = Path.Combine(Core.BaseDirectory, "DailyBackups");
            string target = Path.Combine(root, DateTime.Now.ToString("yyyy-MM-dd"));

            if (Directory.Exists(target))
                return;

            string staging = target + ".partial";

            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);

                Directory.CreateDirectory(staging);

                CopyFolder("Encyclopedia", staging);
                CopyFolder("Data", staging);

                //
                // Rename last, so a half-written folder never wears the day's
                // name and never blocks the next attempt.
                //
                Directory.Move(staging, target);
            }
            catch (Exception e)
            {
                Console.WriteLine($"WARNING: the daily content copy failed: {e.Message}");
                Diagnostics.ExceptionLogging.LogException(e);
                return;
            }

            PruneDailyContent(root);
        }

        //
        // Delete the oldest dated folders until ContentDaysKept are left. A
        // name that is not yyyy-MM-dd is not ours and is never touched, and the
        // sort is ordinal because the name sorts by date as it stands.
        //
        private static void PruneDailyContent(string root)
        {
            string[] folders;

            try
            {
                folders = Directory.GetDirectories(root);
            }
            catch (Exception e)
            {
                Console.WriteLine($"WARNING: the daily content folders could not be listed: {e.Message}");
                Diagnostics.ExceptionLogging.LogException(e);
                return;
            }

            var dated = new List<string>();

            foreach (string folder in folders)
            {
                if (DateTime.TryParseExact(
                        Path.GetFileName(folder),
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out _))
                {
                    dated.Add(folder);
                }
            }

            dated.Sort(StringComparer.Ordinal);

            while (dated.Count > m_ContentDaysKept)
            {
                string oldest = dated[0];
                dated.RemoveAt(0);

                try
                {
                    Directory.Delete(oldest, true);

                    Console.WriteLine($"Daily content backup: removed {Path.GetFileName(oldest)}.");
                }
                catch (Exception e)
                {
                    Console.WriteLine($"WARNING: the daily content backup {Path.GetFileName(oldest)} could not be removed: {e.Message}");
                    Diagnostics.ExceptionLogging.LogException(e);
                }
            }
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
        // The four loose files inside Saves/ (PacketThrottles.bin and its
        // neighbours) need File.Move, not Directory.Move, and they meet the same
        // brief handles, so they get the same short retry.
        //
        private static void MoveFileWithRetry(string source, string destination, int attempts)
        {
            for (int attempt = 1; ; ++attempt)
            {
                try
                {
                    File.Move(source, destination);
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
        // Promotion renames a folder that was filled moments earlier, and a
        // scanner can hold a freshly written folder for seconds: on 2026-12-08
        // the per-child move filled Saves-Pending and the rename into
        // "Most Recent" was denied, which left the rotation without its newest
        // slot and the save without a backup at all. Twenty attempts - six
        // seconds - then a copy, so a snapshot that was written is always
        // promoted. The copy runs only when the rename keeps failing.
        //
        private static void MoveOrCopyTree(string source, string destination)
        {
            try
            {
                MoveWithRetry(source, destination, 20);
                return;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Console.WriteLine(
                    $"WARNING: {Path.GetFileName(source)} could not be renamed to {Path.GetFileName(destination)} ({e.Message}); copying it instead.");

                CopyTree(source, destination);

                try
                {
                    Directory.Delete(source, true);
                }
                catch (Exception cleanup)
                {
                    Diagnostics.ExceptionLogging.LogException(cleanup);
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
        //
        // Hold the trail and put it straight back, under the audit log's own
        // lock. A save that appends between the copy out and the copy back would
        // be overwritten by the copy and never reach the log, so the two copies
        // are one critical section, shared with ContentAudit.Record. The section
        // is two tree copies of a few megabytes, so the wait is short.
        //
        // Returns false when the hold itself failed, which means there is nothing
        // held to put back; trailRestored reports whether the live copy is whole
        // again.
        //
        private static bool HoldAndRestoreTrail(
            string source,
            string held,
            string live,
            string label,
            out bool restored)
        {
            bool heldOk = false;
            bool restoredOk = false;

            ContentAudit.WithLock(
                () =>
                {
                    try
                    {
                        CopyTree(source, held);

                        heldOk = true;
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine($"WARNING: could not hold {label} for the backup: {e.Message}");
                        Diagnostics.ExceptionLogging.LogException(e);

                        return;
                    }

                    //
                    // Put the trail back before the rotation, not after it. The
                    // rotation can throw (it moves folders around the same tree),
                    // and restoring afterwards left the live log missing until
                    // the next run.
                    //
                    try
                    {
                        CopyTree(held, live);

                        restoredOk = true;
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine($"WARNING: {label} was not restored after the backup: {e.Message}");
                        Diagnostics.ExceptionLogging.LogException(e);
                    }
                });

            restored = restoredOk;

            return heldOk;
        }

        //
        // True for a Saves/ child that the backup holds and puts back. The child
        // loop compares names, and Windows does not, so the comparison is made
        // here instead of with ==.
        //
        private static bool IsHeldFolder(string name)
        {
            foreach (string held in HeldFolders)
            {
                if (string.Equals(held, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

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
        // The rotation keeps three world snapshots, which is bounded but not
        // small: at 63 to 73 MB a snapshot the set alone is over 200 MB.
        // Beside it, Backups/Crashed wrote a copy on every crash and
        // Backups/Recovered one on every failed restore, and nothing removed
        // either. A demo shard that restarts every hour would write another
        // one of those for the smallest fault and never clean it up.
        //
        // Two rules here: a count on the copies, which always applies, and a
        // size on the whole folder, which removes the oldest copies and stops
        // there. No world snapshot is ever removed, so the three saves stay on
        // disk whatever the cap says. Every removal is one console line,
        // because a backup that disappears without a word is worse than a full
        // disk.
        //
        private static void PruneBackups(string rootFolder)
        {
            BackupRetention.Prune(
                Path.Combine(Core.BaseDirectory, rootFolder),
                m_BackupMaxMB,
                m_KeepCrashed,
                m_KeepRecovered,
                rootFolder);
        }

        //
        // A slot that is no longer in the list is a copy this change stopped
        // making: `DailyBackups` used to hold three worlds and now holds one.
        // Without this, the two old folders would sit there for ever, which is
        // the duplication this rule exists to remove. `Saves-Pending` is a
        // slot's work in progress, not a stale name, so it is left alone.
        //
        private static void RemoveStaleSlots(string root, string[] slots)
        {
            string[] folders;

            try
            {
                folders = Directory.GetDirectories(root);
            }
            catch (Exception e)
            {
                Console.WriteLine($"WARNING: backup retention could not list {root}: {e.Message}");
                Diagnostics.ExceptionLogging.LogException(e);

                return;
            }

            foreach (string folder in folders)
            {
                string name = Path.GetFileName(folder);

                if (string.Equals(name, "Saves-Pending", StringComparison.OrdinalIgnoreCase))
                    continue;

                bool known = false;

                foreach (string slot in slots)
                {
                    if (string.Equals(name, slot, StringComparison.OrdinalIgnoreCase))
                    {
                        known = true;
                        break;
                    }
                }

                if (!known)
                    BackupRetention.RemoveFolder(folder, RelativePath(folder));
            }
        }

        private static string RelativePath(string folder)
        {
            string root = Core.BaseDirectory;

            return folder.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? folder.Substring(root.Length).TrimStart(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar)
                : folder;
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
