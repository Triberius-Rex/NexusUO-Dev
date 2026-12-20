// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

namespace Server.Crucible.Frameworks.Agent
{
    //
    // The JSON mechanics the two command doors share.
    //
    // /api/agent/ and /api/console/ differ in who may call them, not in how
    // they answer: both check a method, read a bounded body and write one
    // camelCase object with no caching. Keeping that here leaves each API with
    // the part that is its own - the auth and the routes.
    //
    internal static class AgentHttp
    {
        // A line is 200 characters at most; this is room for JSON around it
        // and nothing more.
        public const int MaxBodyBytes = 4 * 1024;

        private static readonly JsonSerializerOptions Options =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

        public static bool Is(HttpContext context, string method)
        {
            return string.Equals(
                context.Request.Method,
                method,
                StringComparison.OrdinalIgnoreCase);
        }

        //
        // Null when the body ran past MaxBodyBytes.
        //
        public static async Task<string> ReadBodyAsync(HttpContext context)
        {
            using var reader = new StreamReader(
                context.Request.Body,
                Encoding.UTF8);

            var buffer = new char[MaxBodyBytes];

            int read = await reader.ReadBlockAsync(buffer, 0, buffer.Length);

            // A body that fills the buffer exactly may still have more.
            if (read == buffer.Length &&
                await reader.ReadAsync(new char[1], 0, 1) > 0)
            {
                return null;
            }

            return new string(buffer, 0, read);
        }

        public static async Task WriteAsync(
            HttpContext context,
            object value,
            int status = 200)
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            context.Response.Headers["Cache-Control"] = "no-store";

            await context.Response.WriteAsync(
                JsonSerializer.Serialize(value, Options));
        }
    }
}
