// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;

using Server.Accounting;
using Server.Crucible.Kestrel;
using Server.Guilds;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.MyRunUO
{
    //
    // /api/myrunuo/* - the profile data behind the My NexusUO page.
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
    //   paperdoll - the client paper doll art for one character, own or listed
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
                    await Character(context, session);
                    return;

                case "paperdoll":
                    await PaperDoll(context, session);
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
            int page = ReadPage(context.Request.Query["page"]);

            DirectorySlice slice = await GameThread.Run(
                () =>
                {
                    var list = new List<CharacterProfile>();
                    var guilds = new Dictionary<int, Guild>();

                    foreach (Mobile mobile in World.Mobiles.Values)
                    {
                        if (mobile is PlayerMobile player &&
                            CharacterProfiles.Listed(player) &&
                            CharacterProfiles.Matches(
                                player.Name,
                                player.Guild?.Name,
                                player.Guild?.Abbreviation,
                                query))
                        {
                            list.Add(CharacterProfiles.Build(player, false));

                            if (player.Guild is Guild guild &&
                                !guild.Disbanded &&
                                CharacterProfiles.GuildMatches(
                                    guild.Name,
                                    guild.Abbreviation,
                                    query))
                            {
                                guilds[guild.Id] = guild;
                            }
                        }
                    }

                    SortByStrength(list);

                    var summaries = new List<GuildProfile>(guilds.Count);

                    foreach (Guild guild in guilds.Values)
                    {
                        summaries.Add(
                            new GuildProfile
                            {
                                Name = guild.Name,
                                Abbreviation = guild.Abbreviation,
                                Website = CharacterProfiles.SafeWebsite(guild.Website)
                            });
                    }

                    summaries.Sort(
                        (left, right) => string.Compare(
                            left.Name,
                            right.Name,
                            StringComparison.OrdinalIgnoreCase));

                    int total = list.Count;
                    long skip = (long)(page - 1) * CharacterProfiles.DirectoryLimit;
                    var characters = new List<CharacterProfile>();

                    if (skip < total)
                    {
                        int start = (int)skip;
                        int count = Math.Min(
                            CharacterProfiles.DirectoryLimit,
                            total - start);

                        characters.AddRange(list.GetRange(start, count));
                    }

                    return new DirectorySlice
                    {
                        Guilds = summaries,
                        Characters = characters,
                        Total = total
                    };
                });

            return new
            {
                ok = true,
                query = query ?? string.Empty,
                page,
                pageSize = CharacterProfiles.DirectoryLimit,
                total = slice.Total,
                hasMore = (long)page * CharacterProfiles.DirectoryLimit < slice.Total,
                guilds = slice.Guilds,
                characters = slice.Characters
            };
        }

        private static int ReadPage(string raw)
        {
            if (!int.TryParse(raw, out int page) || page < 1)
            {
                return 1;
            }

            return page;
        }

        private static async Task Character(HttpContext context, WebSession session)
        {
            if (!int.TryParse(context.Request.Query["serial"], out int serial))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "A serial is required." },
                    400);

                return;
            }

            bool own = false;

            CharacterProfile profile = await GameThread.Run(
                () =>
                {
                    PlayerMobile player = FindAccessiblePlayer(
                        serial,
                        session.Username,
                        out own);

                    return player == null
                        ? null
                        : CharacterProfiles.Build(player, own);
                });

            if (profile == null)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "No such character, or its owner hid it from the directory."
                    },
                    404);

                return;
            }

            await WriteJson(context, new { ok = true, character = profile });
        }

        private static async Task PaperDoll(HttpContext context, WebSession session)
        {
            if (!int.TryParse(context.Request.Query["serial"], out int serial))
            {
                await WriteJson(
                    context,
                    new { ok = false, error = "A serial is required." },
                    400);

                return;
            }

            PaperDollSnapshot snapshot = await GameThread.Run(
                () =>
                {
                    PlayerMobile player = FindAccessiblePlayer(
                        serial,
                        session.Username,
                        out _);

                    return player == null
                        ? null
                        : PaperDollRenderer.Capture(player);
                });

            if (snapshot == null)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "No such character, or its owner hid it from the directory."
                    },
                    404);

                return;
            }

            byte[] png = await Task.Run(
                () => PaperDollRenderer.RenderPng(snapshot));

            if (png == null || png.Length == 0)
            {
                await WriteJson(
                    context,
                    new
                    {
                        ok = false,
                        error = "The paper doll art is unavailable on this shard."
                    },
                    503);

                return;
            }

            context.Response.StatusCode = 200;
            context.Response.ContentType = "image/png";
            context.Response.ContentLength = png.Length;
            context.Response.Headers["Cache-Control"] = "no-store";

            await context.Response.Body.WriteAsync(png, 0, png.Length);
        }

        private static PlayerMobile FindAccessiblePlayer(
            int serial,
            string username,
            out bool own)
        {
            own = false;

            Mobile mobile = World.FindMobile(serial);

            if (!(mobile is PlayerMobile player) || player.Deleted)
            {
                return null;
            }

            own = Owns(player, username);

            return own || CharacterProfiles.Listed(player) ? player : null;
        }

        private static bool Owns(Mobile mobile, string username)
        {
            return mobile?.Account is IAccount account &&
                   string.Equals(
                       account.Username,
                       username,
                       StringComparison.OrdinalIgnoreCase);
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

        private sealed class DirectorySlice
        {
            public List<GuildProfile> Guilds { get; set; }

            public List<CharacterProfile> Characters { get; set; }

            public int Total { get; set; }
        }
    }
}
