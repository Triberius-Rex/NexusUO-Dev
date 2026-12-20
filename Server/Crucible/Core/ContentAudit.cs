// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Kestrel;

namespace Server.Crucible
{
    //
    // One line in Saves/Crucible/content-audit.jsonl.
    //
    public sealed class ContentAuditEntry
    {
        public string At { get; set; } = string.Empty;

        public string Kind { get; set; } = string.Empty;

        public string Id { get; set; } = string.Empty;

        public string Action { get; set; } = string.Empty;

        public string Actor { get; set; } = string.Empty;

        public string OldRevision { get; set; } = string.Empty;

        public string NewRevision { get; set; } = string.Empty;

        public string Summary { get; set; } = string.Empty;
    }

    //
    // One kept version of a document, as the history folder names it.
    //
    // The name is the whole record - <utc>-<revision>.json - so the folder is
    // the index and nothing has to be written twice.
    //
    public sealed class ContentVersion
    {
        public string At { get; set; } = string.Empty;

        public string Revision { get; set; } = string.Empty;

        public long Bytes { get; set; }

        //
        // Every time this revision was kept, newest first. A round trip of
        // save, save, restore, restore stores the same bytes twice, so the list
        // shows one row per version and every stamp it was kept at.
        //
        public List<string> Times { get; set; } = new List<string>();
    }

    //
    // The custody layer under the content editors.
    //
    // Every save records who changed which document, from which revision
    // to which revision, and keeps a copy of the previous file. The
    // revision is a hash of the file bytes: it needs no field in the
    // document, so an older editor, a hand edit and a new editor all
    // agree on what "the version I opened" means.
    //
    public static class ContentAudit
    {
        // How many previous versions one document keeps. Twenty-five is
        // enough to recover from a bad afternoon without turning the
        // Saves folder into a second encyclopedia.
        private const int HistoryLimit = 25;

        private static readonly object Sync = new object();

        private static readonly JsonSerializerOptions JsonOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            };

        public static string RootDirectory =>
            Path.Combine(Server.Core.BaseDirectory, "Saves", "Crucible");

        public static string HistoryDirectory =>
            Path.Combine(RootDirectory, "history");

        public static string AuditPath =>
            Path.Combine(RootDirectory, "content-audit.jsonl");

        //
        // The revision token for a file. Empty when there is no file.
        //
        public static string Revision(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return string.Empty;
            }

