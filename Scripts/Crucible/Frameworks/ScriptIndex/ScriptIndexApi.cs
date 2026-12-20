// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.ScriptIndex
{
    //
    // /api/scripts/* - the Lab's view of the compiled script types.
    //
    // The host gates this prefix at WebSessions.LabMinimumAccess in
    // KestrelHost.RequiredAccess, beside the Lab page and the other
    // Creation prefixes. HandleAsync repeats that check so the endpoint
    // is not open if it is ever reached another way; both stay.
    //
    // Reading type names is harmless; the command names, their access
    // levels and the writable fields are authoring information, so it is
    // not offered below Seer.
    //
    // A separate prefix on purpose: deleting this folder and the Lab panel
    // removes the feature, with no host or engine change to undo.
    //
    public sealed class ScriptIndexApi : IKestrelApi
    {
        private const string Prefix = "/api/scripts/";

        private static readonly JsonSerializerOptions SerializerOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            };

        public string Name => "Script Index API";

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

            string route = path.Substring(Prefix.Length).Trim('/');

            switch (route)
            {
                case "list":
                    await WriteJson(context, List(context));
                    return;

                case "type":
                    await WriteJson(context, Detail(context));
                    return;

                case "stats":
                    await WriteJson(context, Stats());
                    return;

                default:
                    await WriteJson(
                        context,
                        new { ok = false, error = "Unknown script index route." },
                        404);

                    return;
            }
        }

        private static object List(HttpContext context)
        {
            string query = context.Request.Query["q"];
            string kind = context.Request.Query["kind"];

            int limit = 25;

            string rawLimit = context.Request.Query["limit"];

            if (!string.IsNullOrWhiteSpace(rawLimit))
            {
                int.TryParse(rawLimit, out limit);
            }

            limit = Math.Max(1, Math.Min(200, limit));

            List<ScriptEntry> matches = ScriptIndex.Search(query, kind, limit);
            List<ScriptEntry> duplicates = ScriptIndex.Duplicates();

            var scripts = matches
                .Select(
                    entry => new
                    {
                        name = entry.Name,
                        ns = entry.Namespace,
                        assembly = entry.Assembly,
                        kind = entry.Kind,
                        baseType = entry.BaseType,
                        @abstract = entry.Abstract,
                        properties = entry.PropertyCount,
                        commands = entry.Commands.Count
                    })
                .ToList();

            return new
            {
                ok = true,
                total = ScriptIndex.CountMatching(query, kind),
                count = scripts.Count,
                duplicates = duplicates
                    .Select(
                        entry => new
                        {
                            name = entry.Name,
                            ns = entry.Namespace,
                            assembly = entry.Assembly
                        })
                    .ToList(),
                scripts
            };
        }

        private static object Detail(HttpContext context)
        {
            string name = context.Request.Query["name"];

            ScriptEntry entry = ScriptIndex.Find(name);

            if (entry == null)
            {
                return new
                {
                    ok = false,
                    error = string.IsNullOrWhiteSpace(name)
                        ? "A script name is required."
                        : "No compiled type named '" + name + "'."
                };
            }

            return new
            {
                ok = true,
                script = new
                {
                    name = entry.Name,
                    ns = entry.Namespace,
                    assembly = entry.Assembly,
                    kind = entry.Kind,
                    baseType = entry.BaseType,
                    @abstract = entry.Abstract,
                    properties = entry.Properties,
                    commands = entry.Commands
                }
            };
        }

        private static object Stats()
        {
            ScriptEntry[] all = ScriptIndex.All();

            return new
            {
                ok = true,
                total = all.Length,
                creatures = all.Count(entry => entry.Kind == "creature"),
                items = all.Count(entry => entry.Kind == "item"),
                tools = all.Count(entry => entry.Kind == "tool"),
                commands = all.Sum(entry => entry.Commands.Count),
                duplicates = ScriptIndex.Duplicates().Count
            };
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
                JsonSerializer.Serialize(value, SerializerOptions));
        }
    }
}
