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
        // Kept free of world state so it can be tested: the caller reads the
        // skills on the game thread and passes them in. Untrained skills are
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
                Listed = !player.PrivateMyRunUO,
                Own = owner,
                Skills = Select(skills)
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

        public bool Listed { get; set; }

        public bool Own { get; set; }

        public List<SkillProfile> Skills { get; set; }
    }
}
