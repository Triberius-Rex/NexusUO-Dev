// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Audit;
using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Kestrel.JournalModule
{
    //
    // The read side of the content journal.
    //
    // The writes happen in ContentAudit, beside the save paths; this is
    // only the page's window onto them. It is read-only on purpose: an
    // audit trail that a web request can edit is not an audit trail.
    //
    public sealed class JournalApi : IKestrelApi
    {
        private const string Prefix = "/api/journal/";

        private static readonly JsonSerializerOptions ResponseOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

        public string Name => "Journal API";

        public bool CanHandle(string path)
        {
            return path != null &&
                   path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public async Task HandleAsync(HttpContext context, string path)
        {
            string route = path.Substring(Prefix.Length).Trim('/');

            if (string.Equals(route, "entries", StringComparison.OrdinalIgnoreCase))
            {
                int count = 100;

                if (int.TryParse(
                        context.Request.Query["count"].ToString(),
                        out int requested))
                {
                    count = Math.Clamp(requested, 1, 500);
                }

                var entries = ContentAudit.Recent(count);

                await WriteJson(
                    context,
                    new
                    {
                        ok = true,
                        count = entries.Count,
                        entries,
                        auditFile = ContentAudit.AuditPath,
                        auditDirectory = ContentAudit.RootDirectory,
                        historyDirectory = ContentAudit.HistoryDirectory
                    });
                return;
            }

            if (string.Equals(route, "panel", StringComparison.OrdinalIgnoreCase))
            {
                int count = 100;

                if (int.TryParse(
                        context.Request.Query["count"].ToString(),
                        out int requested))
                {
                    count = Math.Clamp(requested, 1, PanelAudit.MaxEntries);
                }

                var entries = PanelAudit.Recent(count);

                await WriteJson(
                    context,
                    new
                    {
                        ok = true,
                        count = entries.Count,
                        entries,
                        file = PanelAudit.FilePath,
                        rotatedFile = PanelAudit.RotatedFilePath
                    });
                return;
            }

            await WriteJson(
                context,
                new { ok = false, error = "Unknown journal route." },
                404);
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
