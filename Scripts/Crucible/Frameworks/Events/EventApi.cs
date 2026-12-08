using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Content;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Prototyping;
using Server.Crucible.Frameworks.Quests;
using Server.Crucible.Frameworks.Spawn;
using Server.Crucible.Kestrel;
using Server.Engines.JsonSpawner;

namespace Server.Crucible.Frameworks.Events
{
    //
    // The WebUX editor surface for event documents.
    //
    // Same contract as the quest builder: the browser only reads and
    // writes JSON documents, and every save is re-parsed and validated by
    // EventDefinitions so the runtime's view of a document is the only
    // view there is. Start/stop are the exception — they act on the
    // running shard through EventEngine, which is why they are POST only.
    //
    public sealed class EventApi : IKestrelApi
    {
        private const string Prefix = "/api/events/";
        private const int MaxBodyBytes = 512 * 1024;
        private const int MaxNodeList = 200;

        private static readonly JsonSerializerOptions ResponseOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

        public string Name => "Event Builder API";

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
                    await WriteJson(
                        context,
                        new { ok = true, events = EventEngine.DescribeAll() });
                    return;

                case "catalog":
                    await WriteJson(context, Catalog());
                    return;

                case "entry":
                    await HandleEntryAsync(context);
                    return;

                case "save":
                    await HandleSaveAsync(context);
                    return;

                case "delete":
                    await HandleDeleteAsync(context);
                    return;

                case "start":
                    await HandleStartStopAsync(context, true);
                    return;

                case "stop":
                    await HandleStartStopAsync(context, false);
                    return;

                case "log":
                    await WriteJson(
                        context,
                        new
                        {
                            ok = true,
                            entries = EventEngine.LogSnapshot(QueryInt(context, "count", 40))
                        });
                    return;
            }

