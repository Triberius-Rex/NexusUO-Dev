// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Globalization;

using Server.Misc;
using Server.Mobiles;

namespace Server.Crucible.Frameworks.MyRunUO
{
    //
    // MyRunUO, modernised: a character profile built from the live world
    // instead of a MySQL copy.
    //
    // The old system wrote five tables to a database every thirty minutes and
    // an ASP.NET site read them. This shard already serves a signed in panel
    // from inside the process, so the profile is built on the game thread when
    // a page asks, and there is nothing to keep in step and no second login.
    //
    // A character is listed to other players by default, with every trained
    // skill at its exact value. Two people need that list: a player reading a
    // finished template before spending a skill scroll on one, and staff
    // comparing the builds that are popular this month. A player who does not
    // want to be listed types [PrivateChar, which sets one flag, and
    // [PublicChar clears it again.
    //
    public static class CharacterProfiles
    {
        public const int DirectoryLimit = 200;
        private const int DailyPlayTimeShown = 7;
        private const double MinimumSkillValue = 0.1;

        //
        // Staff are never listed. The old engine used AccessLevel.Counselor as
        // the cut off, and the panel keeps that so a staff character does not
        // appear in a player directory.
        //
        public static bool Listed(PlayerMobile player)
        {
            return player != null &&
                   !player.Deleted &&
                   !player.PrivateMyRunUO &&
                   player.AccessLevel < AccessLevel.Counselor;
        }

        //
        // A directory search matches a character name, a guild name or a guild
        // abbreviation, case-insensitively. Because every member of a guild
        // carries the same name and abbreviation, a guild search matches all
        // of that guild's listed members.
        //
        public static bool Matches(
            string name,
            string guild,
            string guildAbbreviation,
            string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }

            string term = query.Trim();

            return Contains(name, term) ||
                   Contains(guild, term) ||
                   Contains(guildAbbreviation, term);
        }

        private static bool Contains(string value, string term)
        {
            return value != null &&
                   value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        //
        // The guild card above the results is shown only for a real search:
        // a blank query would list every guild on the shard. It uses the same
        // substring rule as a character, over the guild name and abbreviation.
        //
        public static bool GuildMatches(
            string guild,
            string guildAbbreviation,
            string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return false;
            }

            string term = query.Trim();

            return Contains(guild, term) || Contains(guildAbbreviation, term);
        }

