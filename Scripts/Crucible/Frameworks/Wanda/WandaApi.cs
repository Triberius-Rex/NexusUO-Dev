// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Wanda
{
    //
    // /api/wanda/* - the WebUX surface for decoration scenes saved by the
    // Wanda plugin.
    //
    // The host gates this prefix at WebSessions.LabMinimumAccess in
    // KestrelHost.RequiredAccess, beside the other Creation prefixes.
    // HandleAsync repeats that check so the endpoint is not open if it is
    // ever reached another way; both stay.
    //
    // The upload is the gate for the whole feature: the plugin itself checks
    // no access level, and a scene only reaches the world after a Seer
    // account uploads it here. The document is validated by WandaScenes
    // before anything is written, the file name comes from the checkable id,
    // and the stored copy is written by the shard, never copied from the
    // request.
    //
    // list, save and delete work on files under Encyclopedia/decorations and
    // the audit log. place and remove change the world, so they reach
    // WandaPlacements through GameThread.Run; list reads the placement state
    // there too, and save and delete refuse while the scene is placed.
    //
    public sealed class WandaApi : IKestrelApi
    {
        private const string Prefix = "/api/wanda/";

        // The envelope around the document: { "id": ..., "name": ..., "document": ... }.
        private const int MaxBodyBytes = 1024 * 1024;

        // The Wanda file itself. 2000 items in Wanda's own layout are about
        // 250 KB, so this leaves room for a hand edit without accepting a
        // POST of any size.
        private const int MaxDocumentChars = 512 * 1024;

        private static readonly JsonSerializerOptions ResponseOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

        public string Name => "Wanda Scene API";

        public bool CanHandle(string path)
        {
            return path != null &&
                   path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public async Task HandleAsync(HttpContext context, string path)
        {
            WebSession session = WebSessions.FromRequest(context);

            if (session == null ||
                session.AccessLevel < WebSessions.LabMinimumAccess)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "This account does not have " +
                                WebSessions.LabMinimumAccess +
                                " access."
                    },
                    403);

                return;
            }

            string route = path.Substring(Prefix.Length).Trim('/').ToLowerInvariant();

            switch (route)
            {
                case "list":
                    await HandleListAsync(context);
                    return;

                case "save":
                    await HandleSaveAsync(context);
                    return;

                case "delete":
                    await HandleDeleteAsync(context);
                    return;

                case "place":
                    await HandlePlaceAsync(context);
                    return;

                case "remove":
                    await HandleRemoveAsync(context);
                    return;

                case "document":
                    await HandleDocumentAsync(context);
                    return;
            }

            await WriteJson(context, new { ok = false, error = "Unknown wanda route." }, 404);
        }

        // ============================================================
        //  READ
        // ============================================================

        private static async Task HandleListAsync(HttpContext context)
        {
            if (!IsGet(context))
            {
                await WriteJson(context, new { ok = false, error = "Use GET." }, 405);
                return;
            }

            //
            // The scene list is read on the game thread because each row
            // carries its placement state, and WandaPlacements lives with
            // the world. The list is small enough that the hand-off costs
            // nothing measurable.
            //
            object body = await GameThread.Run<object>(() =>
            {
                List<WandaScene> scenes = WandaScenes.All();

                Dictionary<string, WandaPlacementInfo> placed =
                    WandaPlacements.Overview();

                var rows = new List<object>();

                foreach (WandaScene scene in scenes)
                {
                    object placement = null;

                    if (placed.TryGetValue(scene.Id, out WandaPlacementInfo info))
                    {
                        placement = new
                        {
                            state = info.State,
                            scheduled = info.Scheduled,
                            start = info.Start,
                            end = info.End,
                            items = info.Items,
                            placedBy = info.PlacedBy,
                            placedAt = info.PlacedAt
                        };
                    }

                    rows.Add(new
                    {
                        id = scene.Id,
                        name = scene.Name,
                        items = scene.Items.Count,
                        facets = WandaScenes.Facets(scene),
                        uploadedAt = scene.UploadedAt,
                        uploadedBy = scene.UploadedBy,
                        revision = ContentAudit.Revision(scene.FilePath),
                        placement
                    });
                }

                return new
                {
                    ok = true,
                    scenes = rows
                };
            });

            await WriteJson(context, body);
        }

        //
        // GET /api/wanda/document?id=<id> returns the stored file exactly as
        // the shard wrote it, for the page's viewer. Read-only and file-only,
        // so it stays on the web thread.
        //
        private static async Task HandleDocumentAsync(HttpContext context)
        {
            if (!IsGet(context))
            {
                await WriteJson(context, new { ok = false, error = "Use GET." }, 405);
                return;
            }

            string id = Query(context, "id").ToLowerInvariant();

            if (!WandaScenes.IsValidId(id))
            {
                await WriteJson(context, new { ok = false, error = "Invalid id." }, 400);
                return;
            }

            string file = WandaScenes.PathOf(id);

            if (!File.Exists(file))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = $"No decoration scene named '{id}'." },
                    404);

                return;
            }

            string document;

            try
            {
                document = File.ReadAllText(file);
            }
            catch (IOException ex)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "The scene could not be read: " + ex.Message },
                    500);

                return;
            }
            catch (UnauthorizedAccessException ex)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "The scene could not be read: " + ex.Message },
                    500);

                return;
            }

            WandaScene scene = WandaScenes.Load(id);

            await WriteJson(
                context,
                new
                {
                    ok = true,
                    id,
                    name = scene == null ? id : scene.Name,
                    revision = ContentAudit.Revision(file),
                    document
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

            string body = await ReadBodyAsync(context, MaxBodyBytes);

            if (body == null)
            {
                await WriteJson(context, new { ok = false, error = "Body too large." }, 413);
                return;
            }

            string id;
            string name;
            string documentText;

            if (!TryReadEnvelope(body, out id, out name, out documentText, out string error))
            {
                await WriteJson(context, new { ok = false, error }, 400);
                return;
            }

            if (documentText.Length > MaxDocumentChars)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "The document is larger than " +
                                (MaxDocumentChars / 1024) + " KB."
                    },
                    413);

                return;
            }

            if (!WandaScenes.TryParse(documentText, out List<WandaItem> items, out error) ||
                !WandaScenes.Validate(items, out error))
            {
                await WriteJson(context, new { ok = false, error }, 400);
                return;
            }

            if (name.Length == 0)
            {
                name = id;
            }

            if (name.Length > WandaScenes.MaxNameLength)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "The name is longer than " +
                                WandaScenes.MaxNameLength + " characters."
                    },
                    400);

                return;
            }

            if (await GameThread.Run(() => WandaPlacements.IsPlaced(id)))
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "This scene is placed in the world. " +
                                "Remove it before uploading a new version."
                    },
                    409);

                return;
            }

            string file = WandaScenes.PathOf(id);
            string expectedRevision = ContentAudit.ExpectedRevision(context);

            if (!ContentAudit.Matches(file, expectedRevision, out string currentRevision))
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "A scene with this id " +
                                (File.Exists(file)
                                    ? "changed or already exists. Reload the list and try again."
                                    : "does not exist, but a revision was sent."),
                        revision = currentRevision
                    },
                    409);

                return;
            }

            bool existed = File.Exists(file);
            string actor = ContentAudit.Actor(context);

            if (existed)
            {
                ContentAudit.Snapshot("decoration", id, file);
            }

            var scene = new WandaScene
            {
                Id = id,
                Name = name,
                UploadedAt = DateTime.UtcNow.ToString(
                    "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    CultureInfo.InvariantCulture),
                UploadedBy = actor,
                Items = items
            };

            string saveError = null;

            try
            {
                WandaScenes.Save(scene);
            }
            catch (IOException ex)
            {
                saveError = ex.Message;
            }
            catch (UnauthorizedAccessException ex)
            {
                saveError = ex.Message;
            }

            if (saveError != null)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "The scene could not be written: " + saveError },
                    500);

                return;
            }

            string revision = ContentAudit.Revision(file);

            ContentAudit.Record(
                "decoration",
                id,
                existed ? "save" : "create",
                actor,
                currentRevision,
                revision,
                name);

            context.Response.Headers["X-Content-Revision"] = revision;

            await WriteJson(
                context,
                new
                {
                    ok = true,
                    id = scene.Id,
                    name = scene.Name,
                    items = scene.Items.Count,
                    facets = WandaScenes.Facets(scene),
                    revision
                });
        }

        private static async Task HandleDeleteAsync(HttpContext context)
        {
            if (!IsPost(context))
            {
                await WriteJson(context, new { ok = false, error = "POST required." });
                return;
            }

            string id = Query(context, "id").ToLowerInvariant();

            if (!WandaScenes.IsValidId(id))
            {
                await WriteJson(context, new { ok = false, error = "Invalid id." }, 400);
                return;
            }

            string file = WandaScenes.PathOf(id);

            if (!File.Exists(file))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = $"No decoration scene named '{id}'." },
                    404);

                return;
            }

            string expectedRevision = ContentAudit.ExpectedRevision(context);

            if (!ContentAudit.Matches(file, expectedRevision, out string currentRevision))
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "This scene changed since the list was loaded. Reload it before deleting.",
                        revision = currentRevision
                    },
                    409);

                return;
            }

            string actor = ContentAudit.Actor(context);

            if (await GameThread.Run(() => WandaPlacements.IsPlaced(id)))
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "This scene is placed in the world. " +
                                "Remove it before deleting it."
                    },
                    409);

                return;
            }

            WandaScene scene = WandaScenes.Load(id);

            ContentAudit.Snapshot("decoration", id, file);

            bool deleted;

            try
            {
                deleted = WandaScenes.Delete(id);
            }
            catch (IOException ex)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "The scene could not be deleted: " + ex.Message },
                    500);

                return;
            }

            if (deleted)
            {
                ContentAudit.Record(
                    "decoration",
                    id,
                    "delete",
                    actor,
                    currentRevision,
                    String.Empty,
                    scene == null ? id : scene.Name);
            }

            await WriteJson(
                context,
                new
                {
                    ok = deleted,
                    error = deleted ? null : $"No decoration scene named '{id}'."
                });
        }

        //
        // POST /api/wanda/place
        // Body: { "id": "...", "start": "", "end": "" } where start and end
        // are UTC timestamps (the page sends ISO from a local picker). Both
        // empty places the scene now and keeps it until remove; both set
        // schedules the window and removes the items when it ends.
        //
        private static async Task HandlePlaceAsync(HttpContext context)
        {
            if (!IsPost(context))
            {
                await WriteJson(context, new { ok = false, error = "POST required." });
                return;
            }

            string body = await ReadBodyAsync(context, MaxBodyBytes);

            if (body == null)
            {
                await WriteJson(context, new { ok = false, error = "Body too large." }, 413);
                return;
            }

            if (!TryReadPlaceRequest(
                    body,
                    out string id,
                    out string startText,
                    out string endText,
                    out string error))
            {
                await WriteJson(context, new { ok = false, error }, 400);
                return;
            }

            bool scheduled = startText.Length > 0 || endText.Length > 0;
            DateTime startUtc = DateTime.MinValue;
            DateTime endUtc = DateTime.MinValue;

            if (scheduled)
            {
                if (startText.Length == 0 || endText.Length == 0)
                {
                    await WriteJson(
                        context,
                        new
                        {
                            ok = false,
                            error = "A scheduled placement needs a start and an end."
                        },
                        400);

                    return;
                }

                if (!WandaPlacements.TryParseUtc(startText, out startUtc) ||
                    !WandaPlacements.TryParseUtc(endText, out endUtc))
                {
                    await WriteJson(
                        context,
                        new
                        {
                            ok = false,
                            error = "The start or end is not a valid date and time."
                        },
                        400);

                    return;
                }
            }

            string actor = ContentAudit.Actor(context);

            (int status, object reply) = await GameThread.Run(
                () => PlaceScene(id, actor, scheduled, startUtc, endUtc));

            await WriteJson(context, reply, status);
        }

        private static (int Status, object Body) PlaceScene(
            string id,
            string actor,
            bool scheduled,
            DateTime startUtc,
            DateTime endUtc)
        {
            if (!WandaScenes.IsValidId(id))
            {
                return (400, new { ok = false, error = "Invalid id." });
            }

            if (WandaPlacements.IsPlaced(id))
            {
                return (
                    409,
                    new
                    {
                        ok = false,
                        error = $"Scene '{id}' is already placed. Remove it first."
                    });
            }

            if (!WandaPlacements.TryPlace(
                    id,
                    actor,
                    scheduled,
                    startUtc,
                    endUtc,
                    out string error,
                    out int placed))
            {
                int status = error != null && error.StartsWith("No decoration scene", StringComparison.Ordinal)
                    ? 404
                    : 400;

                return (status, new { ok = false, error });
            }

            WandaPlacementInfo info = WandaPlacements.Describe(id);

            Console.WriteLine(
                $"[WandaApi] {actor} placed scene '{id}' ({placed} item(s)).");

            return (
                200,
                new
                {
                    ok = true,
                    id,
                    placed,
                    placement = info,
                    message = placed > 0
                        ? $"Placed {placed} item(s) of '{id}' in the world."
                        : $"Scheduled '{id}'. The items go in at the start and " +
                          "remove themselves at the end."
                });
        }

        //
        // POST /api/wanda/remove?id=<id> removes the placed items and drops
        // the placement. A scheduled scene that has not opened yet is
        // cancelled the same way.
        //
        private static async Task HandleRemoveAsync(HttpContext context)
        {
            if (!IsPost(context))
            {
                await WriteJson(context, new { ok = false, error = "POST required." });
                return;
            }

            string id = Query(context, "id").ToLowerInvariant();

            if (!WandaScenes.IsValidId(id))
            {
                await WriteJson(context, new { ok = false, error = "Invalid id." }, 400);
                return;
            }

            string actor = ContentAudit.Actor(context);

            (int status, object reply) = await GameThread.Run(
                () => RemoveScene(id, actor));

            await WriteJson(context, reply, status);
        }

        private static (int Status, object Body) RemoveScene(string id, string actor)
        {
            if (!WandaPlacements.TryRemove(id, out string error, out int removed))
            {
                int status = error != null && error.Contains("is not placed")
                    ? 404
                    : 400;

                return (status, new { ok = false, error });
            }

            Console.WriteLine(
                $"[WandaApi] {actor} removed scene '{id}' ({removed} item(s)).");

            return (
                200,
                new
                {
                    ok = true,
                    id,
                    removed,
                    message = $"Removed {removed} item(s) of '{id}' from the world."
                });
        }

        // ============================================================
        //  HELPERS
        // ============================================================

        //
        // The place body is { "id": "...", "start": "...", "end": "..." }.
        // start and end are optional; a missing or empty pair places the
        // scene now with no expiry.
        //
        private static bool TryReadPlaceRequest(
            string body,
            out string id,
            out string start,
            out string end,
            out string error)
        {
            id = String.Empty;
            start = String.Empty;
            end = String.Empty;
            error = null;

            try
            {
                using JsonDocument envelope =
                    JsonDocument.Parse(
                        body,
                        new JsonDocumentOptions { AllowTrailingCommas = true });

                JsonElement root = envelope.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    error = "Send one JSON object with id, start and end.";
                    return false;
                }

                id = StringOf(root, "id").Trim().ToLowerInvariant();
                start = StringOf(root, "start").Trim();
                end = StringOf(root, "end").Trim();

                if (!WandaScenes.IsValidId(id))
                {
                    error = "id must be 2-64 characters of a-z, 0-9, '-' or '_'.";
                    return false;
                }

                return true;
            }
            catch (JsonException ex)
            {
                error = "The request is not valid JSON: " + ex.Message;
                return false;
            }
        }

        //
        // The POST body is { "id": "...", "name": "...", "document": "..." }
        // where document is the text of the file Wanda saved. The id is
        // lowered and trimmed; the name is optional.
        //
        private static bool TryReadEnvelope(
            string body,
            out string id,
            out string name,
            out string documentText,
            out string error)
        {
            id = String.Empty;
            name = String.Empty;
            documentText = null;
            error = null;

            try
            {
                using JsonDocument envelope =
                    JsonDocument.Parse(
                        body,
                        new JsonDocumentOptions { AllowTrailingCommas = true });

                JsonElement root = envelope.RootElement;

                if (root.ValueKind != JsonValueKind.Object)
                {
                    error = "Send one JSON object with id, name and document.";
                    return false;
                }

                id = StringOf(root, "id").Trim().ToLowerInvariant();
                name = StringOf(root, "name").Trim();

                if (!root.TryGetProperty("document", out JsonElement document) ||
                    document.ValueKind != JsonValueKind.String)
                {
                    error = "The request has no document text. Send the file Wanda saved as document.";
                    return false;
                }

                documentText = document.GetString();

                if (!WandaScenes.IsValidId(id))
                {
                    error = "id must be 2-64 characters of a-z, 0-9, '-' or '_'.";
                    return false;
                }

                return true;
            }
            catch (JsonException ex)
            {
                error = "The request is not valid JSON: " + ex.Message;
                return false;
            }
        }

        private static string StringOf(JsonElement obj, string name)
        {
            foreach (JsonProperty property in obj.EnumerateObject())
            {
                if (String.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind == JsonValueKind.String)
                    {
                        return property.Value.GetString() ?? String.Empty;
                    }

                    if (property.Value.ValueKind == JsonValueKind.Null)
                    {
                        return String.Empty;
                    }
                }
            }

            return String.Empty;
        }

        private static bool IsGet(HttpContext context)
        {
            return String.Equals(
                context.Request.Method,
                "GET",
                StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPost(HttpContext context)
        {
            return String.Equals(
                context.Request.Method,
                "POST",
                StringComparison.OrdinalIgnoreCase);
        }

        private static string Query(HttpContext context, string name)
        {
            string value = context.Request.Query[name];

            return value == null ? String.Empty : value.Trim();
        }

        private static async Task<string> ReadBodyAsync(HttpContext context, int maxChars)
        {
            using var reader = new StreamReader(
                context.Request.Body,
                Encoding.UTF8);

            var buffer = new char[maxChars];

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
