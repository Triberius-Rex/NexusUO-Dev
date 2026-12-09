using System;
using System.Collections.Generic;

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
    // What the old site did is kept on purpose: a character is listed to other
    // players only after its owner opts in with [PublicChar, and a character
    // that opts out shows only its three best skills, rounded down to the
    // nearest ten, which is the "general level" the old site showed.
    //
    public static class CharacterProfiles
    {
        //
        // A small size on purpose. Three skills at a rough level says what the
        // character is for without publishing a template to copy.
        //
        public const int PublicSkillCount = 3;

        public const int DirectoryLimit = 200;

        //
        // Staff are never listed. The old engine used AccessLevel.Counselor as
        // the cut off, and the panel keeps that so a hidden staff character
        // does not appear because its owner happened to tick the box.
        //
        public static bool Listed(PlayerMobile player)
        {
            return player != null &&
                   !player.Deleted &&
                   player.PublicMyRunUO &&
                   player.AccessLevel < AccessLevel.Counselor;
        }

        //
        // 67.4 becomes 60, 100 becomes 100, 9.9 becomes 0. The value is what the
        // owner of a private character lets the world see.
        //
        public static double Coarse(double value)
        {
            if (value <= 0)
            {
                return 0;
            }

            return Math.Floor(value / 10.0) * 10.0;
        }

        //
        // Kept free of world state so it can be tested: the caller reads the
        // skills on the game thread and passes them in.
        //
        public static List<SkillProfile> Select(
            IReadOnlyList<SkillValue> skills,
            bool full,
            int max)
        {
            var known = new List<SkillValue>();

            if (skills != null)
            {
                for (int index = 0; index < skills.Count; index++)
                {
                    if (skills[index].Value > 0)
                    {
                        known.Add(skills[index]);
                    }
                }
            }

            known.Sort(
                (left, right) => left.Value != right.Value
                    ? right.Value.CompareTo(left.Value)
                    : left.Id.CompareTo(right.Id));

            int take = full
                ? known.Count
                : Math.Min(Math.Max(1, max), known.Count);

            var result = new List<SkillProfile>(take);

            for (int index = 0; index < take; index++)
            {
                SkillValue skill = known[index];

                result.Add(
                    new SkillProfile
                    {
                        Id = skill.Id,
                        Name = skill.Name,
                        Value = full ? Math.Round(skill.Value, 1) : Coarse(skill.Value)
                    });
            }

            return result;
        }

        //
        // preview: the short form the directory shows. Three best skills at a
        // general level, so a list of strangers does not publish templates.
        //
        public static CharacterProfile Build(
            PlayerMobile player,
            bool owner,
            bool preview = false)
        {
            if (player == null)
            {
                return null;
            }

            var skills = new List<SkillValue>(player.Skills.Length);

            for (int index = 0; index < player.Skills.Length; index++)
            {
                Skill skill = player.Skills[index];

                skills.Add(new SkillValue(skill.SkillID, skill.Name, skill.Value));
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
                Guild = player.Guild?.Name,
                GuildAbbreviation = player.Guild?.Abbreviation,
                Online = player.NetState != null,
                Public = player.PublicMyRunUO,
                Own = owner,
                Skills = Select(skills, !preview, PublicSkillCount)
            };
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

        public string Guild { get; set; }

        public string GuildAbbreviation { get; set; }

        public bool Online { get; set; }

        public bool Public { get; set; }

        public bool Own { get; set; }

        public List<SkillProfile> Skills { get; set; }
    }
}