        //
        // A guild leader types the website by hand in a prompt, so it may lack
        // a scheme or be something other than a web address. Only http and
        // https links leave here; a bare host gets https:// in front.
        //
        public static string SafeWebsite(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            string value = raw.Trim();

            if (value.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0)
            {
                return null;
            }

            if (value.IndexOf("://", StringComparison.Ordinal) < 0)
            {
                value = "https://" + value;
            }

            if (!Uri.TryCreate(value, UriKind.Absolute, out Uri uri) ||
                (uri.Scheme != Uri.UriSchemeHttp &&
                 uri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrEmpty(uri.Host))
            {
                return null;
            }

            return uri.AbsoluteUri;
        }

        //
        // Kept free of world state so it can be tested: the caller reads the
        // skills on the game thread and passes them in. Skills below 0.1 are
        // dropped, the rest are sorted by value and then by skill id, and each
        // value is rounded to one decimal place.
        //
        public static List<SkillProfile> Select(IReadOnlyList<SkillValue> skills)
        {
            var known = new List<SkillValue>();

            if (skills != null)
            {
                for (int index = 0; index < skills.Count; index++)
                {
                    if (skills[index].Value >= MinimumSkillValue)
                    {
                        known.Add(skills[index]);
                    }
                }
            }

            known.Sort(
                (left, right) => left.Value != right.Value
                    ? right.Value.CompareTo(left.Value)
                    : left.Id.CompareTo(right.Id));

            var result = new List<SkillProfile>(known.Count);

            for (int index = 0; index < known.Count; index++)
            {
                SkillValue skill = known[index];

                result.Add(
                    new SkillProfile
                    {
                        Id = skill.Id,
                        Name = skill.Name,
                        Value = Math.Round(skill.Value, 1)
                    });
            }

            return result;
        }

        public static CharacterProfile Build(
            PlayerMobile player,
            bool owner)
        {
            if (player == null)
            {
                return null;
            }

            var skills = new List<SkillValue>(player.Skills.Length);

            for (int index = 0; index < player.Skills.Length; index++)
            {
                Skill skill = player.Skills[index];

                //
                // Skill.Value applies a racial floor, such as a Human's
                // Jack of All Trades 20 on every skill. NonRacialValue is
                // what the client's skill update sends, so the page shows
                // the character's real skills without that bonus.
                //
                skills.Add(
                    new SkillValue(skill.SkillID, skill.Name, skill.NonRacialValue));
            }

            return new CharacterProfile
            {
                Serial = player.Serial.Value,
                Name = player.Name,
                Title = Titles.ComputeTitle(null, player),
                Female = player.Female,
                Str = player.RawStr,
                Dex = player.RawDex,
                Int = player.RawInt,
                Kills = player.Kills,
                Deaths = player.Deaths,
                PlayTimeSeconds = WholeSeconds(player.GameTime),
                AccountAgeDays = player.Account != null
                    ? WholeDays(player.Account.Age)
                    : 0,
                LastOnline = FormatUtc(player.LastOnline),
                DailyPlayTime = SelectDailyPlayTime(player),
                Guild = player.Guild?.Name,
                GuildAbbreviation = player.Guild?.Abbreviation,
                Online = player.NetState != null,
                Listed = Listed(player),
                Staff = player.AccessLevel >= AccessLevel.Counselor,
                Own = owner,
                Skills = Select(skills)
            };
        }

        public static long WholeSeconds(TimeSpan time)
        {
            return time > TimeSpan.Zero ? (long)time.TotalSeconds : 0;
        }

        public static int WholeDays(TimeSpan time)
        {
            return time > TimeSpan.Zero ? (int)time.TotalDays : 0;
        }

        public static string FormatUtc(DateTime value)
        {
            if (value == DateTime.MinValue)
            {
                return null;
            }

            return DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString(
                "yyyy-MM-dd'T'HH:mm:ss'Z'",
                CultureInfo.InvariantCulture);
        }

        private static List<DailyPlayProfile> SelectDailyPlayTime(PlayerMobile player)
        {
            var result = new List<DailyPlayProfile>();
            List<KeyValuePair<int, TimeSpan>> days = player.GetDailyPlayTime();

            for (int index = 0;
                 index < days.Count && result.Count < DailyPlayTimeShown;
                 index++)
            {
                long seconds = WholeSeconds(days[index].Value);

                if (seconds <= 0)
                {
                    continue;
                }

                result.Add(
                    new DailyPlayProfile
                    {
                        Date = PlayerMobile.DailyPlayTimeDate(days[index].Key).ToString(
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture),
                        Seconds = seconds
                    });
            }

            return result;
        }
    }

    public readonly struct SkillValue
    {
        public SkillValue(int id, string name, double value)
        {
            Id = id;
            Name = name;
            Value = value;
        }

        public int Id { get; }

        public string Name { get; }

        public double Value { get; }
    }

    public sealed class SkillProfile
    {
        public int Id { get; set; }

        public string Name { get; set; }

        public double Value { get; set; }
    }

    public sealed class DailyPlayProfile
    {
        public string Date { get; set; }

        public long Seconds { get; set; }
    }

    public sealed class GuildProfile
    {
        public string Name { get; set; }

        public string Abbreviation { get; set; }

        public string Website { get; set; }
    }

    public sealed class CharacterProfile
    {
        public int Serial { get; set; }

        public string Name { get; set; }

        public string Title { get; set; }

        public bool Female { get; set; }

        public int Str { get; set; }

        public int Dex { get; set; }

        public int Int { get; set; }

        public int Kills { get; set; }

        public int Deaths { get; set; }

        public long PlayTimeSeconds { get; set; }

        public int AccountAgeDays { get; set; }

        public string LastOnline { get; set; }

        public List<DailyPlayProfile> DailyPlayTime { get; set; }

        public string Guild { get; set; }

        public string GuildAbbreviation { get; set; }

        public bool Online { get; set; }

        public bool Listed { get; set; }

        public bool Staff { get; set; }

        public bool Own { get; set; }

        public List<SkillProfile> Skills { get; set; }
    }
}
