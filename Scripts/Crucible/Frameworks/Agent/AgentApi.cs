// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible;
using Server.Crucible.Frameworks.Diagnostics;
using Server.Crucible.Frameworks.Events;
using Server.Crucible.Kestrel;
using Server.Items;
using Server.Network;

namespace Server.Crucible.Frameworks.Agent
{
    //
    // /api/agent/* - the shard's live state as JSON, and its allowlisted
    // command line, for a tool on the same machine.
    //
    // The panel needs a game account, a password and a session cookie. That is
    // right for a person and awkward for a script: the events page answers in
    // HTML-shaped JSON with the editor's fields, and a held prize or a
    // character's backpack is not in any answer at all. This bridge is the
    // read-only half of what a remote admin client offers, without the game
    // protocol: seven GET routes behind a loopback check and a token.
    //
    // "run" is the one route that acts, and it is not a shell: AgentCommands
    // holds a fixed table of Crucible event and quest commands, with the same
    // rank the game command asks for. There is no way to reach a stock command,
    // a target command, or a line that is not in that table.
    //
    // Every route hands its world work to GameThread.Run, like the event API:
    // a request must never read NetState, a backpack or the award file while a
    // game loop pass is halfway through the same collection.
    //
    public sealed class AgentApi : IKestrelApi
    {
        private const string Prefix = "/api/agent/";

        private const int MaxLogEntries = 200;

        private const int MaxJournalEntries = 500;

        //
        // What a token is worth. The token is kept beside the shard on the
        // machine it runs on, and it opens the whole allowlist: the point is
        // that a local tool can do what the owner could do at the keyboard. A
        // lower rank here would silently refuse rows the operator can see in
        // the /console list.
        //
        private const AccessLevel TokenAccess = AccessLevel.Owner;

        //
        // Per-address limits: 120 read calls and 20 run calls per ten seconds.
        // Each call crosses to the game thread once, and this bounds a local
        // loop without getting in the way of a normal tool.
        //
        private static readonly AgentRateLimit ReadLimit =
            new AgentRateLimit(120, TimeSpan.FromSeconds(10));

        private static readonly AgentRateLimit RunLimit =
            new AgentRateLimit(20, TimeSpan.FromSeconds(10));

        public string Name => "Agent bridge";

        public bool CanHandle(string path)
        {
            return path != null &&
                   path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public async Task HandleAsync(HttpContext context, string path)
        {
            //
            // Who may call first, then what they asked for: a stranger must
            // not learn from a 405 that this route exists or what it does.
            //
            if (!AgentAccess.IsLoopback(context))
            {
                await AgentHttp.WriteAsync(
                    context,
                    new
                    {
                        ok = false,
                        error = "This bridge answers the machine the shard runs on only."
                    },
                    403);

                return;
            }

            if (!AgentAccess.Allows(context))
            {
                await AgentHttp.WriteAsync(
                    context,
                    new { ok = false, error = "This shard does not answer that token." },
                    401);

                return;
            }

            string route = path.Substring(Prefix.Length).Trim('/').ToLowerInvariant();
            string caller =
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            //
            // One route acts, the rest read. The method is checked per route
            // after the caller is known, so each one says which method it takes.
            //
            if (string.Equals(route, "run", StringComparison.Ordinal))
            {
                if (!AgentHttp.Is(context, "POST"))
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new
                        {
                            ok = false,
                            error = "Use POST to run a command. The other routes are GET."
                        },
                        405);

                    return;
                }

                if (!RunLimit.TryAcquire(caller, DateTime.UtcNow))
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new
                        {
                            ok = false,
                            error = "Too many commands. Wait a few seconds and try again."
                        },
                        429);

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

                string line = AgentCommands.ReadLine(body);

                if (AgentCommands.RequiresConfirmation(line) &&
                    !AgentCommands.ReadConfirm(body))
                {
                    await AgentHttp.WriteAsync(
                        context,
                        new
                        {
                            ok = false,
                            error = "This line changes the running shard and needs confirmation. Send confirm: true with the line."
                        },
                        428);

                    return;
                }

                AgentCommandRun result = await GameThread.Run(
                    () => AgentCommands.Run(line, TokenAccess));

                Console.WriteLine(
                    "Command: agent ran " + result.Line);

                await AgentHttp.WriteAsync(context, result);

                return;
            }

            if (!AgentHttp.Is(context, "GET"))
            {
                await AgentHttp.WriteAsync(
                    context,
                    new
                    {
                        ok = false,
                        error = "That route is read only. Use run to act, with POST."
                    },
                    405);

                return;
            }

            if (!ReadLimit.TryAcquire(caller, DateTime.UtcNow))
            {
                await AgentHttp.WriteAsync(
                    context,
                    new
                    {
                        ok = false,
                        error = "Too many requests. Wait a few seconds and try again."
                    },
                    429);

                return;
            }

