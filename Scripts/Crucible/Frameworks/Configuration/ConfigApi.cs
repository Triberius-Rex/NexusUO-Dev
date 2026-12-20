// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Audit;
using Server.Crucible.Frameworks.Agent;
using Server.Crucible.Kestrel;

//
// The namespace is Configuration, not Config: a namespace called
// Server.Crucible.Frameworks.Config would shadow Server.Config for every
// file under Server.Crucible.Frameworks, and Config.Get would stop
// resolving there.
//
namespace Server.Crucible.Frameworks.Configuration
{
    //
    // /api/config/* - the Owner-only config page.
    //
    // KestrelHost.RequiredAccess puts /config and /api/config/ at
    // WebSessions.OwnerMinimumAccess before a request reaches here. The level
    // is checked again below, so a change to the prefix in the host cannot
    // turn this into an open page.
    //
    // Two routes. "files" lists every .cfg file with its keys, the comment
    // above each key and the '@' state. "save" changes one value on one line;
    // ConfigEditor keeps every other byte and copies the file to
    // Config/Backups first.
    //
    public sealed class ConfigApi : IKestrelApi
    {
        private const string Prefix = "/api/config/";

        private static readonly JsonSerializerOptions Options =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            };

        public string Name => "Config API";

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
                        error = "This page needs an Owner account.",
                        login = "/login"
                    },
                    403);

                return;
            }

            string route = path.Substring(Prefix.Length).Trim('/').ToLowerInvariant();

            if (String.Equals(route, "files", StringComparison.Ordinal))
            {
                if (!AgentHttp.Is(context, "GET"))
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "Use GET to read the files." },
                        405);

                    return;
                }

                await AgentHttp.WriteAsync(context, Read());

                return;
            }

            if (String.Equals(route, "save", StringComparison.Ordinal))
            {
                if (!AgentHttp.Is(context, "POST"))
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "Use POST to save a value." },
                        405);

                    return;
                }

                await SaveAsync(context);

                return;
            }

            await AgentHttp.WriteAsync(
                context,
                new { ok = false, error = "Unknown config endpoint." },
                404);
        }

        private static object Read()
        {
            var files = new List<object>();
            int editableFiles = 0;
            int lockedFiles = 0;
            int editableKeys = 0;
            int lockedKeys = 0;

            foreach (ConfigDocument document in ConfigEditor.Read())
            {
                if (document.Editable)
                {
                    editableFiles++;
                }
                else
                {
                    lockedFiles++;
                }

                var values = new List<object>();

                foreach (ConfigValue value in document.Values)
                {
                    if (value.Editable)
                    {
                        editableKeys++;
                    }
                    else
                    {
                        lockedKeys++;
                    }

                    values.Add(
                        new
                        {
                            key = value.Key,
                            fullKey = value.FullKey,
                            value = value.Value,
                            useDefault = value.UseDefault,
                            help = value.Help,
                            editable = value.Editable,
                            reason = value.Reason
                        });
                }

                files.Add(
                    new
                    {
                        path = document.Path,
                        scope = document.Scope,
                        editable = document.Editable,
                        reason = document.Reason,
                        count = document.Count,
                        values
                    });
            }

            return new
            {
                ok = true,
                editableFiles,
                lockedFiles,
                editableKeys,
                lockedKeys,
                files
            };
        }

        private static async Task SaveAsync(HttpContext context)
        {
            string body = await AgentHttp.ReadBodyAsync(context);

            if (body == null)
            {
                await AgentHttp.WriteAsync(
                    context,
                    new { ok = false, error = "The request is too long." },
                    413);

                return;
            }

            ConfigSaveRequest request = null;

            try
            {
                request = JsonSerializer.Deserialize<ConfigSaveRequest>(
                    body,
                    Options);
            }
            catch (JsonException)
            {
                request = null;
            }

            if (request == null)
            {
                await AgentHttp.WriteAsync(
                    context,
                    new { ok = false, error = "The request is not readable." },
                    400);

                return;
            }

            string error;

            if (!ConfigEditor.TryWrite(
                    request.Path,
                    request.Key,
                    request.Value,
                    request.UseDefault,
                    out error))
            {
                PanelAudit.Record(
                    Actor(context),
                    Address(context),
                    "POST",
                    "/api/config/save",
                    "refused",
                    (request.Path ?? String.Empty) + ": " +
                    (request.Key ?? String.Empty));

                await AgentHttp.WriteAsync(
                    context,
                    new { ok = false, error },
                    400);

                return;
            }

            //
            // The key and the file, never the value: a config file holds the
            // Discord token and the agent token.
            //
            PanelAudit.Record(
                Actor(context),
                Address(context),
                "POST",
                "/api/config/save",
                "ok",
                (request.Path ?? String.Empty) + ": " +
                (request.Key ?? String.Empty));

            await AgentHttp.WriteAsync(
                context,
                new
                {
                    ok = true,
                    path = request.Path,
                    key = request.Key,
                    value = (request.Value ?? String.Empty).Trim(),
                    useDefault = request.UseDefault,
                    message = "Saved. Restart the shard to apply it."
                });
        }

        private static string Actor(HttpContext context)
        {
            WebSession session = WebSessions.FromRequest(context);

            return session == null ? "-" : session.Username;
        }

        private static string Address(HttpContext context)
        {
            return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        }

        private sealed class ConfigSaveRequest
        {
            public string Path { get; set; }

            public string Key { get; set; }

            public string Value { get; set; }

            public bool UseDefault { get; set; }
        }
    }
}
