// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.Linq;

using Server;

namespace NexusUO.Headless
{
    /// <summary>
    ///     One skill slot of the 0xF8 create-character packet. The shard accepts
    ///     four slots, each an id and a value from 0 to 50.
    /// </summary>
    public sealed class SkillChoice
    {
        public SkillChoice()
        {
        }

        public SkillChoice(int id, int value)
        {
            Id = id;
            Value = value;
        }

        public int Id { get; set; }

        public int Value { get; set; }

        public override string ToString()
        {
            return $"{(Enum.IsDefined(typeof(SkillName), Id) ? ((SkillName)Id).ToString() : Id.ToString())} {Value}";
        }
    }

    /// <summary>
    ///     The fields of the shard's 0xF8 character creation packet. The defaults
    ///     match the earlier fixed client: human male, city index 0, profession 0,
    ///     stats 30/30/30, Swords 50 and Tactics 50, hue 0, no hair, shirt and
    ///     pants hue 0. The rules below follow Scripts/Misc/CharacterCreation.cs
    ///     and AccountHandler.StartingCities so the client refuses values the
    ///     shard would silently replace.
    /// </summary>
    public sealed class CreateCharacterOptions
    {
        /// <summary>The city list the shard sends for a normal shard (AccountHandler.StartingCities).</summary>
        public static readonly string[] CityNames =
        {
            "New Haven", "Yew", "Minoc", "Britain", "Moonglow", "Trinsic", "Jhelom", "Skara Brae", "Vesper", "Royal City"
        };

        public static readonly string[] RaceNames = { "human", "elf", "gargoyle" };

        public string Race { get; set; } = "human";

        public bool Female { get; set; }

        /// <summary>0 is custom stats and skills. 1 to 7 make the shard use a preset.</summary>
        public int Profession { get; set; }

        public int Strength { get; set; } = 30;

        public int Dexterity { get; set; } = 30;

        public int Intelligence { get; set; } = 30;

        public List<SkillChoice> Skills { get; set; } = DefaultSkills();

        public int CityIndex { get; set; }

        public int SkinHue { get; set; }

        public int HairStyle { get; set; }

        public int HairHue { get; set; }

        public int BeardStyle { get; set; }

        public int BeardHue { get; set; }

        public int ShirtHue { get; set; }

        public int PantsHue { get; set; }

        public static List<SkillChoice> DefaultSkills()
        {
            return new List<SkillChoice>
            {
                new SkillChoice((int)SkillName.Swords, 50),
                new SkillChoice((int)SkillName.Tactics, 50)
            };
        }

        /// <summary>
        ///     The genderRace byte the shard's 0xF8 handler expects. Human is 0/1,
        ///     elf is 4/5 and gargoyle is 6/7 (male, then female).
        /// </summary>
        public int GenderRace
        {
            get
            {
                int race = RaceIndex;

                if (race == 0)
                {
                    return Female ? 1 : 0;
                }

                return ((race + 1) * 2) + (Female ? 1 : 0);
            }
        }

        public int RaceIndex
        {
            get
            {
                for (int i = 0; i < RaceNames.Length; ++i)
                {
                    if (string.Equals(RaceNames[i], Race, StringComparison.OrdinalIgnoreCase))
                    {
                        return i;
                    }
                }

                return -1;
            }
        }

        public bool SetRace(string text, out string error)
        {
            string value = (text ?? "").Trim();

            foreach (string name in RaceNames)
            {
                if (string.Equals(name, value, StringComparison.OrdinalIgnoreCase))
                {
                    Race = name;
                    error = "";

                    return true;
                }
            }

            error = $"the race must be one of {string.Join(", ", RaceNames)}, not \\\"{value}\\\"";

            return false;
        }

        public bool SetGender(string text, out string error)
        {
            string value = (text ?? "").Trim();

            if (string.Equals(value, "male", StringComparison.OrdinalIgnoreCase))
            {
                Female = false;
                error = "";

                return true;
            }

            if (string.Equals(value, "female", StringComparison.OrdinalIgnoreCase))
            {
                Female = true;
                error = "";

                return true;
            }

            error = $"the gender must be male or female, not \\\"{value}\\\"";

            return false;
        }

        public bool SetStats(string text, out string error)
        {
            string[] parts = (text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length != 3 ||
                !int.TryParse(parts[0], out int str) ||
                !int.TryParse(parts[1], out int dex) ||
                !int.TryParse(parts[2], out int intel))
            {
                error = "the stats must be three numbers, strength,dexterity,intelligence, such as 30,30,30";

                return false;
            }

            Strength = str;
            Dexterity = dex;
            Intelligence = intel;
            error = "";

            return true;
        }

        public bool SetSkills(string text, out string error)
        {
            string[] parts = (text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length == 0)
            {
                error = "the skills must be a comma-separated list such as Swords:50,Tactics:50";

                return false;
            }

            var skills = new List<SkillChoice>();

            foreach (string part in parts)
            {
                string[] pair = part.Split(':', StringSplitOptions.TrimEntries);

                if (pair.Length != 2 || !int.TryParse(pair[1], out int value))
                {
                    error = $"the skill \\\"{part}\\\" must be written as name:value, such as Swords:50";

                    return false;
                }

                if (!TryParseSkill(pair[0], out int id))
                {
                    error = $"\\\"{pair[0]}\\\" is not a skill name or id";

                    return false;
                }

                skills.Add(new SkillChoice(id, value));
            }

            Skills = skills;
            error = "";

            return true;
        }