            try
            {
                using FileStream stream = File.OpenRead(path);
                using SHA256 sha = SHA256.Create();

                byte[] hash = sha.ComputeHash(stream);

                var builder = new StringBuilder(16);

                for (int index = 0; index < 8; index++)
                {
                    builder.Append(hash[index].ToString("x2"));
                }

                return builder.ToString();
            }
            catch (IOException)
            {
                return string.Empty;
            }
            catch (UnauthorizedAccessException)
            {
                return string.Empty;
            }
        }

        //
        // The revision the editor thinks it is replacing. A header keeps
        // the document body untouched; the query form is there for a
        // hand-written request.
        //
        public static string ExpectedRevision(HttpContext context)
        {
            if (context == null)
            {
                return string.Empty;
            }

            string header = context.Request.Headers["X-Content-Revision"]
                .ToString()
                .Trim();

            if (header.Length > 0)
            {
                return header;
            }

            return context.Request.Query["revision"].ToString().Trim();
        }

        public static string Actor(HttpContext context)
        {
            WebSession session = WebSessions.FromRequest(context);

            return session == null || string.IsNullOrEmpty(session.Username)
                ? "unknown"
                : session.Username;
        }

        //
        // True when the editor's token matches the file it is about to
        // replace. A missing token never matches an existing file, so a
        // stale or unaware caller cannot overwrite silently.
        //
        public static bool Matches(
            string path,
            string expected,
            out string current)
        {
            current = Revision(path);

            if (!File.Exists(path))
            {
                return string.IsNullOrEmpty(expected);
            }

            return !string.IsNullOrEmpty(expected) &&
                   string.Equals(
                       expected,
                       current,
                       StringComparison.OrdinalIgnoreCase);
        }

        //
        // Keep the file that is about to be replaced. Called after the
        // document has validated and the revision has matched, so a
        // rejected save does not fill the history folder.
        //
        public static void Snapshot(string kind, string id, string path)
        {
            Snapshot(kind, id, path, HistoryDirectory);
        }

        //
        // The same, with the history root named. The public path always passes
        // HistoryDirectory; the root is a parameter so a test can keep its
        // copies in a scratch folder instead of Saves/.
        //
        internal static void Snapshot(string kind, string id, string path, string historyRoot)
        {
            if (!File.Exists(path))
            {
                return;
            }

            string revision = Revision(path);

            if (revision.Length == 0)
            {
                return;
            }

            lock (Sync)
            {
                string directory = Folder(historyRoot, kind, id);

                Directory.CreateDirectory(directory);

                //
                // A save that keeps the same revision writes the same bytes, so
                // the newest copy already holds exactly this file. A second copy
                // would put two identical rows in the history list. The file name
                // ends with "-<revision>.json", so the name is the check and no
                // copy has to be read.
                //
                if (NewestHoldsRevision(directory, revision))
                {
                    return;
                }

                string stamp = DateTime.UtcNow
                    .ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);

                string target = Path.Combine(
                    directory,
                    stamp + "-" + revision + ".json");

                File.Copy(path, target, true);

                string[] versions = Directory.GetFiles(directory, "*.json");

                if (versions.Length <= HistoryLimit)
                {
                    return;
                }

                Array.Sort(versions, StringComparer.Ordinal);

                for (int index = 0; index < versions.Length - HistoryLimit; index++)
                {
                    try
                    {
                        File.Delete(versions[index]);
                    }
                    catch (IOException)
                    {
                        // A reader holding the file is not a reason to
                        // fail the save that just succeeded.
                    }
                }
            }
        }

        //
        // True when the newest kept copy for this document already holds this
        // revision. The names sort by their UTC stamp first, so the last one in
        // ordinal order is the copy this save would duplicate.
        //
        private static bool NewestHoldsRevision(string directory, string revision)
        {
            string[] versions = Directory.GetFiles(directory, "*.json");

            if (versions.Length == 0)
            {
                return false;
            }

            Array.Sort(versions, StringComparer.Ordinal);

            return versions[versions.Length - 1].EndsWith(
                "-" + revision + ".json",
                StringComparison.OrdinalIgnoreCase);
        }

        public static void Record(
            string kind,
            string id,
            string action,
            string actor,
            string oldRevision,
            string newRevision,
            string summary)
        {
            var entry = new ContentAuditEntry
            {
                At = DateTime.UtcNow.ToString(
                    "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    CultureInfo.InvariantCulture),
                Kind = kind,
                Id = id,
                Action = action,
                Actor = string.IsNullOrEmpty(actor) ? "unknown" : actor,
                OldRevision = oldRevision ?? string.Empty,
                NewRevision = newRevision ?? string.Empty,
                Summary = summary ?? string.Empty
            };

            string line = JsonSerializer.Serialize(entry, JsonOptions);

            lock (Sync)
            {
                Directory.CreateDirectory(RootDirectory);

                RotateIfNeeded(RootDirectory, AuditPath, DateTime.UtcNow);

                File.AppendAllText(
                    AuditPath,
                    line + "\n",
                    new UTF8Encoding(false));
            }
        }

        //
        // The kinds the editors write. Each one is a folder name under
        // history/, so this list is also what keeps a read inside that tree.
        //
        private static readonly string[] Kinds =
        {
            "definition",
            "quest",
            "event",
            "tribe",
            "decoration"
        };

        public static bool IsKind(string kind)
        {
            return Array.IndexOf(Kinds, kind) >= 0;
        }

        //
        // Every version kept for one document, newest first. The folder holds
        // only the copies Snapshot made, so a read needs no index of its own.
        //
        public static List<ContentVersion> History(string kind, string id)
        {
            return History(kind, id, HistoryDirectory);
        }

        //
        // One row per revision, with every time it was kept. The root is a
        // parameter for the same reason Snapshot takes one: a test keeps its
        // copies in a scratch folder.
        //
        internal static List<ContentVersion> History(string kind, string id, string historyRoot)
        {
            var versions = new List<ContentVersion>();

            string folder = Folder(historyRoot, kind, id);

            if (!Directory.Exists(folder))
            {
                return versions;
            }

            var files = new List<string>(Directory.GetFiles(folder, "*.json"));

            // The name starts with the UTC stamp, so ordinal order is time
            // order and the last entry is the newest.
            files.Sort(StringComparer.Ordinal);

            var byRevision =
                new Dictionary<string, ContentVersion>(StringComparer.OrdinalIgnoreCase);

            for (int index = files.Count - 1; index >= 0; index--)
            {
                string name = Path.GetFileNameWithoutExtension(files[index]);
                int dash = name.IndexOf('-');

                if (dash <= 0)
                {
                    continue;
                }

                string stamp = Stamp(name.Substring(0, dash));
                string revision = name.Substring(dash + 1);

                if (byRevision.TryGetValue(revision, out ContentVersion kept))
                {
                    kept.Times.Add(stamp);
                    continue;
                }

                var version = new ContentVersion
                {
                    At = stamp,
                    Revision = revision,
                    Bytes = new FileInfo(files[index]).Length,
                    Times = new List<string> { stamp }
                };

                byRevision.Add(revision, version);
                versions.Add(version);
            }

            return versions;
        }

        //
        // The bytes of one kept version, or null. The revision has to be one
        // the folder already holds: the name is matched, not built from the
        // argument, so nothing a caller sends can leave the folder.
        //
        public static string ReadVersion(string kind, string id, string revision)
        {
            if (string.IsNullOrEmpty(revision) || revision.Length > 64)
            {
                return null;
            }

            string folder = Folder(kind, id);

            if (!Directory.Exists(folder))
            {
                return null;
            }

            string suffix = "-" + revision;

            foreach (string file in Directory.GetFiles(folder, "*.json"))
            {
                if (Path.GetFileNameWithoutExtension(file)
                    .EndsWith(suffix, StringComparison.Ordinal))
                {
                    return File.ReadAllText(file);
                }
            }

            return null;
        }

        private static string Folder(string kind, string id)
        {
            return Folder(HistoryDirectory, kind, id);
        }

        private static string Folder(string root, string kind, string id)
        {
            return Path.Combine(root, Safe(kind), Safe(id));
        }

        private static string Stamp(string stamp)
        {
            return DateTime.TryParseExact(
                    stamp,
                    "yyyyMMdd'T'HHmmssfff'Z'",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out DateTime parsed)
                ? parsed.ToString(
                    "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    CultureInfo.InvariantCulture)
                : string.Empty;
        }

        //
        // The current file is one month; when the month turns, the file is
        // renamed to content-audit-YYYY-MM.jsonl and a new one starts, so no
        // single file grows without bound and every month stays readable with
        // a text editor.
        //
        internal static string RotateIfNeeded(
            string directory,
            string path,
            DateTime now)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            DateTime last = File.GetLastWriteTimeUtc(path);

            if (last.Year == now.Year && last.Month == now.Month)
            {
                return null;
            }

            string month = last.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            string target = Path.Combine(directory, "content-audit-" + month + ".jsonl");

            var suffix = 2;

            while (File.Exists(target))
            {
                target = Path.Combine(
                    directory,
                    "content-audit-" + month + "-" + suffix + ".jsonl");

                suffix++;
            }

            try
            {
                File.Move(path, target);
            }
            catch (IOException)
            {
                // A reader holding the file is not a reason to fail the save
                // that just happened; the next save tries again.

                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }

            return target;
        }

        //
        // The lock ContentAudit itself takes. AutoSave.Backup holds it around the
        // copy out and the copy back of Saves/Crucible: a save that appends
        // between the two would be overwritten by the copy and never reach the
        // log. The section is two tree copies, so the wait is short.
        //
        public static void WithLock(Action action)
        {
            if (action == null)
            {
                return;
            }

            lock (Sync)
            {
                action();
            }
        }

        //
        // The live file first, then the rotated months newest first, ordered by
        // last write time rather than by name. One month can hold more than one
        // file - a backup that put Crucible back can recreate the live file after
        // its month was already archived - and "content-audit-2026-11-2" sorts
        // before "content-audit-2026-11" by name, which would read the newer
        // duplicate as the older one.
        //
        internal static List<string> NewestFirst(string directory, string livePath)
        {
            var files = new List<string>();

            if (File.Exists(livePath))
            {
                files.Add(livePath);
            }

            if (!Directory.Exists(directory))
            {
                return files;
            }

            var rotated = new List<string>(
                Directory.GetFiles(directory, "content-audit-*.jsonl"));

            rotated.Sort(
                (a, b) =>
                {
                    int byTime = File.GetLastWriteTimeUtc(b)
                        .CompareTo(File.GetLastWriteTimeUtc(a));

                    return byTime != 0
                        ? byTime
                        : string.Compare(
                            Path.GetFileName(b),
                            Path.GetFileName(a),
                            StringComparison.Ordinal);
                });

            files.AddRange(rotated);

            return files;
        }

        //
        // Newest first, across the live file and the rotated months. One month
        // is read whole because reading a file backwards is not possible; the
        // rotation is what keeps that file bounded.
        //
        public static IReadOnlyList<ContentAuditEntry> Recent(int count)
        {
            count = Math.Clamp(count, 1, 500);

            lock (Sync)
            {
                return ReadNewest(NewestFirst(RootDirectory, AuditPath), count);
            }
        }

        //
        // The read behind Recent, split out so a test can hand it two files
        // without a live Saves folder.
        //
        internal static List<ContentAuditEntry> ReadNewest(
            IEnumerable<string> files,
            int count)
        {
            count = Math.Clamp(count, 1, 500);

            var result = new List<ContentAuditEntry>(count);

            foreach (string path in files)
            {
                string[] lines;

                try
                {
                    lines = File.ReadAllLines(path);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }

                for (int index = lines.Length - 1;
                     index >= 0 && result.Count < count;
                     index--)
                {
                    string line = lines[index];

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    ContentAuditEntry entry;

                    try
                    {
                        entry = JsonSerializer.Deserialize<ContentAuditEntry>(
                            line,
                            JsonOptions);
                    }
                    catch (JsonException)
                    {
                        continue;
                    }

                    if (entry == null)
                    {
                        continue;
                    }

                    result.Add(entry);
                }

                if (result.Count >= count)
                {
                    break;
                }
            }

            return result;
        }

        private static string Safe(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "unknown";
            }

            var builder = new StringBuilder(value.Length);

            foreach (char character in value)
            {
                builder.Append(
                    char.IsLetterOrDigit(character) ||
                    character == '-' ||
                    character == '_'
                        ? character
                        : '_');
            }

            return builder.ToString();
        }
    }
}
