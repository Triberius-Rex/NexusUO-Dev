// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server;
using Server.Crucible.Audit;
using Server.Crucible.Frameworks.Agent;
using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Kestrel.Backups
{
    //
    // /api/backups/* - the kept copies and the queued restore.
    //
    // Owner only, for the same reason as the config page: a restore replaces
    // Saves/ at the next start, which is the whole world.
    //
    // Three routes. "list" answers the kept folders and the three world slots.
    // "keep" copies the live world into Backups/Kept with a reason in the name.
    // "restore" queues a restore; it cannot run while this process holds the
    // world, so it runs at the next start.
    //
    public sealed class BackupApi : IKestrelApi
    {
        private const string Prefix = "/api/backups/";

        private static readonly JsonSerializerOptions Options =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            };

        public string Name => "Backups API";

        public bool CanHandle(string path)
        {
            return path != null &&
                   path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public async Task HandleAsync(HttpContext context, string path)
        {
            WebSession session = WebSessions.FromRequest(context);

            if (session == null)
            {
                await AgentHttp.WriteAsync(
                    context,
                    new { ok = false, error = "Not signed in.", login = "/login" },
                    401);

                return;
            }

            if (session.AccessLevel < WebSessions.OwnerMinimumAccess)
            {
                await AgentHttp.WriteAsync(
                    context,
                    new
                    {
                        ok = false,
                        error = "This route needs an Owner account.",
                        login = "/login"
                    },
                    403);

                return;
            }

            string route = path.Substring(Prefix.Length).Trim('/').ToLowerInvariant();

            if (String.Equals(route, "list", StringComparison.Ordinal))
            {
                if (!AgentHttp.Is(context, "GET"))
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "Use GET to read the list." },
                        405);

                    return;
                }

                await AgentHttp.WriteAsync(
                    context,
                    new
                    {
                        ok = true,
                        kept = BackupStore.Kept(),
                        restorable = BackupStore.Restorable(),
                        pending = BackupStore.HasPendingRestore
                    });

                return;
            }

            if (String.Equals(route, "keep", StringComparison.Ordinal))
            {
                if (!AgentHttp.Is(context, "POST"))
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "Use POST to keep a copy." },
                        405);

                    return;
                }

                string body = await AgentHttp.ReadBodyAsync(context);

                if (body == null)
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "The request is too long." },
                        413);

                    return;
                }

                string reason = ReadReason(body);
                string kept = String.IsNullOrEmpty(reason)
                    ? null
                    : BackupStore.Keep(reason);

                PanelAudit.Record(
                    session.Username,
                    Address(context),
                    "POST",
                    "/api/backups/keep",
                    kept == null ? "failed" : "ok",
                    "keep: " + (reason ?? String.Empty));

                if (kept == null)
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "The copy was not made. The console says why." },
                        400);

                    return;
                }

                await AgentHttp.WriteAsync(
                    context,
                    new { ok = true, folder = kept, message = "Kept " + kept + "." });

                return;
            }

            if (String.Equals(route, "restore", StringComparison.Ordinal))
            {
                if (!AgentHttp.Is(context, "POST"))
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "Use POST to queue a restore." },
                        405);

                    return;
                }

                string body = await AgentHttp.ReadBodyAsync(context);

                if (body == null)
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "The request is too long." },
                        413);

                    return;
                }

                string folder = ReadFolder(body);
                string queued = BackupStore.Queue(folder, out string error);

                PanelAudit.Record(
                    session.Username,
                    Address(context),
                    "POST",
                    "/api/backups/restore",
                    queued == null ? "refused" : "ok",
                    "restore: " + (folder ?? String.Empty));

                if (queued == null)
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error },
                        400);

                    return;
                }

                await AgentHttp.WriteAsync(
                    context,
                    new
                    {
                        ok = true,
                        folder = queued,
                        message = "Restore of " + queued + " is queued. It runs " +
                                  "before the next world load; the world in use " +
                                  "is kept first."
                    });

                return;
            }

            await AgentHttp.WriteAsync(
                context,
                new { ok = false, error = "Unknown backups endpoint." },
                404);
        }

        private static string Address(HttpContext context)
        {
            return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        }

        private static string ReadFolder(string body)
        {
            try
            {
                BackupRequest request = JsonSerializer.Deserialize<BackupRequest>(
                    body,
                    Options);

                return request?.Folder?.Trim();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string ReadReason(string body)
        {
            try
            {
                BackupRequest request = JsonSerializer.Deserialize<BackupRequest>(
                    body,
                    Options);

                return request?.Reason?.Trim();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private sealed class BackupRequest
        {
            public string Folder { get; set; }

            public string Reason { get; set; }
        }
    }
}
