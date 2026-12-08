using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

using Server.Crucible.Frameworks.Prototyping;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Tribes
{
    //
    // The authoring side of the opposition groupings.
    //
    // TribeRegistry only reads Data/Tribes.json: it is hot-reloaded and
    // has no writer, so a new faction meant editing JSON by hand with no
    // way to see what the shard made of it. This class is the other
    // half - a document model the web tool edits, the same validation
    // the loader applies (mutual hostility, no self-hate), and the only
    // code that writes the file.
    //
    // The write path is deliberately boring: normalise the document,
    // refuse anything with an error, write canonical JSON, reload the
    // registry. The registry stays the runtime's single view of the
    // data, so a group saved here behaves exactly like one typed by
    // hand.
    //
    public sealed class TribeDraft
    {
        public string Name { get; set; }

        public string Notes { get; set; }

        public List<string> Enemies { get; } = new List<string>();
    }

    public sealed class TribeDocument
    {
        public List<TribeDraft> Groups { get; } = new List<TribeDraft>();

        public TribeDraft Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            return Groups.FirstOrDefault(
                group => string.Equals(
                    group.Name,
                    name,
                    StringComparison.OrdinalIgnoreCase));
        }

        public TribeDraft Ensure(string name)
        {
            TribeDraft group = Find(name);

            if (group == null)
            {
                group = new TribeDraft { Name = name };
                Groups.Add(group);
            }

            return group;
        }
    }

    public sealed class TribeValidation
    {
        public List<string> Errors { get; } = new List<string>();

        public List<string> Warnings { get; } = new List<string>();

        public bool Ok => Errors.Count == 0;
    }

    public static class TribeEditor
    {
        public const int MaxGroups = 64;

        public const int MaxEnemies = 32;

        public const int MaxNameLength = 32;

        public const int MaxNotesLength = 400;

        public static string FilePath => TribeRegistry.FilePath;

        // ============================================================
        //  READ
        // ============================================================

        //
        // What the shard is currently using, as an editable document.
        // Registry groups are already symmetry-normalised, so the tool
        // opens on exactly what AreEnemies would answer.
        //
        public static TribeDocument Current()
        {
            var document = new TribeDocument();

            foreach (TribeGroup group in TribeRegistry.Groups)
            {
                var draft = new TribeDraft
                {
                    Name = group.Name,
                    Notes = group.Notes
                };

                draft.Enemies.AddRange(group.Enemies);
                draft.Enemies.Sort(StringComparer.OrdinalIgnoreCase);

                document.Groups.Add(draft);
            }

            return document;
        }

        //
        // The compiled vocabulary. A group can be any name, but a value
        // that is not in this list can only reach a creature through a
        // definition override, the creature.tribe graph node or
        // [TribeSet - there is no class that reports it on its own.
        //
        public static string[] CompiledTribes()
        {
            return Enum.GetNames(typeof(TribeType))
                .Where(name => !Same(name, "None"))
                .ToArray();
        }

        //
        // Which definitions in the encyclopedia name a group, so a new
        // group can be told apart from one that is already in use.
        // Reads the saved documents only: nothing is built.
        //
        public static Dictionary<string, List<string>> DefinitionUsage()
        {
            var usage = new Dictionary<string, List<string>>(
                StringComparer.OrdinalIgnoreCase);

            string directory = DefinitionSpawner.StorageDirectory;

            if (!Directory.Exists(directory))
            {
                return usage;
            }

            foreach (string file in Directory.GetFiles(directory, "*.json"))
            {
                string id = Path.GetFileNameWithoutExtension(file);

                try
                {
                    using JsonDocument document =
                        JsonDocument.Parse(File.ReadAllText(file));

                    JsonElement root = document.RootElement;

                    if (root.TryGetProperty("overrides", out JsonElement overrides) &&
                        overrides.ValueKind == JsonValueKind.Object)
                    {
                        foreach (JsonProperty property in overrides.EnumerateObject())
                        {
                            if (Same(property.Name, "TribeOverride") &&
                                property.Value.ValueKind == JsonValueKind.String)
                            {
                                Add(usage, property.Value.GetString(), id);
                            }
                        }
                    }

                    if (root.TryGetProperty("nodes", out JsonElement nodes) &&
                        nodes.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement node in nodes.EnumerateArray())
                        {
                            if (!node.TryGetProperty("type", out JsonElement type) ||
                                type.ValueKind != JsonValueKind.String ||
                                !Same(type.GetString(), "creature.tribe"))
                            {
                                continue;
                            }

                            if (node.TryGetProperty("props", out JsonElement props) &&
                                props.ValueKind == JsonValueKind.Object &&
                                props.TryGetProperty("group", out JsonElement group) &&
                                group.ValueKind == JsonValueKind.String)
                            {
                                Add(usage, group.GetString(), id);
                            }
                        }
                    }
                }
                catch
                {
                    // A definition that cannot be read is the Lab's problem,
                    // not the tribe tool's: it just counts as naming nobody.
                }
            }

            return usage;
        }

        //
        // Everything the page needs in one response: the groups as the
        // shard sees them, who names each one, the compiled vocabulary,
        // which compiled tribes have no group yet, and the warnings a
        // save would report.
        //
        public static object Describe()
        {
            TribeDocument current = Current();
            Dictionary<string, List<string>> usage = DefinitionUsage();

            var groups = new List<object>();

            foreach (TribeDraft draft in current.Groups)
            {
                List<string> users = usage.TryGetValue(draft.Name, out List<string> found)
                    ? found
                    : new List<string>();

                groups.Add(
                    new
                    {
                        name = draft.Name,
                        notes = draft.Notes ?? string.Empty,
                        enemies = draft.Enemies.ToArray(),
                        definitions = users.ToArray()
                    });
            }

            string[] compiled = CompiledTribes();

            string[] missing = compiled
                .Where(name => current.Find(name) == null)
                .ToArray();

            return new
            {
                file = FilePath,
                exists = File.Exists(FilePath),
                revision = ContentAudit.Revision(FilePath),
                groups,
                compiled,
                missing,
                warnings = Validate(current).Warnings,
                limits = new
                {
                    maxGroups = MaxGroups,
                    maxEnemies = MaxEnemies,
                    maxNameLength = MaxNameLength,
                    maxNotesLength = MaxNotesLength
                }
            };
        }

        // ============================================================
        //  PARSE / SERIALISE
        // ============================================================

        public static TribeDocument Parse(string json, out string error)
        {
            error = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "The document is empty.";
                return null;
            }

            var document = new TribeDocument();

            try
            {
                using JsonDocument parsed = JsonDocument.Parse(json);

                JsonElement root = parsed.RootElement;

                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("groups", out JsonElement list) ||
                    list.ValueKind != JsonValueKind.Array)
                {
                    error = "Expected an object with a groups array.";
                    return null;
                }

                foreach (JsonElement entry in list.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        error = "Every group must be an object.";
                        return null;
                    }

                    var draft = new TribeDraft
                    {
                        Name = Text(entry, "name"),
                        Notes = Text(entry, "notes")
                    };

                    if (entry.TryGetProperty("enemies", out JsonElement enemies) &&
                        enemies.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement enemy in enemies.EnumerateArray())
                        {
                            if (enemy.ValueKind == JsonValueKind.String)
                            {
                                draft.Enemies.Add((enemy.GetString() ?? string.Empty).Trim());
                            }
                        }
                    }

                    document.Groups.Add(draft);
                }
            }
            catch (JsonException ex)
            {
                error = "Not valid JSON: " + ex.Message;
                return null;
            }

            return document;
        }

        //
        // The on-disk shape: the loader's own format, 2 space indent,
        // groups and enemies sorted so a save produces a stable diff.
        //
        public static string Serialize(TribeDocument document)
        {
            var builder = new StringBuilder();

            builder.Append("{\n");
            builder.Append("  \"version\": 1,\n");
            builder.Append("  \"groups\": [\n");

            List<TribeDraft> groups = document.Groups
                .OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            for (int index = 0; index < groups.Count; index++)
            {
                TribeDraft group = groups[index];

                builder.Append("    {\n");
                builder.Append("      \"name\": ");
                builder.Append(Quote(group.Name));

                if (!string.IsNullOrWhiteSpace(group.Notes))
                {
                    builder.Append(",\n      \"notes\": ");
                    builder.Append(Quote(group.Notes.Trim()));
                }

                builder.Append(",\n      \"enemies\": [ ");

                builder.Append(
                    string.Join(
                        ", ",
                        group.Enemies
                            .OrderBy(enemy => enemy, StringComparer.OrdinalIgnoreCase)
                            .Select(Quote)));

                builder.Append(" ]\n");
                builder.Append(index + 1 < groups.Count ? "    },\n" : "    }\n");
            }

            builder.Append("  ]\n");
            builder.Append("}\n");

            return builder.ToString();
        }

        // ============================================================
        //  VALIDATE
        // ============================================================

        public static TribeValidation Validate(TribeDocument document)
        {
            var validation = new TribeValidation();

            if (document == null)
            {
                validation.Errors.Add("No document.");
                return validation;
            }

            if (document.Groups.Count == 0)
            {
                validation.Errors.Add("A tribe file needs at least one group.");
                return validation;
            }

            if (document.Groups.Count > MaxGroups)
            {
                validation.Errors.Add(
                    $"At most {MaxGroups} groups fit in one file " +
                    $"({document.Groups.Count} given).");
            }

            Dictionary<string, List<string>> usage = DefinitionUsage();

            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var unknown = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (TribeDraft group in document.Groups)
            {
                string name = (group.Name ?? string.Empty).Trim();

                if (name.Length == 0)
                {
                    validation.Errors.Add("A group has no name.");
                    continue;
                }

                if (!IsValidName(name))
                {
                    validation.Errors.Add(
                        $"'{name}' is not a usable group name: start with a letter, " +
                        $"then letters, digits, space, apostrophe, hyphen or " +
                        $"underscore, up to {MaxNameLength} characters.");
                    continue;
                }

                if (Same(name, "clear") || Same(name, "none"))
                {
                    validation.Errors.Add(
                        $"'{name}' is reserved: [TribeSet treats it as a keyword " +
                        "and TribeType.None means no tribe at all.");
                }

                if (seen.TryGetValue(name, out string previous))
                {
                    validation.Errors.Add(
                        $"'{previous}' and '{name}' are the same group twice.");
                    continue;
                }

                seen[name] = name;

                if ((group.Notes ?? string.Empty).Trim().Length > MaxNotesLength)
                {
                    validation.Errors.Add(
                        $"'{name}' has notes longer than {MaxNotesLength} characters.");
                }

                if (group.Enemies.Count > MaxEnemies)
                {
                    validation.Errors.Add(
                        $"'{name}' lists more than {MaxEnemies} enemies.");
                }

                var enemies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (string raw in group.Enemies)
                {
                    string enemy = (raw ?? string.Empty).Trim();

                    if (enemy.Length == 0)
                    {
                        continue;
                    }

                    if (Same(enemy, name))
                    {
                        validation.Errors.Add($"'{name}' cannot fight itself.");
                        continue;
                    }

                    if (!enemies.Add(enemy))
                    {
                        continue;
                    }

                    if (!IsValidName(enemy))
                    {
                        validation.Errors.Add(
                            $"'{name}' lists '{enemy}', which is not a usable group name.");
                        continue;
                    }

                    if (document.Find(enemy) == null &&
                        !CompiledTribes().Any(compiled => Same(compiled, enemy)))
                    {
                        unknown.Add(enemy);
                    }
                }

                if (enemies.Count == 0)
                {
                    validation.Warnings.Add(
                        $"'{name}' fights nobody yet: add it to another group's " +
                        "enemies, or give it some of its own.");
                }

                if (!usage.ContainsKey(name))
                {
                    validation.Warnings.Add(
                        $"No encyclopedia definition names '{name}' yet: it reaches " +
                        "a creature through TribeOverride, the creature.tribe node " +
                        "or [TribeSet.");
                }
            }

            foreach (string enemy in unknown)
            {
                validation.Warnings.Add(
                    $"'{enemy}' is not a group yet; saving creates it so the " +
                    "hostility has somewhere to live.");
            }

            return validation;
        }

        // ============================================================
        //  WRITE
        // ============================================================

        public static bool Save(TribeDocument document, out List<string> issues)
        {
            Normalize(document);

            TribeValidation validation = Validate(document);

            issues = new List<string>(validation.Errors);

            if (!validation.Ok)
            {
                return false;
            }

            try
            {
                string path = FilePath;

                string directory = Path.GetDirectoryName(path);

                if (!string.IsNullOrEmpty(directory) &&
                    !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                //
                // CRLF to match the rest of the content files: every
                // editor on the shard writes them that way, and a mixed
                // file shows up as a whole-file rewrite in git.
                //
                File.WriteAllText(
                    path,
                    Serialize(document).Replace("\n", "\r\n"),
                    new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                issues.Add("Could not write Data/Tribes.json: " + ex.Message);
                return false;
            }

            //
            // The registry throttles its stat check, so reload explicitly:
            // the tool must show the file it just wrote, not the old one.
            //
            TribeRegistry.Reload();

            return true;
        }

        //
        // Apply the rules the loader applies, so the file on disk is
        // already what the shard will read: no self-hate, no duplicates,
        // hostility written both ways, and every named enemy an explicit
        // group instead of an entry the loader invents.
        //
        public static void Normalize(TribeDocument document)
        {
            if (document == null)
            {
                return;
            }

            foreach (TribeDraft group in document.Groups)
            {
                group.Name = (group.Name ?? string.Empty).Trim();

                string notes = (group.Notes ?? string.Empty).Trim();

                group.Notes = notes.Length == 0 ? null : notes;

                List<string> enemies = group.Enemies
                    .Select(enemy => (enemy ?? string.Empty).Trim())
                    .Where(enemy => enemy.Length > 0 &&
                                    !Same(enemy, group.Name))
                    .GroupBy(enemy => enemy.ToLowerInvariant())
                    .Select(entries => entries.First())
                    .ToList();

                group.Enemies.Clear();
                group.Enemies.AddRange(enemies);
            }

            //
            // Merge groups that differ only by case rather than writing a
            // file the loader would fold together on read anyway.
            //
            var merged = new List<TribeDraft>();

            foreach (TribeDraft group in document.Groups)
            {
                TribeDraft existing = merged.FirstOrDefault(
                    other => Same(other.Name, group.Name));

                if (existing == null)
                {
                    if (group.Name.Length > 0)
                    {
                        merged.Add(group);
                    }

                    continue;
                }

                if (existing.Notes == null)
                {
                    existing.Notes = group.Notes;
                }

                foreach (string enemy in group.Enemies)
                {
                    if (!existing.Enemies.Any(entry => Same(entry, enemy)))
                    {
                        existing.Enemies.Add(enemy);
                    }
                }
            }

            document.Groups.Clear();
            document.Groups.AddRange(merged);

            foreach (TribeDraft group in document.Groups.ToArray())
            {
                foreach (string enemy in group.Enemies.ToArray())
                {
                    TribeDraft other = document.Ensure(enemy);

                    if (other == group)
                    {
                        group.Enemies.Remove(enemy);
                        continue;
                    }

                    if (!other.Enemies.Any(entry => Same(entry, group.Name)))
                    {
                        other.Enemies.Add(group.Name);
                    }
                }
            }

            document.Groups.Sort(
                (one, other) => string.Compare(
                    one.Name,
                    other.Name,
                    StringComparison.OrdinalIgnoreCase));
        }

        // ============================================================
        //  HELPERS
        // ============================================================

        private static bool IsValidName(string name)
        {
            if (name.Length == 0 || name.Length > MaxNameLength)
            {
                return false;
            }

            if (!char.IsLetter(name[0]))
            {
                return false;
            }

            for (int index = 1; index < name.Length; index++)
            {
                char character = name[index];

                if (!char.IsLetterOrDigit(character) &&
                    character != ' ' &&
                    character != '\'' &&
                    character != '-' &&
                    character != '_')
                {
                    return false;
                }
            }

            return true;
        }

        private static string Quote(string value)
        {
            return JsonSerializer.Serialize(value ?? string.Empty);
        }

        private static string Text(JsonElement entry, string name)
        {
            return entry.TryGetProperty(name, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.String
                ? (value.GetString() ?? string.Empty).Trim()
                : string.Empty;
        }

        private static void Add(
            Dictionary<string, List<string>> usage,
            string group,
            string id)
        {
            string name = (group ?? string.Empty).Trim();

            if (name.Length == 0 || string.IsNullOrEmpty(id))
            {
                return;
            }

            if (!usage.TryGetValue(name, out List<string> ids))
            {
                ids = new List<string>();
                usage[name] = ids;
            }

            if (!ids.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                ids.Add(id);
            }
        }

        private static bool Same(string one, string other)
        {
            return string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
        }
    }
}