            switch (route)
            {
                case "status":
                {
                    await AgentHttp.WriteAsync(
                        context,
                        await GameThread.Run(Status));

                    return;
                }

                case "events":
                {
                    await AgentHttp.WriteAsync(
                        context,
                        await GameThread.Run(
                            () => (object)new
                            {
                                ok = true,
                                events = EventEngine.DescribeAll()
                            }));

                    return;
                }

                case "log":
                {
                    int count = QueryInt(context, "count", 40, MaxLogEntries);

                    await AgentHttp.WriteAsync(
                        context,
                        await GameThread.Run(
                            () => (object)new
                            {
                                ok = true,
                                entries = EventEngine.LogSnapshot(count)
                            }));

                    return;
                }

                case "awards":
                {
                    await AgentHttp.WriteAsync(
                        context,
                        await GameThread.Run(
                            () => (object)new
                            {
                                ok = true,
                                awards = EventAwards.Snapshot()
                            }));

                    return;
                }

                case "players":
                {
                    await AgentHttp.WriteAsync(
                        context,
                        await GameThread.Run(Players));

                    return;
                }

                case "journal":
                {
                    int count = QueryInt(
                        context,
                        "count",
                        100,
                        MaxJournalEntries);

                    await AgentHttp.WriteAsync(
                        context,
                        await GameThread.Run(() => Journal(count)));

                    return;
                }

                case "feed":
                {
                    int count = QueryInt(
                        context,
                        "count",
                        100,
                        ShardFeed.Capacity);

                    ShardFeed.FeedSnapshot snapshot =
                        ShardFeed.Snapshot(0, count);

                    await AgentHttp.WriteAsync(
                        context,
                        new
                        {
                            ok = true,
                            capacity = snapshot.Capacity,
                            oldest = snapshot.Oldest,
                            newest = snapshot.Newest,
                            lines = snapshot.Lines
                        });

                    return;
                }

                case "history":
                {
                    //
                    // The kept versions of one document, and one of them on
                    // request. Files only, so no game-thread crossing.
                    //
                    string kind = Query(context, "kind").ToLowerInvariant();
                    string id = Query(context, "id");
                    string revision = Query(context, "revision").ToLowerInvariant();

                    if (!ContentAudit.IsKind(kind) || id.Length == 0)
                    {
                        await AgentHttp.WriteAsync(
                            context,
                            new
                            {
                                ok = false,
                                error = "Use kind=definition|quest|event|tribe and an id."
                            },
                            404);

                        return;
                    }

                    if (revision.Length == 0)
                    {
                        await AgentHttp.WriteAsync(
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

                    string document = ContentAudit.ReadVersion(kind, id, revision);

                    if (document == null)
                    {
                        await AgentHttp.WriteAsync(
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
            }

            await AgentHttp.WriteAsync(
                context,
                new
                {
                    ok = false,
                    error = "Unknown agent route. Use status, events, log, awards, " +
                            "players, journal, feed, history or run."
                },
                404);
        }

        private static object Journal(int count)
        {
            IReadOnlyList<ContentAuditEntry> entries = ContentAudit.Recent(count);

            return new
            {
                ok = true,
                count = entries.Count,
                entries,
                auditFile = ContentAudit.AuditPath,
                auditDirectory = ContentAudit.RootDirectory,
                historyDirectory = ContentAudit.HistoryDirectory
            };
        }

        private static object Status()
        {
            List<EventEngine.EventStatus> events = EventEngine.DescribeAll();

            int running = 0;

            foreach (EventEngine.EventStatus status in events)
            {
                if (status.Phase == "running")
                {
                    running++;
                }
            }

            List<EventAwards.AwardSnapshot> awards = EventAwards.Snapshot();

            int held = 0;

            foreach (EventAwards.AwardSnapshot award in awards)
            {
                if (!award.GivenUtc.HasValue)
                {
                    held++;
                }
            }

            DateTime started = Core.StartTime.ToUniversalTime();
            TimeSpan uptime = DateTime.UtcNow - started;

            if (uptime < TimeSpan.Zero)
            {
                uptime = TimeSpan.Zero;
            }

            return new
            {
                ok = true,
                shard = Config.Get("Server.Name", "NexusUO"),
                playersOnline = NetState.Instances.Count,
                events = events.Count,
                eventsRunning = running,
                awards = awards.Count,
                awardsHeld = held,
                started = started.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                uptime = uptime.ToString(@"dd\.hh\:mm\:ss"),
                checkedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
            };
        }

        //
        // The characters who are online, with what a test needs to know about
        // them: who they are, where they stand, and whether a prize would fit
        // in the backpack or the bank box.
        //
        private static object Players()
        {
            var players = new List<object>();

            foreach (NetState state in NetState.Instances)
            {
                Mobile mobile = state.Mobile;

                if (mobile == null || mobile.Deleted)
                {
                    continue;
                }

                Container pack = mobile.Backpack;
                Container bank = mobile.FindBankNoCreate();

                players.Add(
                    new
                    {
                        name = mobile.Name,
                        serial = mobile.Serial.Value,
                        account = mobile.Account == null
                            ? string.Empty
                            : mobile.Account.Username,
                        map = mobile.Map == null ? 0 : mobile.Map.MapID,
                        x = mobile.X,
                        y = mobile.Y,
                        alive = mobile.Alive,
                        packItems = pack == null ? 0 : pack.TotalItems,
                        packMax = pack == null ? 0 : pack.MaxItems,
                        packWeight = pack == null ? 0 : pack.TotalWeight,
                        packMaxWeight = pack == null ? 0 : pack.MaxWeight,
                        bankItems = bank == null ? 0 : bank.TotalItems,
                        bankMax = bank == null ? 0 : bank.MaxItems,
                        bankWeight = bank == null ? 0 : bank.TotalWeight,
                        bankMaxWeight = bank == null ? 0 : bank.MaxWeight
                    });
            }

            return new { ok = true, players };
        }

        private static string Query(HttpContext context, string name)
        {
            string value = context.Request.Query[name];

            return value == null ? string.Empty : value.Trim();
        }

        private static int QueryInt(
            HttpContext context,
            string name,
            int fallback,
            int maximum)
        {
            string text = context.Request.Query[name];

            if (!int.TryParse(text, out int value))
            {
                return fallback;
            }

            return Math.Clamp(value, 1, maximum);
        }
    }
}
