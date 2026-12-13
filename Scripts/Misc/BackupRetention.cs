using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Server.Misc
{
    //
    // The backup retention rule, on its own so it can be tested without a shard.
    // AutoSave owns the config values and the timer; this class owns the folders.
    //
    // Two rules: a count on the copies, which always applies, and a size on the
    // whole folder, which removes the oldest copies and stops there. No world
    // snapshot is ever removed. The cap is a disk guard, not a retention
    // policy: a single wrong number in AutoSave.cfg must not be able to make
    // the shard keep fewer than three saves. When the copies are gone and the
    // folder is still over, the cap says so and keeps the saves.
    //
    // Every removal is one console line, because a backup that disappears
    // without a word is worse than a full disk.
    //
    internal static class BackupRetention
    {
        //
        // `basePath` is one backup root, such as Backups; `label` is its name for
        // the console line. Both are parameters, not lookups, so a test can run
        // this against a scratch tree.
        //
        internal static void Prune(
            string basePath,
            int maxMB,
            int keepCrashed,
            int keepRecovered,
            string label)
        {
            PruneOldest(Path.Combine(basePath, "Crashed"), keepCrashed, label);
            PruneOldest(Path.Combine(basePath, "Recovered"), keepRecovered, label);

            if (maxMB <= 0)
                return;

            long limit = (long)maxMB * 1024 * 1024;
            long size = TreeSize(basePath);

            if (size <= limit)
                return;

            foreach (string folder in SacrificeOrder(basePath))
            {
                if (size <= limit)
                    break;

                size -= RemoveFolder(folder, RelativePath(basePath, folder, label));
            }

            if (size <= limit)
            {
                Console.WriteLine(
                    $"Backup retention ({label}): {Megabytes(size)} of {maxMB} MB.");
            }
            else
            {
                Console.WriteLine(
                    $"WARNING: backup retention ({label}) is {Megabytes(size)} and cannot " +
                    $"reach {maxMB} MB; only crash and failed-restore copies are removed, " +
                    "so the world snapshots stay.");
            }
        }

        //
        // What may go: a crash copy and a failed-restore copy. The crash copy is
        // a diagnostic aid, the recovered copy is the remains of a restore that
        // already failed, and both are cheap to lose next to the save they were
        // taken from.
        //
        // A world snapshot is never on this list. `Automatic/` holds the three
        // saves and a slot's work in progress, and none of them is a candidate
        // here, however small `AutoSave.BackupMaxMB` is.
        //
        private static List<string> SacrificeOrder(string basePath)
        {
            var order = new List<string>();

            order.AddRange(OldestFirst(Path.Combine(basePath, "Crashed")));
            order.AddRange(OldestFirst(Path.Combine(basePath, "Recovered")));

            return order;
        }

        //
        // A crash copy is named for the clock (M-d-yyyy-HH-mm-ss) and a
        // recovered copy for UTC (yyyyMMddTHHmmssZ), so neither name sorts by
        // date on its own. The folder's write time does, and it is set when the
        // copy is finished.
        //
        private static string[] OldestFirst(string path)
        {
            string[] folders = ListFolders(path);

            Array.Sort(
                folders,
                (a, b) => Directory.GetLastWriteTimeUtc(a).CompareTo(Directory.GetLastWriteTimeUtc(b)));

            return folders;
        }

        private static void PruneOldest(string path, int keep, string label)
        {
            if (keep < 0)
                return;

            string[] folders = OldestFirst(path);

            string kind = Path.GetFileName(path);

            for (int i = 0; i < folders.Length - keep; ++i)
            {
                RemoveFolder(
                    folders[i],
                    label.TrimEnd(Path.DirectorySeparatorChar) +
                    "/" + kind + "/" + Path.GetFileName(folders[i]));
            }
        }

        //
        // Deletes one folder and returns the bytes it freed, so the size rule
        // can count down. The caller passes the name to print: retention runs on
        // a scratch tree in tests, where there is no shard root to measure
        // against.
        //
        internal static long RemoveFolder(string folder, string name)
        {
            long size = TreeSize(folder);

            try
            {
                Directory.Delete(folder, true);

                Console.WriteLine($"Backup retention: removed {name} ({Megabytes(size)}).");

                return size;
            }
            catch (Exception e)
            {
                Console.WriteLine($"WARNING: backup retention could not remove {name}: {e.Message}");
                Diagnostics.ExceptionLogging.LogException(e);

                return 0;
            }
        }

        private static string[] ListFolders(string path)
        {
            if (!Directory.Exists(path))
                return Array.Empty<string>();

            try
            {
                return Directory.GetDirectories(path);
            }
            catch (Exception e)
            {
                Console.WriteLine($"WARNING: backup retention could not list {path}: {e.Message}");
                Diagnostics.ExceptionLogging.LogException(e);

                return Array.Empty<string>();
            }
        }

        //
        // The size is read from file lengths, not from disk usage: it answers
        // "how much would deleting this free", which is what the budget needs.
        // A file that vanishes between the listing and the read is skipped
        // rather than failing the measure.
        //
        private static long TreeSize(string path)
        {
            long total = 0;

            if (!Directory.Exists(path))
                return 0;

            try
            {
                foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        total += new FileInfo(file).Length;
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"WARNING: backup retention could not measure {path}: {e.Message}");
            }

            return total;
        }

        //
        // The printed path, from the folder the rule was given: "Crashed/old"
        // under the label "Backups" reads as "Backups/Crashed/old", which is the
        // path an operator opens.
        //
        private static string RelativePath(string root, string folder, string label)
        {
            string rest = folder.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? folder.Substring(root.Length).TrimStart(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar)
                : folder;

            return label.TrimEnd(Path.DirectorySeparatorChar) + "/" + rest.Replace('\\', '/');
        }

        private static string Megabytes(long bytes)
        {
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }
    }
}
