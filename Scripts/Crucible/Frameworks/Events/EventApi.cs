// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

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
    // view there is. Start/stop are the exception - they act on the
    // running shard through EventEngine, which is why they are POST only.
    //
    // This API used to call the engine straight from the Kestrel thread.
    // Every route now hands its world work to GameThread.Run, so a request
    // can never read or start an event while a game loop pass is halfway
    // through the same collection. The web thread keeps what is safe
    // there: request parsing, the revision check against the file, and
    // the response.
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
                    await HandleListAsync(context);
                    return;

                case "catalog":
                    await HandleCatalogAsync(context);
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
                    await HandleLogAsync(context);
                    return;
            }

            await WriteJson(
                context,
                new { ok = false, error = "Unknown event route." });
        }

        // ============================================================
        //  READ
        // ============================================================

        private static async Task HandleListAsync(HttpContext context)
        {
            Payload payload = await GameThread.Run(
                () => new Payload
                {
                    Body = new
                    {
                        ok = true,
                        events = EventEngine.DescribeAll()
                    }
                });

            await RespondAsync(context, payload);
        }

        private static async Task HandleCatalogAsync(HttpContext context)
        {
            Payload payload = await GameThread.Run(
                () => new Payload { Body = Catalog() });

            await RespondAsync(context, payload);
        }

        //
        // The editor's palette: step and objective kinds, spawn nodes,
        // definitions and quest documents. Every one of those comes from a
        // live registry, so the whole build runs on the game thread.
        //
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
                        optionalText = kind.OptionalText,
                        needsNode = kind.NeedsNode,
                        needsItem = kind.NeedsItem,
                        needsAmount = kind.NeedsAmount,
                        needsWhere = kind.NeedsWhere,
                        needsEvent = kind.NeedsEvent,
                        needsEvents = kind.NeedsEvents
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

            //
            // A run step names another event document, so the editor offers
            // the event ids instead of asking for one to be typed from memory.
            //
            var events = new List<object>();

            foreach (EventDefinition definition in EventDefinitions.All())
            {
                if (events.Count >= MaxNodeList)
                {
                    break;
                }

                events.Add(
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
                events,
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

            Payload payload = await GameThread.Run(() => ReadEntry(id));

            await RespondAsync(context, payload);
        }

        private static Payload ReadEntry(string id)
        {
            EventDefinition definition = EventDefinitions.Load(id);

            if (definition == null)
            {
                return new Payload
                {
                    Body = new
                    {
                        ok = false,
                        error = $"No event document named '{id}'.",
                        isNew = true
                    }
                };
            }

            string revision = ContentAudit.Revision(definition.FilePath);

            return new Payload
            {
                Revision = revision,
                Body = new
                {
                    ok = true,
                    id = definition.Id,
                    file = Path.GetFileName(definition.FilePath),
                    revision,
                    document = EventDefinitions.Serialize(definition),
                    issues = EventDefinitions.Validate(definition),
                    status = EventEngine.Describe(definition)
                }
            };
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
            string actor = ContentAudit.Actor(context);

            Payload payload = await GameThread.Run(
                () => SaveEvent(definition, id, file, existed, currentRevision, actor));

            await RespondAsync(context, payload);
        }

        //
        // The write, its audit line and the registry entry are one step on
        // the game thread. A save followed by a reload cannot be split by a
        // tick that reads the document in between.
        //
        private static Payload SaveEvent(
            EventDefinition definition,
            string id,
            string file,
            bool existed,
            string currentRevision,
            string actor)
        {
            if (EventEngine.IsRunning(id))
            {
                return new Payload
                {
                    Status = 409,
                    Body = new
                    {
                        ok = false,
                        error = "Event is running; stop it before saving it."
                    }
                };
            }

            ContentAudit.Snapshot("event", id, file);

            if (!EventDefinitions.Save(definition, out List<string> issues))
            {
                return new Payload
                {
                    Body = new
                    {
                        ok = false,
                        error = "Document has errors.",
                        issues
                    }
                };
            }

            string revision = ContentAudit.Revision(file);

            ContentAudit.Record(
                "event",
                id,
                existed ? "save" : "create",
                actor,
                currentRevision,
                revision,
                definition.Name);

            EventDefinition saved = EventDefinitions.Load(id);

            if (saved != null)
            {
                ContentRegistry.Current.Upsert(
                    EventContentSource.Describe(saved));
            }

            return new Payload
            {
                Revision = revision,
                Body = new
                {
                    ok = true,
                    id,
                    revision,
                    issues = saved == null
                        ? new List<string>()
                        : EventDefinitions.Validate(saved),
                    status = saved == null ? null : EventEngine.Describe(saved)
                }
            };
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

            string file = Path.Combine(
                EventDefinitions.Directory,
                id + ".json");

            string expectedRevision =
                ContentAudit.ExpectedRevision(context);

            string actor = ContentAudit.Actor(context);

            Payload payload = await GameThread.Run(
                () => DeleteEvent(id, file, expectedRevision, actor));

            await RespondAsync(context, payload);
        }

        private static Payload DeleteEvent(
            string id,
            string file,
            string expectedRevision,
            string actor)
        {
            //
            // Removing a document something else names is a refactor, not
            // a delete, and removing one that is running takes its
            // placements with it. Both are reported instead.
            //
            List<string> dependants = ContentDependencies.Dependants(
                EventContentSource.Prefix + id);

            if (dependants.Count > 0)
            {
                return new Payload
                {
                    Status = 409,
                    Body = new
                    {
                        ok = false,
                        error = "Event is still referenced by: " +
                                string.Join(", ", dependants) + "."
                    }
                };
            }

            if (EventEngine.IsRunning(id))
            {
                return new Payload
                {
                    Status = 409,
                    Body = new
                    {
                        ok = false,
                        error = "Event is running; stop it before deleting it."
                    }
                };
            }

            if (!ContentAudit.Matches(
                    file,
                    expectedRevision,
                    out string currentRevision))
            {
                return new Payload
                {
                    Status = 409,
                    Body = new
                    {
                        ok = false,
                        error = "This event changed since it was loaded. " +
                                "Reload it before deleting.",
                        revision = currentRevision
                    }
                };
            }

            ContentAudit.Snapshot("event", id, file);

            bool deleted = EventDefinitions.Delete(id);

            if (deleted)
            {
                ContentAudit.Record(
                    "event",
                    id,
                    "delete",
                    actor,
                    currentRevision,
                    string.Empty,
                    "deleted");

                EventCollectionState.Remove(id);
                EventAwards.Remove(id);
                EventRewardHolds.Remove(id);
                EventRewardPayouts.Remove(id);

                ContentRegistry.Current.Remove(
                    EventContentSource.Prefix + id);
            }

            return new Payload
            {
                Body = new
                {
                    ok = deleted,
                    error = deleted ? null : $"No event document named '{id}'."
                }
            };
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

            bool force = IsForced(context);

            Payload payload = await GameThread.Run(
                () => StartOrStop(id, start, force));

            await RespondAsync(context, payload);
        }

        //
        // The only route that changes the world while players are in it:
        // it builds creatures, moves them and starts timers. It runs on
        // the game thread or it does not run.
        //
        private static Payload StartOrStop(string id, bool start, bool force)
        {
            bool ok = start
                ? EventEngine.TryStart(id, force, out string error)
                : EventEngine.TryStop(id, out error);

            EventDefinition definition = EventDefinitions.Load(id);

            return new Payload
            {
                Body = new
                {
                    ok,
                    error,
                    status = definition == null
                        ? null
                        : EventEngine.Describe(definition)
                }
            };
        }

        private static async Task HandleLogAsync(HttpContext context)
        {
            int count = QueryInt(context, "count", 40);

            Payload payload = await GameThread.Run(
                () => new Payload
                {
                    Body = new
                    {
                        ok = true,
                        entries = EventEngine.LogSnapshot(count)
                    }
                });

            await RespondAsync(context, payload);
        }

        // ============================================================
        //  HELPERS
        // ============================================================

        private static async Task RespondAsync(HttpContext context, Payload payload)
        {
            if (!string.IsNullOrEmpty(payload.Revision))
            {
                context.Response.Headers["X-Content-Revision"] = payload.Revision;
            }

            await WriteJson(context, payload.Body, payload.Status);
        }

        //
        // One reply built on the game thread. Body is an anonymous object,
        // which is safe to serialise from the web thread afterwards: it is
        // a copy, not a reference into a live collection.
        //
        private sealed class Payload
        {
            public int Status { get; set; } = 200;

            public string Revision { get; set; } = string.Empty;

            public object Body { get; set; }
        }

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
