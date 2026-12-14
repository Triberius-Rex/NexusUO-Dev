using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Audit;
using Server.Crucible.Kestrel;

namespace Server.Crucible.Frameworks.Agent
{
    //
    // /api/console/* - the command box behind the /console page.
    //
    // The page has a staff session, so this route needs no token:
    // KestrelHost.RequiredAccess puts /console and /api/console/ at
    // WebSessions.MinimumAccess before the request reaches here. The table
    // then refuses any row the session's own rank is below, so a GameMaster
    // session cannot start an Owner-level line even if it types one.
    //
    // Two routes. "commands" lists what the caller may run, so the page never
    // offers a button that will be refused. "run" runs one line and returns
    // its reply as text: the shard's own handlers answer a character, and a
    // browser has none.
    //
    public sealed class CommandBoxApi : IKestrelApi
    {
        private const string Prefix = "/api/console/";

        public string Name => "Command box";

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

            string route = path.Substring(Prefix.Length).Trim('/').ToLowerInvariant();

            if (string.Equals(route, "commands", StringComparison.Ordinal))
            {
                if (!AgentHttp.Is(context, "GET"))
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "Use GET to read the list." },
                        405);

                    return;
                }

                var commands = new List<object>();

                foreach (AgentCommandRow row in AgentCommands.All())
                {
                    if (session.AccessLevel < row.Access)
                    {
                        continue;
                    }

                    commands.Add(
                        new
                        {
                            usage = row.Usage,
                            access = row.Access.ToString(),
                            summary = row.Summary
                        });
                }

                await AgentHttp.WriteAsync(
                    context,
                    new
                    {
                        ok = true,
                        access = session.AccessLevel.ToString(),
                        commands
                    });

                return;
            }

            if (string.Equals(route, "run", StringComparison.Ordinal))
            {
                if (!AgentHttp.Is(context, "POST"))
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "Use POST to run a command." },
                        405);

                    return;
                }

                string body = await AgentHttp.ReadBodyAsync(context);

                if (body == null)
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new { ok = false, error = "The line is too long." },
                        413);

                    return;
                }

                //
                // The table reads the event engine and the definition caches,
                // which belong to the game thread.
                //
                AgentCommandRun result = await GameThread.Run(
                    () => AgentCommands.Run(
                        AgentCommands.ReadLine(body),
                        session.AccessLevel));

                //
                // The line typed into the box is the one panel action that left
                // no trace anywhere that outlives the process.
                //
                PanelAudit.Record(
                    session.Username,
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    "POST",
                    "/api/console/run",
                    result.Ok ? "ok" : "refused",
                    result.Line);

                await AgentHttp.WriteAsync(context, result);

                return;
            }

            await AgentHttp.WriteAsync(
                context,
                new { ok = false, error = "Unknown command box route." },
                404);
        }
    }
}
