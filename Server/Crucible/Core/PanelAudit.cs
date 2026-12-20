// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

//
// Not Server.Crucible.Core: that namespace name shadows Server.Core in every
// file under Server.Crucible, and the whole host stops compiling.
//
namespace Server.Crucible.Audit
{
    //
    // What the staff panel did, on disk.
    //
    // The content audit (ContentAudit) records a save of a definition. This is
    // the other half: a sign in, a command box line, a config save, a queued
    // restore. None of them wrote a line anywhere that outlives the process,
    // and the shard feed holds five hundred lines in memory only.
    //
    // The summary is built by the caller from named fields and never from the
    // request body. A password cannot reach this file because it is never
    // passed to Record: redacting a body writes the secret to disk first and
    // removes it second.
    //
    public static class PanelAudit
    {
        private const string FileName = "panel-audit.jsonl";

        //
        // One rotated file is kept beside the live one. When the live file
        // reaches this size it is moved to panel-audit.jsonl.1 (replacing the
        // older rotated copy) and a fresh file starts, so the trail stays
        // bounded without a scheduler or a second process.
        //
        public const long MaxBytes = 5 * 1024 * 1024;

        public const int MaxEntries = 500;

        private static readonly object Sync = new object();

        private static readonly JsonSerializerOptions JsonOptions =
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };

        public static string FilePath =>
            Path.Combine(
                global::Server.Core.BaseDirectory ?? ".",
                "Saves",
                "Crucible",
                FileName);

        public static string RotatedFilePath => FilePath + ".1";

        public static void Record(
            string actor,
            string address,
            string method,
            string path,
            string outcome,
            string summary)
        {
            var line = new Dictionary<string, string>
            {
                ["at"] = DateTime.UtcNow.ToString(
                    "yyyy-MM-ddTHH:mm:ssZ",
                    CultureInfo.InvariantCulture),
                ["actor"] = Clean(actor, 64, "-"),
                ["from"] = Clean(address, 64, "-"),
                ["method"] = Clean(method, 8, "-"),
                ["path"] = Clean(path, 200, "/"),
                ["outcome"] = Clean(outcome, 16, "-"),
                ["summary"] = Clean(summary, 300, String.Empty)
            };

            string json = JsonSerializer.Serialize(line);
            string file = FilePath;

            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    RotateIfNeeded(file, MaxBytes);

                    File.AppendAllText(
                        file,
                        json + Environment.NewLine,
                        new UTF8Encoding(false));
                }
            }
            catch (Exception e)
            {
                //
                // A page that could not be audited still answers. The request
                // does not fail because the log did.
                //
                Console.WriteLine(
                    "WARNING: the panel audit line was not written (" +
                    e.Message + ").");
            }
        }

        //
        // The newest rows for the Journal page, across the live file and the
        // one rotated copy. Newest first.
        //
        public static IReadOnlyList<PanelAuditEntry> Recent(int count)
        {
            count = Math.Clamp(count, 1, MaxEntries);

            string file = FilePath;

            lock (Sync)
            {
                return ReadNewest(new[] { file, file + ".1" }, count);
            }
        }

        //
        // Split out so a test can hand it scratch files without a Saves folder.
        // A line that is not valid JSON is skipped rather than failing the
        // whole read: a half-written last line must not hide the rows above it.
        //
        internal static List<PanelAuditEntry> ReadNewest(
            IEnumerable<string> files,
            int count)
        {
            count = Math.Clamp(count, 1, MaxEntries);

            var result = new List<PanelAuditEntry>(count);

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

                    PanelAuditEntry entry;

                    try
                    {
                        entry = JsonSerializer.Deserialize<PanelAuditEntry>(
                            line,
                            JsonOptions);
                    }
                    catch (JsonException)
                    {
                        continue;
                    }

                    if (entry != null)
                    {
                        result.Add(entry);
                    }
                }

                if (result.Count >= count)
                {
                    break;
                }
            }

            return result;
        }

        //
        // Rotation is best effort: if the move is refused the append still runs
        // and the next save tries again. The caller already reports a failed
        // append; rotation is not a reason to lose today's line.
        //
        internal static bool RotateIfNeeded(string file, long maxBytes)
        {
            try
            {
                var info = new FileInfo(file);

                if (!info.Exists || info.Length < maxBytes)
                {
                    return false;
                }

                File.Move(file, file + ".1", true);

                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        //
        // One line per request, never the body: a carriage return would split
        // the JSONL record in two, and a long message would make the file
        // unreadable by eye.
        //
        private static string Clean(string value, int maximum, string empty)
        {
            if (String.IsNullOrEmpty(value))
            {
                return empty;
            }

            string text = value
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Trim();

            if (text.Length > maximum)
            {
                text = text.Substring(0, maximum) + "...";
            }

            return text;
        }
    }

    public sealed class PanelAuditEntry
    {
        public string At { get; set; } = string.Empty;

        public string Actor { get; set; } = "-";

        public string From { get; set; } = "-";

        public string Method { get; set; } = "-";

        public string Path { get; set; } = "/";

        public string Outcome { get; set; } = "-";

        public string Summary { get; set; } = string.Empty;
    }
}