            await WriteJson(
                context,
                new { ok = false, error = "Unknown event route." });
        }

        // ============================================================
        //  READ
        // ============================================================

        private static object Catalog()
        {
            var kinds = new List<object>();

            foreach (EventActionKind kind in EventActionKinds.All)
            {
                kinds.Add(
                    new
                    {
                        id = kind.Id,
                        label = kind.Label,
                        summary = kind.Summary,
                        needsText = kind.NeedsText,
                        needsNode = kind.NeedsNode,
                        needsItem = kind.NeedsItem,
                        needsAmount = kind.NeedsAmount,
                        needsWhere = kind.NeedsWhere
                    });
            }

            var objectiveKinds = new List<object>();

            foreach (EventObjectiveKind kind in EventObjectiveKinds.All)
            {
                objectiveKinds.Add(
                    new
                    {
                        id = kind.Id,
                        label = kind.Label,
                        summary = kind.Summary,
                        needsTarget = kind.NeedsTarget,
                        needsPlace = kind.NeedsPlace,
                        needsQuest = kind.NeedsQuest
                    });
            }

            var nodes = new List<object>();

            foreach (SpawnDefinition definition in
                     JsonSpawnerEngine.Definitions.Values
                         .OrderBy(d => d.Id, StringComparer.OrdinalIgnoreCase)
                         .Take(MaxNodeList))
            {
                nodes.Add(new { id = definition.Id });
            }

            //
            // The reward and gate inputs offer definitions, not documents:
            // only a file whose kind is item or creature can be built into
            // the world. Filtering here means the editor suggests what the
            // validator will accept instead of letting the author pick a
            // quest document and read the error afterwards.
            //
            var definitions = new List<object>();

            foreach (string id in DefinitionSpawner.DefinitionIds())
            {
                if (definitions.Count >= MaxNodeList)
                {
                    break;
                }

                string definitionKind = DefinitionSpawner.DefinitionKind(id);

                if (definitionKind != "item" && definitionKind != "creature")
                {
                    continue;
                }

                definitions.Add(
                    new
                    {
                        id,
                        name = DefinitionSpawner.DefinitionName(id),
                        item = definitionKind == "item"
                    });
            }

            //
            // A quest objective names a quest document, so the editor offers
            // the documents instead of asking for an id to be typed from
            // memory.
            //
            var quests = new List<object>();

            foreach (QuestDefinition definition in QuestDefinitions.All())
            {
                if (quests.Count >= MaxNodeList)
                {
                    break;
                }

                quests.Add(
                    new
                    {
                        id = definition.Id,
                        name = definition.Name
                    });
            }

            return new
            {
                ok = true,
                kinds,
                objectiveKinds,
                nodes,
                definitions,
                quests,
                limits = new
                {
                    maxSteps = EventDefinitions.MaxSteps,
                    maxObjectives = EventObjectiveKinds.MaxObjectives,
                    maxTextLength = 1000,
                    maxDurationMinutes = 10080,
                    maxRewardAmount = EventActionKinds.MaxRewardAmount
                }
            };
        }

        private static async Task HandleEntryAsync(HttpContext context)
        {
            string id = Query(context, "id");

            if (!EventDefinitions.IsValidId(id))
            {
                await WriteJson(context, new { ok = false, error = "Invalid id." });
                return;
            }

            EventDefinition definition = EventDefinitions.Load(id);

            if (definition == null)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = $"No event document named '{id}'.",
                        isNew = true
                    });
                return;
            }

            string revision = ContentAudit.Revision(definition.FilePath);

            context.Response.Headers["X-Content-Revision"] = revision;

            await WriteJson(
                context,
                new
                {
                    ok = true,
                    id = definition.Id,
                    file = Path.GetFileName(definition.FilePath),
                    revision,
                    document = EventDefinitions.Serialize(definition),
                    issues = EventDefinitions.Validate(definition),
                    status = EventEngine.Describe(definition)
                });
        }

        // ============================================================
        //  WRITE
        // ============================================================

        private static async Task HandleSaveAsync(HttpContext context)
        {
            if (!IsPost(context))
            {
                await WriteJson(context, new { ok = false, error = "POST required." });
                return;
            }

            string body = await ReadBodyAsync(context);

            if (body == null)
            {
                await WriteJson(context, new { ok = false, error = "Body too large." });
                return;
            }

            EventDefinition definition =
                EventDefinitions.ParseDocument(body, out string id, out string error);

            if (definition == null)
            {
                await WriteJson(context, new { ok = false, error });
                return;
            }

            string file = Path.Combine(
                EventDefinitions.Directory,
                id + ".json");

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
                        error = "This event changed since it was loaded. " +
                                "Reload it before saving.",
                        revision = currentRevision
                    },
                    409);
                return;
            }

            bool existed = File.Exists(file);

            ContentAudit.Snapshot("event", id, file);

            if (!EventDefinitions.Save(definition, out List<string> issues))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Document has errors.", issues });
                return;
            }

            string revision = ContentAudit.Revision(file);

            context.Response.Headers["X-Content-Revision"] = revision;

            ContentAudit.Record(
                "event",
                id,
                existed ? "save" : "create",
                ContentAudit.Actor(context),
                currentRevision,
                revision,
                definition.Name);

            EventDefinition saved = EventDefinitions.Load(id);

            if (saved != null)
            {
                ContentRegistry.Current.Upsert(
                    EventContentSource.Describe(saved));
            }

            await WriteJson(
                context,
                new
                {
                    ok = true,
                    id,
                    revision,
                    issues = saved == null
                        ? new List<string>()
                        : EventDefinitions.Validate(saved),
                    status = saved == null ? null : EventEngine.Describe(saved)
                });
        }

        private static async Task HandleDeleteAsync(HttpContext context)
        {
            if (!IsPost(context))
            {
                await WriteJson(context, new { ok = false, error = "POST required." });
                return;
            }

            string id = Query(context, "id");

            if (!EventDefinitions.IsValidId(id))
            {
                await WriteJson(context, new { ok = false, error = "Invalid id." });
                return;
            }

            //
            // Removing a document something else names is a refactor, not
            // a delete, and removing one that is running takes its
            // placements with it. Both are reported instead.
            //
            List<string> dependants = ContentDependencies.Dependants(
                EventContentSource.Prefix + id);

            if (dependants.Count > 0)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "Event is still referenced by: " +
                                string.Join(", ", dependants) + "."
                    },
                    409);
                return;
            }

            if (EventEngine.IsRunning(id))
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "Event is running; stop it before deleting it."
                    },
                    409);
                return;
            }

            string file = Path.Combine(
                EventDefinitions.Directory,
                id + ".json");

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
                        error = "This event changed since it was loaded. " +
                                "Reload it before deleting.",
                        revision = currentRevision
                    },
                    409);
                return;
            }

            ContentAudit.Snapshot("event", id, file);

            bool deleted = EventDefinitions.Delete(id);

            if (deleted)
            {
                ContentAudit.Record(
                    "event",
                    id,
                    "delete",
                    ContentAudit.Actor(context),
                    currentRevision,
                    string.Empty,
                    "deleted");

                EventCollectionState.Remove(id);
            }

            if (deleted)
            {
                ContentRegistry.Current.Remove(
                    EventContentSource.Prefix + id);
            }

            await WriteJson(
                context,
                new
                {
                    ok = deleted,
                    error = deleted ? null : $"No event document named '{id}'."
                });
        }

        private static async Task HandleStartStopAsync(
            HttpContext context,
            bool start)
        {
            if (!IsPost(context))
            {
                await WriteJson(context, new { ok = false, error = "POST required." });
                return;
            }

            string id = Query(context, "id");

            if (!EventDefinitions.IsValidId(id))
            {
                await WriteJson(context, new { ok = false, error = "Invalid id." });
                return;
            }

            bool ok = start
                ? EventEngine.TryStart(id, IsForced(context), out string error)
                : EventEngine.TryStop(id, out error);

            EventDefinition definition = EventDefinitions.Load(id);

            await WriteJson(
                context,
                new
                {
                    ok,
                    error,
                    status = definition == null
                        ? null
                        : EventEngine.Describe(definition)
                });
        }

        // ============================================================
        //  HELPERS
        // ============================================================

        private static bool IsPost(HttpContext context)
        {
            return string.Equals(
                context.Request.Method,
                "POST",
                StringComparison.OrdinalIgnoreCase);
        }

        //
        // The activation gate's override. Absent means false, so a start that
        // does not ask to be forced is refused when the document has errors.
        //
        private static bool IsForced(HttpContext context)
        {
            string force = Query(context, "force");

            return string.Equals(force, "1", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(force, "true", StringComparison.OrdinalIgnoreCase);
        }

        private static string Query(HttpContext context, string name)
        {
            string value = context.Request.Query[name];

            return value == null ? string.Empty : value.Trim();
        }

        private static int QueryInt(HttpContext context, string name, int fallback)
        {
            string text = Query(context, name);

            return int.TryParse(text, out int value) && value > 0
                ? Math.Min(value, 200)
                : fallback;
        }

        private static async Task<string> ReadBodyAsync(HttpContext context)
        {
            using var reader = new StreamReader(
                context.Request.Body,
                Encoding.UTF8);

            var buffer = new char[MaxBodyBytes];

            int read = await reader.ReadBlockAsync(buffer, 0, buffer.Length);

            // A body that fills the buffer exactly may still have more.
            if (read == buffer.Length && await reader.ReadAsync(new char[1], 0, 1) > 0)
            {
                return null;
            }

            return new string(buffer, 0, read);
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
    }
}
