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
                string directory = Path.Combine(
                    HistoryDirectory,
                    Safe(kind),
                    Safe(id));

                Directory.CreateDirectory(directory);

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

                File.AppendAllText(
                    AuditPath,
                    line + "\n",
                    new UTF8Encoding(false));
            }
        }

        //
        // Newest first. The file is one line per save, so reading the
        // tail is cheap enough for the journal page; if the log ever
        // grows into the hundreds of thousands it should be rotated by
        // month instead of read whole.
        //
        public static IReadOnlyList<ContentAuditEntry> Recent(int count)
        {
            count = Math.Clamp(count, 1, 500);

            var entries = new Queue<ContentAuditEntry>(count);

            lock (Sync)
            {
                if (!File.Exists(AuditPath))
                {
                    return Array.Empty<ContentAuditEntry>();
                }

                foreach (string line in File.ReadLines(AuditPath))
                {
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

                    entries.Enqueue(entry);

                    if (entries.Count > count)
                    {
                        entries.Dequeue();
                    }
                }
            }

            var result = new List<ContentAuditEntry>(entries);

            result.Reverse();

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
