// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Tribes
{
    //
    // The WebUX surface for the tribe tool.
    //
    // Same contract as the other builders: the browser reads a snapshot
    // and posts back a whole document, and the server validates it the
    // way the loader will before anything lands on disk. There is no
    // incremental edit route, so two tabs cannot interleave half a file
    // between them.
    //
    // The tribe table is read by every creature that looks for an enemy,
    // so the save, its reload and the snapshot the page shows are one
    // hand-off to GameThread.Run. A reload used to run on the Kestrel
    // thread and could swap the table under a spawn tick.
    //
    public sealed class TribeToolsApi : IKestrelApi
    {
        private const string Prefix = "/api/tribes/";

        private const int MaxBodyBytes = 128 * 1024;

        private static readonly JsonSerializerOptions ResponseOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

        public string Name => "Tribe Tools API";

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
                case "state":
                    await HandleStateAsync(context);
                    return;

                case "save":
                    await HandleSaveAsync(context);
                    return;

                case "reload":
                    await HandleReloadAsync(context);
                    return;
            }

            await WriteJson(context, new { ok = false, error = "Unknown tribe route." });
        }

        private static async Task HandleStateAsync(HttpContext context)
        {
            Payload payload = await GameThread.Run(
                () => new Payload { Body = new { ok = true, state = TribeEditor.Describe() } });

            await RespondAsync(context, payload);
        }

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
                await WriteJson(
                    context,
                    new { ok = false, error = "Document too large." });
                return;
            }

            TribeDocument document = TribeEditor.Parse(body, out string error);

            if (document == null)
            {
                await WriteJson(context, new { ok = false, error });
                return;
            }

            string path = TribeEditor.FilePath;

            string expectedRevision =
                ContentAudit.ExpectedRevision(context);

            if (!ContentAudit.Matches(
                    path,
                    expectedRevision,
                    out string currentRevision))
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "The tribe file changed since it was loaded. " +
                                "Reload it before saving.",
                        revision = currentRevision
                    },
                    409);
                return;
            }

            bool existed = File.Exists(path);
            string actor = ContentAudit.Actor(context);

            Payload payload = await GameThread.Run(
                () => SaveTribe(document, path, existed, currentRevision, actor));

            await RespondAsync(context, payload);
        }

        private static Payload SaveTribe(
            TribeDocument document,
            string path,
            bool existed,
            string currentRevision,
            string actor)
        {
            ContentAudit.Snapshot("tribe", "tribes", path);

            if (!TribeEditor.Save(document, out List<string> issues))
            {
                return new Payload
                {
                    Body = new
                    {
                        ok = false,
                        error = "The tribe file was not written.",
                        issues
                    }
                };
            }

            string revision = ContentAudit.Revision(path);

            ContentAudit.Record(
                "tribe",
                "tribes",
                existed ? "save" : "create",
                actor,
                currentRevision,
                revision,
                document.Groups.Count + " group(s)");

            return new Payload
            {
                Revision = revision,
                Body = new
                {
                    ok = true,
                    revision,
                    state = TribeEditor.Describe()
                }
            };
        }

        private static async Task HandleReloadAsync(HttpContext context)
        {
            if (!IsPost(context))
            {
                await WriteJson(context, new { ok = false, error = "POST required." });
                return;
            }

            Payload payload = await GameThread.Run(
                () =>
                {
                    TribeRegistry.Reload();

                    return new Payload
                    {
                        Body = new { ok = true, state = TribeEditor.Describe() }
                    };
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

            await WriteJson(context, payload.Body);
        }

        private sealed class Payload
        {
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
