// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Content;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Prototyping;
using Server.Crucible.Kestrel;
using Server.Items;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.Quests
{
    //
    // The WebUX editor for quest documents.
    //
    // These routes only read and write JSON files in Encyclopedia/; they
    // never instantiate world content. The in-game command surface is
    // [PrototypeQuest; this is the browser surface for the same store.
    //
    // A saved document is re-read through QuestDefinitions so the same
    // parser and validator the runtime uses decide whether it is usable.
    // Saving calls Reload() so a quester offers the edit immediately.
    //
    public sealed class QuestApi : IKestrelApi
    {
        private const string Prefix = "/api/quests/";
        private const int MaxBodyBytes = 512 * 1024;
        private const int MaxTextLength = 4000;
        private const int MaxNameLength = 120;
        private const int MaxRows = 20;

        private static readonly Regex IdPattern =
            new Regex("^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.Compiled);

        private static readonly JsonSerializerOptions ResponseOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

        private static readonly Dictionary<string, string[]> _typeCache =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        private static readonly object _typeLock = new object();

        public string Name => "Quest Builder API";

        public bool CanHandle(string path)
        {
            return path != null &&
                   path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public async Task HandleAsync(HttpContext context, string path)
        {
            string route = path.Substring(Prefix.Length).Trim('/');

            switch (route)
            {
                case "list":
                    await WriteJson(context, ListQuests());
                    return;

                case "entry":
                    await HandleEntryAsync(context);
                    return;

                case "delete":
                    await HandleDeleteAsync(context);
                    return;

                case "catalog":
                    await WriteJson(context, Catalog());
                    return;

                case "types":
                    await WriteJson(context, SearchTypes(context));
                    return;

                case "validate":
                    await WriteJson(context, ValidateSaved(context));
                    return;
            }

            await WriteJson(
                context,
                new { ok = false, error = "Unknown route." },
                404);
        }

        // ============================================================
        //  LIST
        // ============================================================

        private static object ListQuests()
        {
            var entries = new List<QuestListEntry>();
            string directory = DefinitionSpawner.StorageDirectory;

            if (!Directory.Exists(directory))
            {
                return new { ok = true, entries };
            }

            //
            // The kind folders, then the folder itself for quests written
            // before the split. The kind check below keeps the rest out.
            //
            foreach (string file in DefinitionSpawner.DocumentFiles())
            {
                JsonElement root;

                try
                {
                    using (JsonDocument document =
                           JsonDocument.Parse(File.ReadAllText(file)))
                    {
                        root = document.RootElement.Clone();
                    }
                }
                catch
                {
                    // Unparseable files cannot be classified, so they are
                    // left for the console and the hand editor.
                    continue;
                }

                if (root.ValueKind != JsonValueKind.Object ||
                    !Same(StringOf(root, "kind"), "quest"))
                {
                    continue;
                }

                string id = Path.GetFileNameWithoutExtension(file);
                QuestDefinition definition = QuestDefinitions.Load(id);

                entries.Add(
                    new QuestListEntry
                    {
                        Id = id,
                        Name = Fallback(StringOf(root, "name"), id),
                        Title = StringOf(root, "title"),
                        Objectives = CountOf(root, "objectives"),
                        Rewards = CountOf(root, "rewards"),
                        RestartDelaySeconds =
                            IntOf(root, "restartDelaySeconds", 0),
                        DoneOnce = BoolOf(root, "doneOnce", false),
                        Chain = StringOf(root, "chain"),
                        Next = StringOf(root, "next"),
                        Requires = CountOf(root, "requires"),
                        Issues = definition == null
                            ? 1
                            : QuestDefinitions.Validate(definition).Count,
                        Broken = definition == null,
                        Updated = File.GetLastWriteTimeUtc(file)
                            .ToString("yyyy-MM-ddTHH:mm:ssZ")
                    });
            }

            entries.Sort(
                (a, b) => string.Compare(
                    a.Name + a.Id,
                    b.Name + b.Id,
                    StringComparison.OrdinalIgnoreCase));

            return new { ok = true, entries };
        }

        // ============================================================
        //  ENTRY
        // ============================================================

        private static async Task HandleEntryAsync(HttpContext context)
        {
            if (string.Equals(
                    context.Request.Method,
                    "GET",
                    StringComparison.OrdinalIgnoreCase))
            {
                string id = context.Request.Query["id"]
                    .ToString()
                    .Trim()
                    .ToLowerInvariant();

                if (!IdPattern.IsMatch(id))
                {
                    await WriteJson(
                        context,
                        new { ok = false, error = "Invalid quest id." },
                        400);
                    return;
                }

                string file = DefinitionSpawner.FindFile(id);

                if (file == null)
                {
                    await WriteJson(
                        context,
                        new { ok = false, error = "Quest not found." },
                        404);
                    return;
                }

                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json";
                context.Response.Headers["Cache-Control"] = "no-store";
                context.Response.Headers["X-Content-Revision"] =
                    ContentAudit.Revision(file);

                // Raw text, not the parsed model: a document that fails
                // to parse must still be openable for repair.
                await context.Response.WriteAsync(File.ReadAllText(file));
                return;
            }

            if (!string.Equals(
                    context.Request.Method,
                    "POST",
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use GET or POST." },
                    405);
                return;
            }

            string body;

            using (var reader = new StreamReader(context.Request.Body))
            {
                body = await reader.ReadToEndAsync();
            }

            if (body.Length > MaxBodyBytes)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Quest document is too large." },
                    413);
                return;
            }

            JsonDocument document;

            try
            {
                document = JsonDocument.Parse(body);
            }
            catch (Exception ex)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Invalid JSON: " + ex.Message },
                    400);
                return;
            }

            using (document)
            {
                JsonElement root = document.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    await WriteJson(
                        context,
                        new
                        {
                            ok = false,
                            errors = new[] { "The document must be an object." }
                        },
                        400);
                    return;
                }

                List<string> errors = ValidateDocument(root, out string id);

                if (errors.Count > 0)
                {
                    await WriteJson(
                        context,
                        new { ok = false, errors },
                        400);
                    return;
                }

                //
                // A quest is written in the quests folder whatever folder it
                // was read from, so a document saved before the split moves
                // on this save. The revision belongs to the file that exists.
                //
                string existing = DefinitionSpawner.FindFile(id);

                string file = Path.Combine(
                    QuestDefinitions.Directory,
                    id + ".json");

                string revisionFile = existing ?? file;

                string expectedRevision =
                    ContentAudit.ExpectedRevision(context);

                if (!ContentAudit.Matches(
                        revisionFile,
                        expectedRevision,
                        out string currentRevision))
                {
                    await WriteJson(
                        context,
                        new
                        {
                            ok = false,
                            error = "This quest changed since it was loaded. " +
                                    "Reload it before saving.",
                            revision = currentRevision
                        },
                        409);
                    return;
                }

                bool existed = existing != null;

                ContentAudit.Snapshot("quest", id, revisionFile);

                Directory.CreateDirectory(QuestDefinitions.Directory);

                string temporary = file + ".tmp";
                string json = JsonSerializer.Serialize(
                    root,
                    new JsonSerializerOptions { WriteIndented = true });

                File.WriteAllText(temporary, json);
                File.Move(temporary, file, true);

                //
                // One id, one file: drop the older copy so no lookup can find
                // a stale quest beside the saved one.
                //
                if (existed &&
                    !string.Equals(
                        existing,
                        file,
                        StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(existing);
                }

                string revision = ContentAudit.Revision(file);

                context.Response.Headers["X-Content-Revision"] = revision;

                ContentAudit.Record(
                    "quest",
                    id,
                    existed ? "save" : "create",
                    ContentAudit.Actor(context),
                    currentRevision,
                    revision,
                    StringOf(root, "name"));

                //
                // The definition cache, the reload and the registry entry
                // are shared world state. Reload, re-read and validate in
                // one hand-off, so no quester sees a half cleared cache.
                //
                List<string> issues = null;

                await GameThread.Run(() =>
                {
                    QuestDefinitions.Reload();

                    QuestDefinition saved = QuestDefinitions.Load(id);

                    if (saved != null)
                    {
                        ContentRegistry.Current.Upsert(
                            QuestContentSource.Describe(saved));
                    }

                    issues = saved == null
                        ? new List<string>()
                        : QuestDefinitions.Validate(saved);

                    return true;
                });

                await WriteJson(
                    context,
                    new
                    {
                        ok = true,
                        id,
                        file = Path.GetFileName(file),
                        revision,
                        issues
                    });
            }
        }

        // ============================================================
        //  DELETE
        // ============================================================

        private static async Task HandleDeleteAsync(HttpContext context)
        {
            if (!string.Equals(
                    context.Request.Method,
                    "POST",
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use POST." },
                    405);
                return;
            }

            string id = context.Request.Query["id"]
                .ToString()
                .Trim()
                .ToLowerInvariant();

            if (!IdPattern.IsMatch(id))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Invalid quest id." },
                    400);
                return;
            }

            string file = DefinitionSpawner.FindFile(id);

            if (file == null)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Quest not found." },
                    404);
                return;
            }

            // A quest that a placed NPC still offers, or that an event
            // names, is a reference, not an orphan. Report it instead of
            // leaving a QuestIds entry or an event step that resolves to
            // nothing.
            var blockers = new List<string>();

            foreach (string dependant in
                     ContentDependencies.Dependants(
                         QuestContentSource.Prefix + id))
            {
                if (!blockers.Contains(dependant))
                {
                    blockers.Add(dependant);
                }
            }

            foreach (string quester in FindQuesters(id))
            {
                if (!blockers.Contains(quester))
                {
                    blockers.Add(quester);
                }
            }

            if (blockers.Count > 0)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        errors = new[]
                        {
                            "Quest is still referenced by: " +
                            string.Join(", ", blockers) + "."
                        }
                    },
                    409);
                return;
            }

            string expectedRevision =
                ContentAudit.ExpectedRevision(context);

            if (!ContentAudit.Matches(
                    file,
                    expectedRevision,
                    out string currentRevision))
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "This quest changed since it was loaded. " +
                                "Reload it before deleting.",
                        revision = currentRevision
                    },
                    409);
                return;
            }

            ContentAudit.Snapshot("quest", id, file);

            File.Delete(file);

            ContentAudit.Record(
                "quest",
                id,
                "delete",
                ContentAudit.Actor(context),
                currentRevision,
                string.Empty,
                "deleted");

            //
            // The registry entry and the definition cache are shared world
            // state, so the removal and the reload cross together.
            //
            await GameThread.Run(() =>
            {
                ContentRegistry.Current.Remove(QuestContentSource.Prefix + id);
                QuestDefinitions.Reload();

                return true;
            });

            await WriteJson(context, new { ok = true, id });
        }

        private static List<string> FindQuesters(string questId)
        {
            var questers = new List<string>();
            string directory = DefinitionSpawner.StorageDirectory;

            if (!Directory.Exists(directory))
            {
                return questers;
            }

            // A quester may be a creature or an item, so both folders count.
            foreach (string file in DefinitionSpawner.DocumentFiles())
            {
                try
                {
                    using (JsonDocument document =
                           JsonDocument.Parse(File.ReadAllText(file)))
                    {
                        JsonElement root = document.RootElement;

                        if (root.ValueKind != JsonValueKind.Object ||
                            Same(StringOf(root, "kind"), "quest") ||
                            Same(StringOf(root, "kind"), "item") ||
                            !root.TryGetProperty(
                                "overrides",
                                out JsonElement overrides) ||
                            overrides.ValueKind != JsonValueKind.Object ||
                            !overrides.TryGetProperty(
                                "QuestIds",
                                out JsonElement value) ||
                            value.ValueKind != JsonValueKind.String)
                        {
                            continue;
                        }

                        foreach (string part in
                                 (value.GetString() ?? string.Empty).Split(','))
                        {
                            if (Same(part.Trim(), questId))
                            {
                                questers.Add(
                                    Path.GetFileNameWithoutExtension(file));

                                break;
                            }
                        }
                    }
                }
                catch
                {
                    // A malformed neighbour is not a reference.
                }
            }

            questers.Sort(StringComparer.OrdinalIgnoreCase);
            return questers;
        }

        // ============================================================
        //  CATALOG AND TYPE SUGGESTIONS
        // ============================================================

        private static object Catalog()
        {
            var definitions = new List<DefinitionEntry>();
            string directory = DefinitionSpawner.StorageDirectory;

            if (Directory.Exists(directory))
            {
                foreach (string file in DefinitionSpawner.DocumentFiles())
                {
                    try
                    {
                        using (JsonDocument document =
                               JsonDocument.Parse(File.ReadAllText(file)))
                        {
                            JsonElement root = document.RootElement;
                            string kind = StringOf(root, "kind");

                            if (root.ValueKind != JsonValueKind.Object ||
                                Same(kind, "quest") ||
                                Same(kind, "item"))
                            {
                                continue;
                            }

                            string id =
                                Path.GetFileNameWithoutExtension(file);

                            definitions.Add(
                                new DefinitionEntry
                                {
                                    Id = id,
                                    Name = Fallback(
                                        StringOf(root, "name"),
                                        id),
                                    BaseType = StringOf(root, "baseType"),
                                    Kind = kind
                                });
                        }
                    }
                    catch
                    {
                        // Reported by the Lab and the console; not a
                        // quest target until it parses.
                    }
                }
            }

            definitions.Sort(
                (a, b) => string.Compare(
                    a.Name + a.Id,
                    b.Name + b.Id,
                    StringComparison.OrdinalIgnoreCase));

            return new
            {
                ok = true,
                definitions,
                objectiveKinds = new[]
                {
                    new { id = "slay", label = "Slay" },
                    new { id = "obtain", label = "Obtain" },
                    new { id = "deliver", label = "Deliver" },
                    new { id = "visit", label = "Visit" },
                    new { id = "ambush", label = "Ambush" }
                },
                rewardKinds = new[]
                {
                    new { id = "gold", label = "Gold" },
                    new { id = "item", label = "Item" }
                },
                limits = new
                {
                    name = MaxNameLength,
                    text = MaxTextLength,
                    rows = MaxRows
                }
            };
        }

        private static object SearchTypes(HttpContext context)
        {
            string kind = context.Request.Query["kind"]
                .ToString()
                .Trim()
                .ToLowerInvariant();

            if (!Same(kind, "creature") && !Same(kind, "item"))
            {
                kind = "item";
            }

            string query = context.Request.Query["q"].ToString().Trim();
            int limit = 25;

            if (int.TryParse(
                    context.Request.Query["limit"].ToString(),
                    out int requested))
            {
                limit = Math.Clamp(requested, 1, 100);
            }

            string[] all = TypeNames(kind);
            var matches = new List<string>();
            int total = 0;

            foreach (string name in all)
            {
                if (query.Length > 0 &&
                    name.IndexOf(
                        query,
                        StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                total++;

                if (matches.Count < limit)
                {
                    matches.Add(name);
                }
            }

            return new
            {
                ok = true,
                kind,
                total,
                matches
            };
        }

        private static string[] TypeNames(string kind)
        {
            if (_typeCache.TryGetValue(kind, out string[] cached))
            {
                return cached;
            }

            lock (_typeLock)
            {
                if (_typeCache.TryGetValue(kind, out cached))
                {
                    return cached;
                }

                Type baseType = Same(kind, "creature")
                    ? typeof(BaseCreature)
                    : typeof(Item);

                var names = new HashSet<string>(StringComparer.Ordinal);

                foreach (Assembly assembly in Assemblies())
                {
                    Type[] types;

                    try
                    {
                        types = assembly.GetTypes();
                    }
                    catch (ReflectionTypeLoadException ex)
                    {
                        types = ex.Types
                            .Where(type => type != null)
                            .ToArray();
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (Type type in types)
                    {
                        if (type == null ||
                            type.FullName == null ||
                            !type.IsClass ||
                            type.IsAbstract ||
                            type.IsGenericType ||
                            !type.IsVisible ||
                            type == baseType ||
                            !baseType.IsAssignableFrom(type) ||
                            type.GetConstructor(Type.EmptyTypes) == null)
                        {
                            continue;
                        }

                        names.Add(type.Name);
                    }
                }

                var sorted = names.ToArray();
                Array.Sort(sorted, StringComparer.OrdinalIgnoreCase);

                _typeCache[kind] = sorted;
                return sorted;
            }
        }

        private static Assembly[] Assemblies()
        {
            try
            {
                Assembly[] assemblies = ScriptCompiler.Assemblies;

                if (assemblies != null && assemblies.Length > 0)
                {
                    return assemblies.Distinct().ToArray();
                }
            }
            catch
            {
                // Fall through to the core assemblies.
            }

            return new[]
            {
                typeof(Item).Assembly,
                typeof(BaseCreature).Assembly
            }.Distinct().ToArray();
        }

        // ============================================================
        //  VALIDATION
        // ============================================================

        private static object ValidateSaved(HttpContext context)
        {
            string id = context.Request.Query["id"]
                .ToString()
                .Trim()
                .ToLowerInvariant();

            if (!IdPattern.IsMatch(id))
            {
                return new { ok = false, error = "Invalid quest id." };
            }

            QuestDefinition definition = QuestDefinitions.Load(id);

            if (definition == null)
            {
                return new
                {
                    ok = false,
                    error = "Quest did not parse; open the document to repair it."
                };
            }

            return new
            {
                ok = true,
                id,
                issues = QuestDefinitions.Validate(definition)
            };
        }

        private static List<string> ValidateDocument(
            JsonElement root,
            out string id)
        {
            var errors = new List<string>();

            id = StringOf(root, "id").Trim().ToLowerInvariant();

            if (!IdPattern.IsMatch(id))
            {
                errors.Add(
                    "id must be 2-64 characters of a-z, 0-9, '-' or '_'.");
            }

            if (!Same(StringOf(root, "kind"), "quest"))
            {
                errors.Add("kind must be \"quest\".");
            }

            string name = StringOf(root, "name").Trim();

            if (name.Length == 0)
            {
                errors.Add("A name is required.");
            }
            else if (name.Length > MaxNameLength)
            {
                errors.Add(
                    $"Name must be {MaxNameLength} characters or fewer.");
            }

            CheckText(root, "title", 200, errors);
            CheckText(root, "description", MaxTextLength, errors);
            CheckText(root, "offer", MaxTextLength, errors);
            CheckText(root, "refuse", MaxTextLength, errors);
            CheckText(root, "inProgress", MaxTextLength, errors);
            CheckText(root, "complete", MaxTextLength, errors);

            if (root.TryGetProperty(
                    "restartDelaySeconds",
                    out JsonElement restart))
            {
                if (restart.ValueKind != JsonValueKind.Number ||
                    !restart.TryGetInt32(out int seconds) ||
                    seconds < -1)
                {
                    errors.Add(
                        "restartDelaySeconds must be a whole number, -1 or " +
                        "greater.");
                }
            }

            if (root.TryGetProperty("doneOnce", out JsonElement doneOnce) &&
                doneOnce.ValueKind != JsonValueKind.True &&
                doneOnce.ValueKind != JsonValueKind.False)
            {
                errors.Add("doneOnce must be true or false.");
            }

            CheckText(root, "chain", 64, errors);
            CheckText(root, "next", 64, errors);

            if (root.TryGetProperty("requires", out JsonElement requires))
            {
                if (requires.ValueKind != JsonValueKind.Array)
                {
                    errors.Add("requires must be an array of quest ids.");
                }
                else if (requires.GetArrayLength() > MaxRows)
                {
                    errors.Add(
                        $"At most {MaxRows} prerequisites are supported.");
                }
                else
                {
                    foreach (JsonElement entry in requires.EnumerateArray())
                    {
                        if (entry.ValueKind != JsonValueKind.String ||
                            (entry.GetString() ?? string.Empty).Trim().Length == 0)
                        {
                            errors.Add(
                                "requires must contain quest ids only.");
                        }
                    }
                }
            }

            if (!root.TryGetProperty(
                    "objectives",
                    out JsonElement objectives) ||
                objectives.ValueKind != JsonValueKind.Array)
            {
                errors.Add("objectives must be an array.");
            }
            else if (objectives.GetArrayLength() == 0)
            {
                errors.Add("At least one objective is required.");
            }
            else if (objectives.GetArrayLength() > MaxRows)
            {
                errors.Add($"At most {MaxRows} objectives are supported.");
            }
            else
            {
                int index = 0;

                foreach (JsonElement objective in
                         objectives.EnumerateArray())
                {
                    index++;
                    ValidateObjective(objective, index, errors);
                }
            }

            if (root.TryGetProperty("rewards", out JsonElement rewards))
            {
                if (rewards.ValueKind != JsonValueKind.Array)
                {
                    errors.Add("rewards must be an array.");
                }
                else if (rewards.GetArrayLength() > MaxRows)
                {
                    errors.Add($"At most {MaxRows} rewards are supported.");
                }
                else
                {
                    int index = 0;

                    foreach (JsonElement reward in rewards.EnumerateArray())
                    {
                        index++;
                        ValidateReward(reward, index, errors);
                    }
                }
            }

            if (errors.Count == 0)
            {
                QuestDefinition parsed =
                    QuestDefinitions.Parse(root, id, out string error);

                if (error != null)
                {
                    errors.Add(error);
                }
                else if (parsed != null)
                {
                    foreach (string issue in QuestDefinitions.Validate(parsed))
                    {
                        if (!QuestDefinitions.IsWarning(issue))
                        {
                            errors.Add(issue);
                        }
                    }
                }
            }

            return Deduplicate(errors);
        }

        private static void ValidateObjective(
            JsonElement objective,
            int index,
            List<string> errors)
        {
            if (objective.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"Objective {index} must be an object.");
                return;
            }

            string kind = Fallback(StringOf(objective, "kind"), "slay");

            if (!QuestDefinitions.IsSupportedKind(kind))
            {
                errors.Add(
                    $"Objective {index}: kind '{kind}' is not supported " +
                    "(slay, obtain, deliver, visit, ambush).");
            }

            string definition = FirstString(
                objective,
                "definition",
                "definitionId");

            string typeName = StringOf(objective, "type");

            if (Same(kind, "visit") || Same(kind, "ambush"))
            {
                if (StringOf(objective, "region").Trim().Length == 0 &&
                    StringOf(objective, "location").Trim().Length == 0)
                {
                    errors.Add(
                        $"Objective {index}: a {kind} needs a region or a " +
                        "location.");
                }

                if (Same(kind, "ambush") &&
                    definition.Length == 0 &&
                    typeName.Length == 0)
                {
                    errors.Add(
                        $"Objective {index}: an ambush needs a definition " +
                        "or a type to spawn.");
                }

                if (!objective.TryGetProperty("radius", out JsonElement radius) ||
                    (radius.ValueKind == JsonValueKind.Number &&
                     radius.TryGetInt32(out int radiusValue) &&
                     radiusValue >= 1 &&
                     radiusValue <= 64))
                {
                    // Absent is fine; the default is 4.
                }
                else
                {
                    errors.Add(
                        $"Objective {index}: radius must be 1-64.");
                }
            }
            else if (definition.Length == 0 && typeName.Length == 0)
            {
                errors.Add(
                    $"Objective {index}: choose a definition or a type.");
            }

            if (Same(kind, "deliver") &&
                StringOf(objective, "destination").Trim().Length == 0 &&
                FirstString(objective, "destinationDefinition", "deliverTo")
                    .Trim().Length == 0)
            {
                errors.Add(
                    $"Objective {index}: a delivery needs a destination or a " +
                    "destinationDefinition.");
            }

            if (objective.TryGetProperty("amount", out JsonElement amount) &&
                (amount.ValueKind != JsonValueKind.Number ||
                 !amount.TryGetInt32(out int amountValue) ||
                 amountValue < 1 ||
                 amountValue > 100000))
            {
                errors.Add(
                    $"Objective {index}: amount must be 1-100000.");
            }

                        if (objective.TryGetProperty("seconds", out JsonElement seconds) &&
                (seconds.ValueKind != JsonValueKind.Number ||
                 !seconds.TryGetInt32(out int secondsValue) ||
                 secondsValue < 0))
            {
                errors.Add($"Objective {index}: seconds cannot be negative.");
            }

            if (objective.TryGetProperty("consume", out JsonElement consume))
            {
                if (consume.ValueKind != JsonValueKind.True &&
                    consume.ValueKind != JsonValueKind.False)
                {
                    errors.Add(
                        $"Objective {index}: consume must be true or false.");
                }
                else if (consume.ValueKind == JsonValueKind.True &&
                         !Same(kind, "obtain"))
                {
                    errors.Add(
                        $"Objective {index}: consume only applies to an " +
                        "obtain objective.");
                }
            }

            if (objective.TryGetProperty("label", out JsonElement label) &&
                (label.ValueKind != JsonValueKind.Number ||
                 !label.TryGetInt32(out int labelValue) ||
                 labelValue < 0))
            {
                errors.Add(
                    $"Objective {index}: label cannot be negative.");
            }

            CheckBool(objective, "onFoot", errors, index);
            CheckBool(objective, "night", errors, index);
            CheckBool(objective, "spawnAtPlayer", errors, index);
            CheckBool(objective, "alone", errors, index);

            CheckText(objective, "name", MaxNameLength, errors, index);
            CheckText(objective, "region", 64, errors, index);
            CheckText(objective, "location", 64, errors, index);
            CheckText(objective, "destination", MaxNameLength, errors, index);
            CheckText(objective, "destinationName", MaxNameLength, errors, index);
            CheckText(objective, "message", MaxTextLength, errors, index);
        }

        private static void ValidateReward(
            JsonElement reward,
            int index,
            List<string> errors)
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"Reward {index} must be an object.");
                return;
            }

            string kind = Fallback(StringOf(reward, "kind"), "item");

            if (!Same(kind, "gold") && !Same(kind, "item"))
            {
                errors.Add(
                    $"Reward {index}: kind '{kind}' is not supported.");
            }

            if (reward.TryGetProperty("amount", out JsonElement amount) &&
                (amount.ValueKind != JsonValueKind.Number ||
                 !amount.TryGetInt32(out int value) ||
                 value < 1 ||
                 value > 100000))
            {
                errors.Add($"Reward {index}: amount must be 1-100000.");
            }

            if (Same(kind, "item") &&
                StringOf(reward, "type").Trim().Length == 0)
            {
                errors.Add($"Reward {index}: an item reward needs a type.");
            }

            if (reward.TryGetProperty("hue", out JsonElement hue) &&
                (hue.ValueKind != JsonValueKind.Number ||
                 !hue.TryGetInt32(out int hueValue) ||
                 hueValue < 0 ||
                 hueValue > 0xFFFF))
            {
                errors.Add($"Reward {index}: hue must be 0-65535.");
            }

            CheckText(reward, "name", MaxNameLength, errors, index);
            CheckText(reward, "itemName", MaxNameLength, errors, index);
        }

        private static void CheckText(
            JsonElement element,
            string property,
            int maxLength,
            List<string> errors,
            int index = 0)
        {
            if (!element.TryGetProperty(property, out JsonElement value))
            {
                return;
            }

            if (value.ValueKind != JsonValueKind.String)
            {
                errors.Add(
                    (index > 0 ? $"Row {index}: " : string.Empty) +
                    $"'{property}' must be a string.");

                return;
            }

            if ((value.GetString() ?? string.Empty).Length > maxLength)
            {
                errors.Add(
                    (index > 0 ? $"Row {index}: " : string.Empty) +
                    $"'{property}' must be {maxLength} characters or fewer.");
            }
        }

        private static void CheckBool(
            JsonElement element,
            string property,
            List<string> errors,
            int index)
        {
            if (!element.TryGetProperty(property, out JsonElement value))
            {
                return;
            }

            if (value.ValueKind != JsonValueKind.True &&
                value.ValueKind != JsonValueKind.False)
            {
                errors.Add(
                    $"Objective {index}: {property} must be true or false.");
            }
        }

        private static List<string> Deduplicate(List<string> errors)
        {
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            var unique = new List<string>();

            foreach (string error in errors)
            {
                if (seen.Add(error))
                {
                    unique.Add(error);
                }
            }

            return unique;
        }

        // ============================================================
        //  JSON HELPERS
        // ============================================================

        private static string StringOf(JsonElement element, string property)
        {
            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty(property, out JsonElement value))
            {
                return string.Empty;
            }

            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    return value.GetString() ?? string.Empty;

                case JsonValueKind.Number:
                    return value.ToString();

                case JsonValueKind.True:
                    return "true";

                case JsonValueKind.False:
                    return "false";

                default:
                    return string.Empty;
            }
        }

        private static string FirstString(
            JsonElement element,
            string first,
            string second)
        {
            string value = StringOf(element, first);

            return value.Length > 0 ? value : StringOf(element, second);
        }

        private static int IntOf(
            JsonElement element,
            string property,
            int fallback)
        {
            return element.TryGetProperty(property, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.Number &&
                   value.TryGetInt32(out int number)
                ? number
                : fallback;
        }

        private static bool BoolOf(
            JsonElement element,
            string property,
            bool fallback)
        {
            if (!element.TryGetProperty(property, out JsonElement value))
            {
                return fallback;
            }

            return value.ValueKind == JsonValueKind.True
                ? true
                : value.ValueKind == JsonValueKind.False
                    ? false
                    : fallback;
        }

        private static int CountOf(JsonElement element, string property)
        {
            return element.TryGetProperty(property, out JsonElement value) &&
                   value.ValueKind == JsonValueKind.Array
                ? value.GetArrayLength()
                : 0;
        }

        private static string Fallback(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(
                left ?? string.Empty,
                right ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }

        private static async Task WriteJson(
            HttpContext context,
            object value,
            int status = 200)
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            context.Response.Headers["Cache-Control"] = "no-store";

            await context.Response.WriteAsync(
                JsonSerializer.Serialize(value, ResponseOptions));
        }

        private sealed class QuestListEntry
        {
            public string Id { get; set; }

            public string Name { get; set; }

            public string Title { get; set; }

            public int Objectives { get; set; }

            public int Rewards { get; set; }

            public int RestartDelaySeconds { get; set; }

            public bool DoneOnce { get; set; }

            public string Chain { get; set; }

            public string Next { get; set; }

            public int Requires { get; set; }

            public int Issues { get; set; }

            public bool Broken { get; set; }

            public string Updated { get; set; }
        }

        private sealed class DefinitionEntry
        {
            public string Id { get; set; }

            public string Name { get; set; }

            public string BaseType { get; set; }

            public string Kind { get; set; }
        }
    }
}
