using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Frameworks.Events;
using Server.Crucible.Kestrel;
using Server.Items;
using Server.Network;

namespace Server.Crucible.Frameworks.Agent
{
    //
    // /api/agent/* - the shard's live state as JSON, for a tool on the same
    // machine.
    //
    // The panel needs a game account, a password and a session cookie. That is
    // right for a person and awkward for a script: the events page answers in
    // HTML-shaped JSON with the editor's fields, and a held prize or a
    // character's backpack is not in any answer at all. This bridge is the
    // read-only half of what a remote admin client offers, without the game
    // protocol: five GET routes behind a loopback check and a token.
    //
    // It reads and nothing else. Starting or stopping a run still goes through
    // /api/events/ with a staff session, so a token cannot change the world.
    //
    // Every route hands its world work to GameThread.Run, like the event API:
    // a request must never read NetState, a backpack or the award file while a
    // game loop pass is halfway through the same collection.
    //
    public sealed class AgentApi : IKestrelApi
    {
        private const string Prefix = "/api/agent/";

        private const int MaxLogEntries = 200;

        private static readonly JsonSerializerOptions SerializerOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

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
            // not learn from a 405 that this route exists and is read-only.
            //
            if (!AgentAccess.IsLoopback(context))
            {
                await WriteJson(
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
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "This shard does not answer that token."
                    },
                    401);

                return;
            }

            if (!string.Equals(
                    context.Request.Method,
                    "GET",
                    StringComparison.OrdinalIgnoreCase))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Use GET. This bridge is read-only." },
                    405);

                return;
            }

            string route = path.Substring(Prefix.Length).Trim('/').ToLowerInvariant();

            switch (route)
            {
                case "status":
                {
                    object body = await GameThread.Run(Status);

                    await WriteJson(context, body);

                    return;
                }

                case "events":
                {
                    object body = await GameThread.Run(
                        () => (object)new
                        {
                            ok = true,
                            events = EventEngine.DescribeAll()
                        });

                    await WriteJson(context, body);

                    return;
                }

                case "log":
                {
                    int count = QueryInt(context, "count", 40);

                    object body = await GameThread.Run(
                        () => (object)new
                        {
                            ok = true,
                            entries = EventEngine.LogSnapshot(count)
                        });

                    await WriteJson(context, body);

                    return;
                }

                case "awards":
                {
                    object body = await GameThread.Run(
                        () => (object)new
                        {
                            ok = true,
                            awards = EventAwards.Snapshot()
                        });

                    await WriteJson(context, body);

                    return;
                }

                case "players":
                {
                    object body = await GameThread.Run(Players);

                    await WriteJson(context, body);

                    return;
                }
            }

            await WriteJson(
                context,
                new
                {
                    ok = false,
                    error = "Unknown agent route. Use status, events, log, awards " +
                            "or players."
                },
                404);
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
                        bankItems = bank == null ? 0 : bank.TotalItems,
                        bankMax = bank == null ? 0 : bank.MaxItems
                    });
            }

            return new { ok = true, players };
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

            if (value > MaxLogEntries)
            {
                return MaxLogEntries;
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
