using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Accounting;
using Server.Crucible.Kestrel;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.MyRunUO
{
    //
    // /api/myrunuo/* - the profile data behind the My Characters page.
    //
    // Signed in only: the host already refuses a request without a session,
    // and every route here works from that session's account. There is no
    // token and no public address, because a profile is a player's own data.
    //
    // The old MyRunUO ran a timer that copied the world into MySQL. There is no
    // copy here: the answer is built from the live world on the game thread,
    // so it is never stale and nothing has to be resynchronised.
    //
    // Routes:
    //   me        - every character on the caller's account
    //   directory - characters other players may see, filtered by ?q=
    //   character - one character by ?serial=, own or listed
    //
    public sealed class MyRunUOApi : IKestrelApi
    {
        private const string Prefix = "/api/myrunuo/";

        private static readonly JsonSerializerOptions SerializerOptions =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            };

        public string Name => "MyRunUO Profiles";

        public static bool Enabled => Config.Get("MyRunUO.Enabled", true);

        public bool CanHandle(string path)
        {
            return path != null &&
                   path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
        }

        public async Task HandleAsync(HttpContext context, string path)
        {
            if (!Enabled)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "Character profiles are off on this shard."
                    },
                    404);

                return;
            }

            WebSession session = WebSessions.FromRequest(context);

            if (session == null)
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "Not signed in." },
                    401);

                return;
            }

            string route = path.Substring(Prefix.Length).Trim('/');

            switch (route)
            {
                case "me":
                    await WriteJson(context, await OwnCharacters(session));
                    return;

                case "directory":
                    await WriteJson(context, await Directory(context, session));
                    return;

                case "character":
                    await WriteJson(context, await One(context, session));
                    return;

                default:
                    await WriteJson(
                        context,
                        new { ok = false, error = "Unknown profile route." },
                        404);

                    return;
            }
        }

        private static async Task<object> OwnCharacters(WebSession session)
        {
            List<CharacterProfile> characters = await GameThread.Run(
                () =>
                {
                    var list = new List<CharacterProfile>();

                    IAccount account = Accounts.GetAccount(session.Username);

                    if (account != null)
                    {
                        for (int index = 0; index < account.Length; index++)
                        {
                            if (account[index] is PlayerMobile player && !player.Deleted)
                            {
                                list.Add(CharacterProfiles.Build(player, true));
                            }
                        }
                    }

                    Sort(list);

                    return list;
                });

            return new
            {
                ok = true,
                account = session.Username,
                characters
            };
        }

        private static async Task<object> Directory(HttpContext context, WebSession session)
        {
            string query = context.Request.Query["q"];

            List<CharacterProfile> characters = await GameThread.Run(
                () =>
                {
                    var list = new List<CharacterProfile>();

                    foreach (Mobile mobile in World.Mobiles.Values)
                    {
                        if (mobile is PlayerMobile player &&
                            CharacterProfiles.Listed(player) &&
                            Matches(player.Name, query))
                        {
                            list.Add(CharacterProfiles.Build(player, false));
                        }
                    }

                    SortByStrength(list);

                    if (list.Count > CharacterProfiles.DirectoryLimit)
                    {
                        list.RemoveRange(
                            CharacterProfiles.DirectoryLimit,
                            list.Count - CharacterProfiles.DirectoryLimit);
                    }

                    return list;
                });

            return new
            {
                ok = true,
                query = query ?? string.Empty,
                characters
            };
        }

        private static async Task<object> One(HttpContext context, WebSession session)
        {
            string raw = context.Request.Query["serial"];

            if (!int.TryParse(raw, out int serial))
            {
                return new { ok = false, error = "A serial is required." };
            }

            CharacterProfile profile = await GameThread.Run(
                () =>
                {
                    Mobile mobile = World.FindMobile(serial);

                    if (!(mobile is PlayerMobile player) || player.Deleted)
                    {
                        return null;
                    }

                    bool own = Owns(player, session.Username);

                    if (!own && !CharacterProfiles.Listed(player))
                    {
                        return null;
                    }

                    return CharacterProfiles.Build(player, own);
                });

            if (profile == null)
            {
                return new
                {
                    ok = false,
                    error = "No such character, or its owner hid it from the directory."
                };
            }

            return new { ok = true, character = profile };
        }

        private static bool Owns(Mobile mobile, string username)
        {
            return mobile?.Account is IAccount account &&
                   string.Equals(
                       account.Username,
                       username,
                       StringComparison.OrdinalIgnoreCase);
        }

        private static bool Matches(string name, string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }

            return name != null &&
                   name.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
        }

        //
        // Strongest first, so a reader sees the finished builds before a mule
        // with one trained skill, and the 200 entry cap drops the weakest
        // characters instead of the end of the alphabet.
        //
        private static void SortByStrength(List<CharacterProfile> list)
        {
            list.Sort(
                (left, right) =>
                {
                    int byTotal = Total(right).CompareTo(Total(left));

                    return byTotal != 0
                        ? byTotal
                        : string.Compare(
                            left.Name,
                            right.Name,
                            StringComparison.OrdinalIgnoreCase);
                });
        }

        private static double Total(CharacterProfile character)
        {
            double total = 0;

            if (character.Skills != null)
            {
                for (int index = 0; index < character.Skills.Count; index++)
                {
                    total += character.Skills[index].Value;
                }
            }

            return total;
        }

        private static void Sort(List<CharacterProfile> list)
        {
            list.Sort(
                (left, right) => string.Compare(
                    left.Name,
                    right.Name,
                    StringComparison.OrdinalIgnoreCase));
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
