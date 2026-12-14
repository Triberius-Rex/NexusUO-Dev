using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Server
{
    //
    // One key of one .cfg file, as the Owner-only config page sees it.
    //
    public sealed class ConfigValue
    {
        // The name as it is written in the file, without the '@'.
        public string Key { get; set; }

        // <Scope>.<Key>: the name a Config.Get call asks for.
        public string FullKey { get; set; }

        public string Value { get; set; }

        public bool UseDefault { get; set; }

        // The comment block above the key, joined into one line.
        public string Help { get; set; }

        public int Line { get; set; }

        public bool Editable { get; set; }

        // Why a key or a file is set by hand.
        public string Reason { get; set; }
    }

    //
    // One .cfg file. A locked file carries its reason and a count and no
    // values, so a password in Kestrel.cfg never leaves the shard.
    //
    public sealed class ConfigDocument
    {
        public string Path { get; set; }

        public string Scope { get; set; }

        public bool Editable { get; set; }

        public string Reason { get; set; }

        public int Count { get; set; }

        public List<ConfigValue> Values { get; } = new List<ConfigValue>();
    }

    //
    // The read and write side of the Owner-only config page.
    //
    // Config.Save() is not the write path here. SaveFile rebuilds a file from
    // Config._Entries, re-wraps each description at 100 columns and drops
    // every comment that is not attached to an entry, so one save from a page
    // would reformat all 34 files. This editor changes one value on one line
    // and leaves every other byte, comment and blank line as it found it.
    //
    public static class ConfigEditor
    {
        public const int MaxValueLength = 512;

        private static readonly object _Lock = new object();

        private static readonly string _Root =
            Path.Combine(Core.BaseDirectory, "Config");

        //
        // Three files are set by hand. A wrong value in one of them stops the
        // shard or the panel from starting, and the operator then needs a file
        // edit to undo it. The reasons are the ones in
        // Documentation/Engineering/config.md.
        //
        private static readonly Dictionary<string, string> LockedFiles =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                {
                    "DataPath.cfg",
                    "Set by hand: it names the client data folder the world loads from."
                },
                {
                    "AutoRestart.cfg",
                    "Set by hand: a wrong hour or minute throws at start up, and a zero gap with the timer on restarts on every boot."
                },
                {
                    "Kestrel.cfg",
                    "Set by hand: a wrong certificate, password or port can leave the panel unreachable."
                }
            };

        //
        // Seven keys outside those files. Both lists add up to the seventeen
        // keys the page does not offer.
        //
        private static readonly Dictionary<string, string> LockedKeys =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                {
                    "Server.Port",
                    "Set by hand: the game port every client and router rule names."
                },
                {
                    "Accounts.ProtectPasswords",
                    "Set by hand: a mode the stored hashes cannot satisfy refuses every sign in."
                },
                {
                    "AutoSave.Frequency",
                    "Set by hand: a zero frequency with no warning turns the save timer into a per-pass job."
                },
                {
                    "Client.AllowRegular",
                    "Set by hand: all four client switches off refuse every game client."
                },
                {
                    "Client.AllowUOTD",
                    "Set by hand: all four client switches off refuse every game client."
                },
                {
                    "Client.AllowGod",
                    "Set by hand: all four client switches off refuse every game client."
                },
                {
                    "Client.AllowEC",
                    "Set by hand: all four client switches off refuse every game client."
                }
            };

        public static List<ConfigDocument> Read()
        {
            var documents = new List<ConfigDocument>();

            if (!Directory.Exists(_Root))
            {
                return documents;
            }

            string[] files;

            try
            {
                files = Directory.GetFiles(_Root, "*.cfg", SearchOption.AllDirectories);
            }
            catch (IOException)
            {
                return documents;
            }
            catch (UnauthorizedAccessException)
            {
                return documents;
            }

            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
                string relative = ToRelative(file);

                if (relative == null)
                {
                    continue;
                }

                ConfigDocument document = Parse(file, relative);

                if (document != null)
                {
                    documents.Add(document);
                }
            }

            return documents;
        }

        public static ConfigDocument Find(string relative)
        {
            if (String.IsNullOrEmpty(relative))
            {
                return null;
            }

            string wanted = relative.Replace('\\', '/').TrimStart('/');

            return Read().FirstOrDefault(
                document => String.Equals(
                    document.Path,
                    wanted,
                    StringComparison.OrdinalIgnoreCase));
        }

        //
        // Changes one value on one line. A copy of the file goes to
        // Config/Backups first, and the write is a replace, so a crash in the
        // middle leaves the old file in place.
        //
        public static bool TryWrite(
            string relative,
            string key,
            string value,
            bool useDefault,
            out string error)
        {
            error = null;

            if (String.IsNullOrWhiteSpace(relative) ||
                String.IsNullOrWhiteSpace(key))
            {
                error = "A file and a key are needed.";

                return false;
            }

            value = (value ?? String.Empty).Trim();

            if (value.Length > MaxValueLength)
            {
                error =
                    "The value is longer than " + MaxValueLength + " characters.";

                return false;
            }

            if (value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0)
            {
                error = "A value cannot hold a line break.";

                return false;
            }

            string wanted = relative.Replace('\\', '/').TrimStart('/');

            if (wanted.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                error = "Unknown config file.";

                return false;
            }

            string fileName = wanted.Substring(wanted.LastIndexOf('/') + 1);

            string fileReason;

            if (LockedFiles.TryGetValue(fileName, out fileReason))
            {
                error = fileReason;

                return false;
            }

            string file = Path.Combine(
                _Root,
                wanted.Replace('/', Path.DirectorySeparatorChar));

            if (!File.Exists(file))
            {
                error = "Unknown config file.";

                return false;
            }

            string fullKey = ScopeOf(wanted) + "." + key;
            string keyReason;

            if (LockedKeys.TryGetValue(fullKey, out keyReason))
            {
                error = keyReason;

                return false;
            }

            lock (_Lock)
            {
                string text;

                try
                {
                    text = File.ReadAllText(file);
                }
                catch (IOException ex)
                {
                    error = "The file could not be read: " + ex.Message;

                    return false;
                }

                string[] lines = text.Split('\n');
                bool found = false;

                for (int index = 0; index < lines.Length && !found; index++)
                {
                    string raw = lines[index];
                    string body = raw.TrimEnd('\r');

                    int equals = body.IndexOf('=');

                    if (equals < 0)
                    {
                        continue;
                    }

                    string name = body.Substring(0, equals).Trim();
                    bool hadDefault =
                        name.StartsWith("@", StringComparison.Ordinal);

                    if (hadDefault)
                    {
                        name = name.Substring(1).Trim();
                    }

                    if (!String.Equals(
                            name,
                            key,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    int indent = 0;

                    while (indent < raw.Length &&
                           (raw[indent] == ' ' || raw[indent] == '\t'))
                    {
                        indent++;
                    }

                    //
                    // Everything up to and including the '=' stays, the value
                    // is replaced, and the line ending is kept. Only the '@'
                    // before the key is added or removed. Tracking.cfg writes
                    // its keys as "Key = Value", so the spaces after the '='
                    // are kept too.
                    //
                    string after = raw.Substring(equals + 1);
                    int lead = 0;

                    while (lead < after.Length &&
                           (after[lead] == ' ' || after[lead] == '\t'))
                    {
                        lead++;
                    }

                    string rebuilt =
                        raw.Substring(0, equals + 1) +
                        after.Substring(0, lead) +
                        value +
                        (raw.EndsWith("\r", StringComparison.Ordinal) ? "\r" : "");

                    if (useDefault && !hadDefault)
                    {
                        rebuilt = rebuilt.Insert(indent, "@");
                    }
                    else if (!useDefault && hadDefault)
                    {
                        rebuilt = rebuilt.Remove(indent, 1);
                    }

                    lines[index] = rebuilt;
                    found = true;
                }

                if (!found)
                {
                    error =
                        "That key is not in " + wanted +
                        "; reload the page and try again.";

                    return false;
                }

                try
                {
                    Backup(file, wanted);

                    string temp = file + ".tmp";

                    File.WriteAllText(temp, String.Join("\n", lines));
                    File.Move(temp, file, true);
                }
                catch (IOException ex)
                {
                    error = "The file could not be written: " + ex.Message;

                    return false;
                }
                catch (UnauthorizedAccessException ex)
                {
                    error = "The file could not be written: " + ex.Message;

                    return false;
                }
            }

            return true;
        }

        private static void Backup(string file, string relative)
        {
            string folder = Path.Combine(_Root, "Backups");

            Directory.CreateDirectory(folder);

            string stamp = DateTime.UtcNow.ToString(
                "yyyyMMdd-HHmmss",
                CultureInfo.InvariantCulture);

            string name = relative.Replace('/', '_') + "." + stamp + ".bak";

            File.Copy(file, Path.Combine(folder, name), true);
        }

        private static ConfigDocument Parse(string file, string relative)
        {
            string text;

            try
            {
                text = File.ReadAllText(file);
            }
            catch (IOException)
            {
                return null;
            }

            string fileName = relative.Substring(relative.LastIndexOf('/') + 1);
            string reason;

            bool locked = LockedFiles.TryGetValue(fileName, out reason);

            var document = new ConfigDocument
            {
                Path = relative,
                Scope = ScopeOf(relative),
                Editable = !locked,
                Reason = reason
            };

            string[] lines = text.Split('\n');
            var help = new List<string>();

            foreach (string raw in lines)
            {
                string body = raw.TrimEnd('\r');
                string trimmed = body.Trim();

                if (trimmed.Length == 0)
                {
                    help.Clear();

                    continue;
                }

                if (trimmed[0] == '#' || trimmed[0] == ';')
                {
                    help.Add(trimmed.TrimStart('#', ';').Trim());

                    continue;
                }

                int equals = body.IndexOf('=');

                if (equals < 0)
                {
                    help.Clear();

                    continue;
                }

                string name = body.Substring(0, equals).Trim();
                bool useDefault = name.StartsWith("@", StringComparison.Ordinal);

                if (useDefault)
                {
                    name = name.Substring(1).Trim();
                }

                if (name.Length == 0)
                {
                    help.Clear();

                    continue;
                }

                document.Count++;

                if (!locked)
                {
                    string fullKey = document.Scope + "." + name;
                    string keyReason;

                    bool editable = !LockedKeys.TryGetValue(fullKey, out keyReason);

                    document.Values.Add(
                        new ConfigValue
                        {
                            Key = name,
                            FullKey = fullKey,
                            Value = body.Substring(equals + 1).Trim(),
                            UseDefault = useDefault,
                            Help = Shorten(String.Join(" ", help), 400),
                            Line = document.Count,
                            Editable = editable,
                            Reason = keyReason
                        });
                }

                help.Clear();
            }

            return document;
        }

        private static string Shorten(string text, int max)
        {
            if (String.IsNullOrEmpty(text) || text.Length <= max)
            {
                return text ?? String.Empty;
            }

            return text.Substring(0, max).TrimEnd() + "...";
        }

        private static string ToRelative(string file)
        {
            string root = _Root;

            if (!root.EndsWith(
                    Path.DirectorySeparatorChar.ToString(),
                    StringComparison.Ordinal))
            {
                root += Path.DirectorySeparatorChar;
            }

            if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return file.Substring(root.Length).Replace('\\', '/');
        }

        private static string ScopeOf(string relative)
        {
            string scope = relative.Replace('\\', '/');

            if (scope.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
            {
                scope = scope.Substring(0, scope.Length - 4);
            }

            return scope.Replace('/', '.');
        }
    }
}
