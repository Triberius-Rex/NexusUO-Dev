using System;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Crucible.Kestrel;
using Server.Network;

namespace Server.Crucible.Frameworks.Discord
{
    //
    // /api/discord/status - the answer a Discord bot polls.
    //
    // This is the one path a request reaches without a game account, because a
    // bot has none. KestrelHost.IsPublic lets it past the session check and
    // this handler does the check that matters: the token from
    // Config/Discord.cfg. With no token, or with the feature off, the endpoint
    // refuses and the shard says nothing.
    //
    // A bot reads the shard as up when it gets an answer and as down when the
    // connection is refused or times out, so there is no "shutting down" value
    // to report: the process that would report it is the one going away.
    //
    // The player count and the start time are world state, so the body is built
    // inside GameThread.Run.
    //
    public sealed class DiscordApi : IKestrelApi
    {
        private const string Prefix = "/api/discord/";

        private static readonly JsonSerializerOptions SerializerOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            };

        public string Name => "Discord Status API";

        //
        // Runs after the Kestrel host has started, so the console shows whether
        // the endpoint a bot needs is reachable before anyone tries it.
        //
        [CallPriority(2100)]
        public static void Initialize()
        {
            if (!DiscordStatus.Enabled)
            {
                Console.WriteLine("Discord: status endpoint off.");

                return;
            }

            if (string.IsNullOrWhiteSpace(DiscordStatus.Token))
            {
                Console.WriteLine(
                    "Discord: enabled but no token; create Config/Discord.token " +
                    "or set " + DiscordStatus.TokenEnvironmentVariable +
                    ". The status endpoint stays closed.");

                return;
            }

            Console.WriteLine(
                "Discord: status endpoint at " + Prefix + "status.");
        }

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
                    new { ok = false, error = "Use GET." },
                    405);

                return;
            }

            if (!DiscordStatus.Allows(
                    DiscordStatus.Enabled,
                    DiscordStatus.Token,
                    SuppliedToken(context)))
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

            string route = path.Substring(Prefix.Length).Trim('/');

            if (!string.Equals(route, "status", StringComparison.OrdinalIgnoreCase))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Unknown discord route." },
                    404);

                return;
            }

            DiscordStatusView view = await GameThread.Run(
                () => DiscordStatus.Build(
                    Config.Get("Server.Name", "NexusUO"),
                    NetState.Instances.Count,
                    Core.StartTime.ToUniversalTime(),
                    DateTime.UtcNow));

            await WriteJson(context, view);
        }

        //
        // The token travels in the query string, because that is one line in a
        // bot's request, or in a header when the caller would rather keep it out
        // of a proxy log.
        //
        private static string SuppliedToken(HttpContext context)
        {
            string token = context.Request.Query["token"];

            if (!string.IsNullOrEmpty(token))
            {
                return token;
            }

            return context.Request.Headers["X-Discord-Token"].ToString();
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
