using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace Server
{
    //
    // Backups that are kept on purpose, and a restore that runs at the next
    // start.
    //
    // AutoSave rotates three world slots, so the snapshot a person wants is
    // often gone after three saves. A kept copy lives in Backups/Kept/, outside
    // every rotation, and no retention rule touches it.
    //
    // A restore cannot run while the shard holds the world open, so it is a
    // request file read at start, before World.Load. The world it replaces is
    // kept first as kept-before-restore-<time>, which is the undo for a restore
    // that turns out to be the wrong one.
    //
    public static class BackupStore
    {
        public const string KeptFolderName = "Kept";

        private const string RequestName = "restore-request.json";

        private static readonly object Sync = new object();

        private static readonly JsonSerializerOptions Options =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                WriteIndented = true
            };

        private static string Root =>
            Path.Combine(Core.BaseDirectory ?? ".", "Backups");

        public static string KeptRoot => Path.Combine(Root, KeptFolderName);

        public static string RequestPath => Path.Combine(Root, RequestName);

        public static bool HasPendingRestore => File.Exists(RequestPath);

        //
        // The kept folders, newest first. The order is the folder's write time,
        // not the name: the name starts with the reason, so two reasons do not
        // sort together by time.
        //
        public static string[] Kept()
        {
            if (!Directory.Exists(KeptRoot))
            {
                return Array.Empty<string>();
            }

            try
            {
                return Directory.GetDirectories(KeptRoot)
                    .OrderByDescending(Directory.GetLastWriteTimeUtc)
                    .Select(Path.GetFileName)
                    .ToArray();
            }
            catch (Exception e)
            {
                Console.WriteLine(
                    "WARNING: the kept backups could not be listed (" +
                    e.Message + ").");

                return Array.Empty<string>();
            }
        }

        //
        // What a restore may name: any kept folder, or one of the three world
        // slots. The names are matched against the folders that exist, so a
        // request cannot walk out of Backups/ with .. or a drive letter.
        //
        public static string[] Restorable()
        {
            var names = new List<string>();

            names.AddRange(Kept());

            names.Add("Automatic/Most Recent");
            names.Add("Automatic/Second Backup");
            names.Add("Automatic/Third Backup");

            return names.Where(name => Resolve(name) != null).ToArray();
        }

        //
        // Copies the live world, Encyclopedia/ and Data/ into
        // Backups/Kept/kept-<reason>-<utc>/. Returns the folder name, or null
        // when the copy could not be made.
        //
        public static string Keep(string reason)
        {
            string name =
                "kept-" + Slug(reason) + "-" +
                DateTime.UtcNow.ToString(
                    "yyyyMMddTHHmmssZ",
                    CultureInfo.InvariantCulture);

            lock (Sync)
            {
                string destination = Path.Combine(KeptRoot, name);

                for (int copy = 2; Directory.Exists(destination); ++copy)
                {
                    destination = Path.Combine(KeptRoot, name + "-" + copy);
                }

                try
                {
                    Directory.CreateDirectory(destination);
                }
                catch (Exception e)
                {
                    Console.WriteLine(
                        "WARNING: the kept backup could not be created (" +
                        e.Message + ").");

                    return null;
                }

                string baseDirectory = Core.BaseDirectory ?? ".";

                int missed = 0;

                missed += CopyContents(
                    Path.Combine(baseDirectory, "Saves"),
                    destination);

                missed += CopyTree(
                    Path.Combine(baseDirectory, "Encyclopedia"),
                    Path.Combine(destination, "Encyclopedia"));

                missed += CopyTree(
                    Path.Combine(baseDirectory, "Data"),
                    Path.Combine(destination, "Data"));

                string folder = Path.GetFileName(destination);

                if (missed > 0)
                {
                    Console.WriteLine(
                        "[Backup] Kept " + folder +
                        " with " + missed + " file(s) missed.");
                }
                else
                {
                    Console.WriteLine("[Backup] Kept " + folder + ".");
                }

                return folder;
            }
        }

        //
        // Writes the request. Returns the folder it names, or null with a
        // reason, because a mistyped name must not become a restore of
        // whatever happened to be first.
        //
        public static string Queue(string folder, out string error)
        {
            error = null;

            string name = Normalize(folder);

            if (name == null)
            {
                error = "Name a kept folder, or one of Automatic/Most Recent, " +
                        "Automatic/Second Backup and Automatic/Third Backup.";

                return null;
            }

            //
            // Store the name the operator typed, not the resolved path. A
            // request holds "kept-x", while Normalize returns the resolved
            // "Kept/kept-x"; RunPending calls Resolve on the stored name, and
            // it accepts only the bare kept name or Automatic/<slot>.
            //
            string requestName = folder.Replace('\\', '/').Trim().Trim('/');

            lock (Sync)
            {
                Directory.CreateDirectory(Root);

                var request = new RestoreRequest
                {
                    Folder = requestName,
                    At = DateTime.UtcNow.ToString(
                        "yyyy-MM-ddTHH:mm:ssZ",
                        CultureInfo.InvariantCulture)
                };

                try
                {
                    File.WriteAllText(
                        RequestPath,
                        JsonSerializer.Serialize(request, Options));
                }
                catch (Exception e)
                {
                    error = "The request could not be written: " + e.Message;

                    return null;
                }
            }

            return name;
        }

        //
        // Runs at start, before the world is read. Returns whether a restore
        // happened. The request is removed only once the copy succeeded, so a
        // failed restore is retried on the next start rather than silently
        // forgotten.
        //
        public static bool RunPending()
        {
            string requestPath = RequestPath;

            if (!File.Exists(requestPath))
            {
                return false;
            }

            RestoreRequest request = ReadRequest(requestPath);

            if (request == null || String.IsNullOrEmpty(request.Folder))
            {
                Console.WriteLine(
                    "WARNING: " + requestPath + " is not a restore request; " +
                    "it was ignored and left in place.");

                return false;
            }

            string source = Resolve(request.Folder);

            if (source == null)
            {
                Console.WriteLine(
                    "WARNING: the restore request names " + request.Folder +
                    ", which is not a backup folder. It was ignored and left " +
                    "in place.");

                return false;
            }

            //
            // The undo comes first. A restore that cannot keep the world it is
            // about to replace does not run at all.
            //
            string kept = Keep("before-restore");

            if (kept == null)
            {
                Console.WriteLine(
                    "WARNING: the restore did not run: the world in use could " +
                    "not be kept first.");

                return false;
            }

            string baseDirectory = Core.BaseDirectory ?? ".";
            string saves = Path.Combine(baseDirectory, "Saves");

            if (!ReplaceWorld(saves, source))
            {
                Console.WriteLine(
                    "WARNING: the restore did not run: Saves/ could not be " +
                    "replaced. The world in use is " +
                    Path.Combine(KeptRoot, kept) + ".");

                return false;
            }

            int contentMissed = 0;

            contentMissed += CopyTree(
                Path.Combine(source, "Encyclopedia"),
                Path.Combine(baseDirectory, "Encyclopedia"));

            contentMissed += CopyTree(
                Path.Combine(source, "Data"),
                Path.Combine(baseDirectory, "Data"));

            if (contentMissed > 0)
            {
                Console.WriteLine(
                    "WARNING: the restore missed " + contentMissed +
                    " content file(s); the request is kept for the next start.");

                return false;
            }

            try
            {
                File.Delete(requestPath);
            }
            catch (Exception e)
            {
                Console.WriteLine(
                    "WARNING: the restore request could not be removed (" +
                    e.Message + "); it runs again at the next start.");
            }

            Console.WriteLine(
                "[Restore] " + request.Folder + " is now the world. The world " +
                "it replaced is Backups/" + KeptFolderName + "/" + kept + ".");

            return true;
        }

        //
        // Copies the backup into Saves-Restore-<utc> first, then swaps the two
        // folders. A rename can be refused at random on this machine (see
        // content-backups.md), so a refused swap falls back to a copy, and a
        // failed copy rolls Saves/ back. The old tree is kept aside as
        // Saves-Replaced-<utc> until the swap has succeeded, then removed.
        //
        private static bool ReplaceWorld(string saves, string source)
        {
            string baseDirectory = Core.BaseDirectory ?? ".";
            string stamp = DateTime.UtcNow.ToString(
                "yyyyMMddTHHmmssZ",
                CultureInfo.InvariantCulture);

            string staging = Path.Combine(baseDirectory, "Saves-Restore-" + stamp);
            string replaced = Path.Combine(baseDirectory, "Saves-Replaced-" + stamp);

            DeleteTree(staging);

            int missed = CopyWorldContents(source, staging);

            if (missed > 0)
            {
                Console.WriteLine(
                    "WARNING: the restore missed " + missed +
                    " file(s) out of " + source +
                    "; Saves/ was not changed and the request is kept for the next start.");

                DeleteTree(staging);

                return false;
            }

            if (!Directory.Exists(Path.Combine(staging, "Accounts")) &&
                !Directory.Exists(Path.Combine(staging, "Mobiles")))
            {
                Console.WriteLine(
                    "WARNING: the restore source " + source +
                    " has no Accounts or Mobiles folder; Saves/ was not changed.");

                DeleteTree(staging);

                return false;
            }

            bool moved = false;

            if (Directory.Exists(saves))
            {
                if (TryMoveDirectory(saves, replaced, 6))
                {
                    moved = true;
                }
                else if (!TryDeleteDirectory(saves, 6))
                {
                    Console.WriteLine(
                        "WARNING: Saves/ could not be moved aside or cleared for the restore; the request is kept for the next start.");

                    DeleteTree(staging);

                    return false;
                }
            }

            if (TryMoveDirectory(staging, saves, 6))
            {
                if (moved)
                {
                    DeleteTree(replaced);
                }

                return true;
            }

            int copyMissed = CopyWorldContents(staging, saves);

            if (copyMissed == 0)
            {
                DeleteTree(staging);

                if (moved)
                {
                    DeleteTree(replaced);
                }

                return true;
            }

            Console.WriteLine(
                "WARNING: the restore missed " + copyMissed +
                " file(s) while putting the backup in place; the request is kept for the next start.");

            if (moved)
            {
                DeleteTree(saves);

                if (!TryMoveDirectory(replaced, saves, 6))
                {
                    Console.WriteLine(
                        "WARNING: the previous Saves/ could not be put back; it is kept at " +
                        replaced + ".");
                }
            }

            DeleteTree(staging);

            return false;
        }

        private static bool TryMoveDirectory(string source, string destination, int attempts)
        {
            for (int attempt = 1; ; ++attempt)
            {
                try
                {
                    Directory.Move(source, destination);
                    return true;
                }
                catch (Exception e) when (
                    attempt < attempts &&
                    (e is IOException || e is UnauthorizedAccessException))
                {
                    Thread.Sleep(150);
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        private static bool TryDeleteDirectory(string path, int attempts)
        {
            for (int attempt = 1; ; ++attempt)
            {
                try
                {
                    if (Directory.Exists(path))
                    {
                        Directory.Delete(path, true);
                    }

                    return true;
                }
                catch (Exception e) when (
                    attempt < attempts &&
                    (e is IOException || e is UnauthorizedAccessException))
                {
                    Thread.Sleep(150);
                }
                catch (Exception e)
                {
                    Console.WriteLine(
                        "WARNING: " + path + " could not be deleted (" + e.Message + ").");

                    return false;
                }
            }
        }

        private static void DeleteTree(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            if (!TryDeleteDirectory(path, 4))
            {
                Console.WriteLine(
                    "WARNING: the leftover restore folder " + path +
                    " could not be deleted; remove it by hand.");
            }
        }

        private static RestoreRequest ReadRequest(string path)
        {
            try
            {
                return JsonSerializer.Deserialize<RestoreRequest>(
                    File.ReadAllText(path),
                    Options);
            }
            catch (Exception e)
            {
                Console.WriteLine(
                    "WARNING: the restore request could not be read (" +
                    e.Message + ").");

                return null;
            }
        }

        //
        // Resolves a name to a folder under Backups/, or null. Both the kept
        // names and the three slot names are checked against what exists, so a
        // request can never name a folder outside Backups.
        //
        private static string Normalize(string folder)
        {
            if (String.IsNullOrEmpty(folder))
            {
                return null;
            }

            string name = folder.Replace('\\', '/').Trim().Trim('/');

            if (name.Length == 0 || name.Contains("..") || name.Contains(':'))
            {
                return null;
            }

            string[] kept = Kept();

            if (kept.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return KeptFolderName + "/" + name;
            }

            if (String.Equals(name, "Most Recent", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "Second Backup", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "Third Backup", StringComparison.OrdinalIgnoreCase))
            {
                return "Automatic/" + name;
            }

            if (name.StartsWith("Automatic/", StringComparison.OrdinalIgnoreCase))
            {
                string slot = name.Substring("Automatic/".Length);

                if (String.Equals(slot, "Most Recent", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(slot, "Second Backup", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(slot, "Third Backup", StringComparison.OrdinalIgnoreCase))
                {
                    return "Automatic/" + slot;
                }
            }

            return null;
        }

        private static string Resolve(string folder)
        {
            string name = Normalize(folder);

            if (name == null)
            {
                return null;
            }

            try
            {
                string root = Path.GetFullPath(Root);
                string full = Path.GetFullPath(
                    Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));

                if (!full.StartsWith(
                        root + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                return Directory.Exists(full) ? full : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        //
        // A reason becomes part of a folder name, so it is cut down to letters,
        // digits and dashes. "before-restore" is the one this class writes.
        //
        private static string Slug(string reason)
        {
            if (String.IsNullOrEmpty(reason))
            {
                return "manual";
            }

            var text = new System.Text.StringBuilder();

            foreach (char c in reason.Trim().ToLowerInvariant())
            {
                if (Char.IsLetterOrDigit(c))
                {
                    text.Append(c);
                }
                else if (c == '-' || c == '_' || c == ' ')
                {
                    text.Append('-');
                }

                if (text.Length >= 40)
                {
                    break;
                }
            }

            return text.Length == 0 ? "manual" : text.ToString().Trim('-');
        }

        //
        // A kept folder holds the contents of Saves/ plus Encyclopedia/ and
        // Data/ beside them. Restoring Saves/ must take only the world: the
        // two content trees are copied back to the shard root by RunPending,
        // and copying them into Saves/ as well would add stray
        // Saves/Encyclopedia and Saves/Data folders to the world.
        //
        private static int CopyWorldContents(string source, string destination)
        {
            if (!Directory.Exists(source))
            {
                return 0;
            }

            int missed = 0;

            try
            {
                Directory.CreateDirectory(destination);

                foreach (string folder in Directory.GetDirectories(source))
                {
                    string name = Path.GetFileName(folder);

                    if (String.Equals(name, "Encyclopedia", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "Data", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    missed += CopyTree(folder, Path.Combine(destination, name));
                }

                foreach (string file in Directory.GetFiles(source))
                {
                    missed += CopyFile(file, Path.Combine(destination, Path.GetFileName(file)));
                }
            }
            catch (Exception e)
            {
                Console.WriteLine(
                    "WARNING: " + source + " could not be copied (" +
                    e.Message + ").");

                return missed + 1;
            }

            return missed;
        }

        private static int CopyContents(string source, string destination)
        {
            if (!Directory.Exists(source))
            {
                return 0;
            }

            int missed = 0;

            try
            {
                Directory.CreateDirectory(destination);

                foreach (string folder in Directory.GetDirectories(source))
                {
                    missed += CopyTree(
                        folder,
                        Path.Combine(destination, Path.GetFileName(folder)));
                }

                foreach (string file in Directory.GetFiles(source))
                {
                    missed += CopyFile(file, Path.Combine(destination, Path.GetFileName(file)));
                }
            }
            catch (Exception e)
            {
                Console.WriteLine(
                    "WARNING: " + source + " could not be copied (" +
                    e.Message + ").");

                return missed + 1;
            }

            return missed;
        }

        private static int CopyTree(string source, string destination)
        {
            if (!Directory.Exists(source))
            {
                return 0;
            }

            int missed = 0;

            try
            {
                Directory.CreateDirectory(destination);

                foreach (string folder in Directory.GetDirectories(source))
                {
                    missed += CopyTree(
                        folder,
                        Path.Combine(destination, Path.GetFileName(folder)));
                }

                foreach (string file in Directory.GetFiles(source))
                {
                    missed += CopyFile(file, Path.Combine(destination, Path.GetFileName(file)));
                }
            }
            catch (Exception e)
            {
                Console.WriteLine(
                    "WARNING: " + source + " could not be copied (" +
                    e.Message + ").");

                return missed + 1;
            }

            return missed;
        }

        //
        // Four attempts 150 ms apart, like AutoSave.CopyFile: a file open for
        // a moment (the audit append, a scanner) made a whole restore fail
        // over a millisecond.
        //
        private static int CopyFile(string source, string destination)
        {
            const int attempts = 4;

            for (int attempt = 1; ; ++attempt)
            {
                try
                {
                    File.Copy(source, destination, true);

                    return 0;
                }
                catch (Exception e) when (
                    attempt < attempts &&
                    (e is IOException || e is UnauthorizedAccessException))
                {
                    Thread.Sleep(150);
                }
                catch (Exception)
                {
                    return 1;
                }
            }
        }

        private sealed class RestoreRequest
        {
            public string Folder { get; set; }

            public string At { get; set; }
        }
    }
}
