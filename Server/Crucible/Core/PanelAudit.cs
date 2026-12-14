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

        private static readonly object Sync = new object();

        public static string FilePath =>
            Path.Combine(
                global::Server.Core.BaseDirectory ?? ".",
                "Saves",
                "Crucible",
                FileName);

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
}