        public bool SetCity(string text, out string error)
        {
            string value = (text ?? "").Trim();

            if (int.TryParse(value, out int index))
            {
                CityIndex = index;
                error = "";

                return true;
            }

            for (int i = 0; i < CityNames.Length; ++i)
            {
                if (string.Equals(CityNames[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    CityIndex = i;
                    error = "";

                    return true;
                }
            }

            error = $"the city must be an index 0 to {CityNames.Length - 1} or a city name ({string.Join(", ", CityNames)}), not \\\"{value}\\\"";

            return false;
        }

        /// <summary>Checks the values against the shard's own limits before anything is sent.</summary>
        public bool Validate(out string error)
        {
            if (RaceIndex < 0)
            {
                error = $"the race must be one of {string.Join(", ", RaceNames)}";

                return false;
            }

            if (Profession < 0 || Profession > 7)
            {
                error = "the profession must be 0 to 7";

                return false;
            }

            if (CityIndex < 0 || CityIndex >= CityNames.Length)
            {
                error = $"the city index must be 0 to {CityNames.Length - 1}";

                return false;
            }

            if (Skills != null && Skills.Count > 4)
            {
                error = "the shard's 0xF8 packet carries at most 4 skills";

                return false;
            }

            if (Profession == 0)
            {
                if (Strength < 10 || Strength > 60 || Dexterity < 10 || Dexterity > 60 ||
                    Intelligence < 10 || Intelligence > 60 || Strength + Dexterity + Intelligence != 90)
                {
                    error = "the stats must each be 10 to 60 and add up to 90";

                    return false;
                }

                var skills = Skills ?? new List<SkillChoice>();
                int total = 0;

                for (int i = 0; i < skills.Count; ++i)
                {
                    SkillChoice skill = skills[i];

                    if (!Enum.IsDefined(typeof(SkillName), skill.Id))
                    {
                        error = $"skill id {skill.Id} is not a skill";

                        return false;
                    }

                    if (skill.Value < 0 || skill.Value > 50)
                    {
                        error = "each skill value must be 0 to 50";

                        return false;
                    }

                    total += skill.Value;

                    for (int j = i + 1; j < skills.Count; ++j)
                    {
                        if (skills[j].Value > 0 && skills[j].Id == skill.Id)
                        {
                            error = "a skill id may appear only once";

                            return false;
                        }
                    }
                }

                if (total != 100 && total != 120)
                {
                    error = "the skill values must add up to 100 or 120";

                    return false;
                }
            }

            if (SkinHue < 0 || SkinHue > 0xFFFF || HairHue < 0 || HairHue > 0xFFFF ||
                BeardHue < 0 || BeardHue > 0xFFFF)
            {
                error = "skin and hair hues must be 0 to 65535";

                return false;
            }

            if (HairStyle < 0 || HairStyle > 0xFFFF || BeardStyle < 0 || BeardStyle > 0xFFFF)
            {
                error = "hair and beard styles must be 0 to 65535";

                return false;
            }

            if (ShirtHue < 0 || ShirtHue > 0x3FFF || PantsHue < 0 || PantsHue > 0x3FFF)
            {
                error = "shirt and pants hues must be 0 to 16383";

                return false;
            }

            error = "";

            return true;
        }

        /// <summary>A short sentence for the dry-run line and the trace.</summary>
        public string Describe()
        {
            string race = RaceIndex >= 0 ? RaceNames[RaceIndex] : Race;
            string gender = Female ? "female" : "male";
            string city = CityIndex >= 0 && CityIndex < CityNames.Length
                ? $"city index {CityIndex} ({CityNames[CityIndex]})"
                : $"city index {CityIndex}";

            string stats;
            string skills;

            if (Profession == 0)
            {
                stats = $"stats {Strength}/{Dexterity}/{Intelligence}";
                skills = (Skills == null || Skills.Count == 0)
                    ? "no skills"
                    : $"skills {string.Join(" and ", Skills.Where(s => s.Value > 0).Select(s => s.ToString()))}";
            }
            else
            {
                stats = $"profession {Profession}";
                skills = "the profession's preset skills";
            }

            string line = $"{race} {gender}, {city}, {stats}, {skills}";

            var looks = new List<string>();

            if (SkinHue != 0)
            {
                looks.Add($"skin hue {SkinHue}");
            }

            if (HairStyle != 0)
            {
                looks.Add($"hair style {HairStyle}");
            }

            if (HairHue != 0)
            {
                looks.Add($"hair hue {HairHue}");
            }

            if (BeardStyle != 0)
            {
                looks.Add($"beard style {BeardStyle}");
            }

            if (BeardHue != 0)
            {
                looks.Add($"beard hue {BeardHue}");
            }

            if (ShirtHue != 0)
            {
                looks.Add($"shirt hue {ShirtHue}");
            }

            if (PantsHue != 0)
            {
                looks.Add($"pants hue {PantsHue}");
            }

            if (looks.Count > 0)
            {
                line += ", " + string.Join(", ", looks);
            }

            return line;
        }

        private static bool TryParseSkill(string text, out int id)
        {
            text = (text ?? "").Trim();

            if (int.TryParse(text, out id))
            {
                return Enum.IsDefined(typeof(SkillName), id);
            }

            if (Enum.TryParse(text, true, out SkillName skill) && Enum.IsDefined(typeof(SkillName), skill))
            {
                id = (int)skill;

                return true;
            }

            id = 0;

            return false;
        }
    }
}
