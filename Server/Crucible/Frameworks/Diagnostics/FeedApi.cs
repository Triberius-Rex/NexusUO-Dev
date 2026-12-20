// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Diagnostics
{
    //
    // /api/feed/entries - the console ring for the /feed page.
    //
    // Read-only and unpaged beyond the ring: the page asks for the lines
    // newer than the last id it saw, and the answer says what the oldest id
    // still held is, so a page that fell behind can say so.
    //
    // Nothing here touches the world, so the answer does not cross
    // GameThread.Run: the ring is guarded by its own lock and the line text
    // is already a finished string.
    //
    public sealed class FeedApi : IKestrelApi
    {
        private const string Prefix = "/api/feed/";

        private const int DefaultLines = 200;

        private static readonly JsonSerializerOptions SerializerOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

        public string Name => "Shard feed";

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
                    new { ok = false, error = "Use GET. The feed is read-only." },
                    405);

                return;
            }

            string route = path.Substring(Prefix.Length).Trim('/').ToLowerInvariant();

            if (route != "entries")
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Unknown feed route. Use entries." },
                    404);

                return;
            }

            ShardFeed.FeedSnapshot snapshot = ShardFeed.Snapshot(
                QueryLong(context, "after", 0),
                QueryInt(context, "count", DefaultLines));

            await WriteJson(
                context,
                new
                {
                    ok = true,
                    oldest = snapshot.Oldest,
                    newest = snapshot.Newest,
                    capacity = snapshot.Capacity,
                    lines = snapshot.Lines
                });
        }

        private static long QueryLong(HttpContext context, string name, long fallback)
        {
            string text = context.Request.Query[name];

            if (!long.TryParse(text, out long value) || value < 0)
            {
                return fallback;
            }

            return value;
        }

        private static int QueryInt(HttpContext context, string name, int fallback)
        {
            string text = context.Request.Query[name];

            if (!int.TryParse(text, out int value))
            {
                return fallback;
            }

            if (value < 1)
            {
                return 1;
            }

            if (value > ShardFeed.Capacity)
            {
                return ShardFeed.Capacity;
            }

            return value;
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
