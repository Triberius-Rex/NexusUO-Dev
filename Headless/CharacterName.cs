// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;

namespace NexusUO.Headless
{
    /// <summary>
    ///     The shard's rules for a new character name. <c>CharacterCreation.SetName</c>
    ///     calls <c>NameVerification.Validate(name, 2, 16, true, false, true, 1,
    ///     NameVerification.SpaceDashPeriodQuote)</c>. The shard replaces a name that
    ///     fails with <c>Generic Player</c> after the 0xF8 packet arrives, so the
    ///     client checks the same rules first and sends nothing for a bad name. The
    ///     word lists are a copy of <c>Scripts/Misc/NameVerification.cs</c>; the test
    ///     <c>CharacterNameMatchesTheShardRules</c> compares them with the shard's own.
    /// </summary>
    public static class CharacterName
    {
        public const int MinLength = 2;
        public const int MaxLength = 16;

        public static readonly char[] SpaceDashPeriodQuote =
        {
            ' ', '-', '.', '\''
        };

        private static readonly string[] m_StartDisallowed =
        {
            "seer",
            "counselor",
            "gm",
            "admin",
            "lady",
            "lord"
        };

        private static readonly string[] m_Disallowed =
        {
            "jigaboo",
            "chigaboo",
            "wop",
            "kyke",
            "kike",
            "tit",
            "spic",
            "prick",
            "piss",
            "lezbo",
            "lesbo",
            "felatio",
            "dyke",
            "dildo",
            "chinc",
            "chink",
            "cunnilingus",
            "cum",
            "cocksucker",
            "cock",
            "clitoris",
            "clit",
            "ass",
            "hitler",
            "penis",
            "nigga",
            "nigger",
            "klit",
            "kunt",
            "jiz",
            "jism",
            "jerkoff",
            "jackoff",
            "goddamn",
            "fag",
            "blowjob",
            "bitch",
            "asshole",
            "dick",
            "pussy",
            "snatch",
            "cunt",
            "twat",
            "shit",
            "fuck",
            "tailor",
            "smith",
            "scholar",
            "rogue",
            "novice",
            "neophyte",
            "merchant",
            "medium",
            "master",
            "mage",
            "lb",
            "journeyman",
            "grandmaster",
            "fisherman",
            "expert",
            "chef",
            "carpenter",
            "british",
            "blackthorne",
            "blackthorn",
            "beggar",
            "archer",
            "apprentice",
            "adept",
            "gamemaster",
            "frozen",
            "squelched",
            "invulnerable",
            "osi",
            "origin"
        };

        public static string[] StartDisallowed => m_StartDisallowed;

        public static string[] Disallowed => m_Disallowed;

        /// <summary>
        ///     Checks one name with the shard's rule. It trims the name first, as
        ///     <c>CharacterCreation.SetName</c> does.
        /// </summary>
        public static bool IsValid(string name) => IsValid(name, out _);

        public static bool IsValid(string name, out string reason)
        {
            reason = "";

            if (name == null)
            {
                reason = "needs a name";

                return false;
            }

            name = name.Trim();

            if (name.Length < MinLength || name.Length > MaxLength)
            {
                reason = $"must have {MinLength} to {MaxLength} letters, not {name.Length}";

                return false;
            }

            string lower = name.ToLowerInvariant();
            int exceptCount = 0;

            for (int i = 0; i < lower.Length; ++i)
            {
                char c = lower[i];

                if (c >= 'a' && c <= 'z')
                {
                    exceptCount = 0;
                }
                else if (Array.IndexOf(SpaceDashPeriodQuote, c) >= 0)
                {
                    if (i == 0)
                    {
                        reason = "must start with a letter";

                        return false;
                    }

                    if (exceptCount == 1)
                    {
                        reason = "can use only one space, dash, period or apostrophe in a row";

                        return false;
                    }

                    ++exceptCount;
                }
                else
                {
                    reason = $"can use only letters and the marks space, dash, period or apostrophe (not \"{c}\")";

                    return false;
                }
            }

            for (int i = 0; i < m_Disallowed.Length; ++i)
            {
                string word = m_Disallowed[i];
                int indexOf = lower.IndexOf(word, StringComparison.Ordinal);

                if (indexOf < 0)
                {
                    continue;
                }

                bool badPrefix = indexOf == 0;

                for (int j = 0; !badPrefix && j < SpaceDashPeriodQuote.Length; ++j)
                {
                    badPrefix = lower[indexOf - 1] == SpaceDashPeriodQuote[j];
                }

                if (!badPrefix)
                {
                    continue;
                }

                bool badSuffix = indexOf + word.Length >= lower.Length;

                for (int j = 0; !badSuffix && j < SpaceDashPeriodQuote.Length; ++j)
                {
                    badSuffix = lower[indexOf + word.Length] == SpaceDashPeriodQuote[j];
                }

                if (badSuffix)
                {
                    reason = "uses a word or title that the shard does not allow";

                    return false;
                }
            }

            for (int i = 0; i < m_StartDisallowed.Length; ++i)
            {
                if (lower.StartsWith(m_StartDisallowed[i], StringComparison.Ordinal))
                {
                    reason = "starts with a word or title that the shard does not allow";

                    return false;
                }
            }

            return true;
        }
    }
}
