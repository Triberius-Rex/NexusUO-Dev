// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Kestrel.JournalModule
{
    //
    // The kept versions of a content document, for the four editors.
    //
    // This sits at Seer (WebSessions.LabMinimumAccess) instead of with the
    // Journal's audit trail at GameMaster, because the accounts that edit a
    // definition, a quest, an event or the tribe file are Seer, and they are
    // the ones who need a restore. The audit trail names accounts and stays one
    // rank higher; this route only reads copies of content the caller can
    // already edit.
    //
    // Two routes: "versions" lists what Saves/Crucible/history holds for one
    // document, and "version" serves one of those files unchanged, so an editor
    // can post it back to its own save route.
    //
    public sealed class HistoryApi : IKestrelApi
    {
        private const string Prefix = "/api/history/";

        private static readonly JsonSerializerOptions ResponseOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

        public string Name => "Content history";

        public bool CanHandle(string path)
        {
            return path != null &&
                   path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public async Task HandleAsync(HttpContext context, string path)
        {
            if (!string.Equals(
                    context.Request.Method,
                    "GET",
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use GET. This route only reads." },
                    405);

                return;
            }

            string route = path.Substring(Prefix.Length).Trim('/').ToLowerInvariant();

            string kind = Query(context, "kind").ToLowerInvariant();
            string id = Query(context, "id");

            if (!ContentAudit.IsKind(kind) || id.Length == 0)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "Use kind=definition|quest|event|tribe|decoration and an id."
                    },
                    404);

                return;
            }

            if (string.Equals(route, "versions", StringComparison.Ordinal))
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = true,
                        kind,
                        id,
                        versions = ContentAudit.History(kind, id)
                    });

                return;
            }

            if (string.Equals(route, "version", StringComparison.Ordinal))
            {
                string document = ContentAudit.ReadVersion(
                    kind,
                    id,
                    Query(context, "revision").ToLowerInvariant());

                if (document == null)
                {
                    await WriteJson(
                        context,
                        new
                        {
                            ok = false,
                            error = "No kept version of that document has that revision."
                        },
                        404);

                    return;
                }

                context.Response.ContentType = "application/json";
                context.Response.Headers["Cache-Control"] = "no-store";

                await context.Response.WriteAsync(document);

                return;
            }

            await WriteJson(
                context,
                new { ok = false, error = "Use versions or version." },
                404);
        }

        private static string Query(HttpContext context, string name)
        {
            string value = context.Request.Query[name];

            return value == null ? string.Empty : value.Trim();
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
