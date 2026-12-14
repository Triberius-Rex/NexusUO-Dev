using System;
using System.Collections.Generic;

namespace Server.Commands
{
    /// <summary>
    /// A party trick: pillars of flame that spell a word on the ground, one
    /// letter at a time. Nothing is spawned and nothing takes damage; the whole
    /// effect is a run of location effects.
    /// </summary>
    public class FlameText
    {
        private const string DefaultWord = "NEXUSUO";

        // Every glyph is 5 rows tall. Its width comes from the pattern, and
        // letters are one tile apart, so a letter takes about four tiles.
        private const int LetterHeight = 5;
        private const int LetterGap = 1;

        // A longer word runs off both sides of any screen and past the range an
        // effect reaches; 12 is past where it stops being readable.
        private const int MaxLength = 12;

        // Three tiles north of the caster, so the word lies in view.
        private const int Distance = 3;

        // The flame pillar the Flame Strike spell sends, and its sound.
        private const int Pillar = 0x3709;
        private const int PillarDuration = 15;
        private const int FireSound = 0x208;

        // How long a letter waits after the one before it.
        private static readonly TimeSpan LetterDelay = TimeSpan.FromSeconds(0.35);

        public static void Initialize()
        {
            CommandSystem.Register("FlameText", AccessLevel.GameMaster, FlameText_OnCommand);
        }

        [Usage("FlameText [word]")]
        [Description("Sends up pillars of flame three tiles north of you, spelling a word one letter at a time. With no word it spells NEXUSUO.")]
        private static void FlameText_OnCommand(CommandEventArgs e)
        {
            Mobile from = e.Mobile;

            if (from.Map == null || from.Map == Map.Internal)
            {
                from.SendMessage("Stand in the world first.");
                return;
            }

            string word = string.IsNullOrWhiteSpace(e.ArgString) ? DefaultWord : e.ArgString.Trim().ToUpperInvariant();
            word = Collapse(word);

            if (word.Length > MaxLength)
            {
                from.SendMessage($"Keep it to {MaxLength} characters or fewer.");
                return;
            }

            List<string[]> glyphs = new List<string[]>(word.Length);

            foreach (char c in word)
            {
                string[] rows = Glyph(c);

                if (rows == null)
                {
                    from.SendMessage($"There is no flame pattern for '{c}'. Use A to Z, 0 to 9, a space, a hyphen or a full stop.");
                    return;
                }

                glyphs.Add(rows);
            }

            int width = -LetterGap;

            foreach (string[] rows in glyphs)
                width += rows[0].Length + LetterGap;

            Map map = from.Map;

            // Bottom row of every letter, and the left edge of the word.
            int bottom = from.Y - Distance;
            int left = from.X - width / 2;
            int z = from.Z + 1;

            for (int i = 0; i < glyphs.Count; i++)
            {
                string[] rows = glyphs[i];
                int column = left;

                left += rows[0].Length + LetterGap;

                Timer.DelayCall(LetterDelay * i, () => LightLetter(map, rows, column, bottom, z));
            }

            Effects.PlaySound(new Point3D(from.X, from.Y, from.Z), map, FireSound);

            from.SendMessage($"Flames spell {word} {Distance} tiles north of you.");
        }

        /// <summary>
        /// Drops the runs of spaces a typed argument can carry, so a lettered
        /// word stays centred.
        /// </summary>
        private static string Collapse(string word)
        {
            string result = "";

            foreach (char c in word)
            {
                if (c == ' ' && (result.Length == 0 || result[result.Length - 1] == ' '))
                    continue;

                result += c;
            }

            return result.TrimEnd();
        }

        /// <summary>
        /// Lights one letter: one pillar per dot, every dot at the caster's
        /// height, because the ground under a dot is not looked up.
        /// </summary>
        private static void LightLetter(Map map, string[] rows, int column, int bottom, int z)
        {
            if (map == null || map == Map.Internal)
                return;

            for (int row = 0; row < rows.Length; row++)
            {
                string dots = rows[row];

                // Row 0 is the top of the letter, which is the northern row.
                int y = bottom - (LetterHeight - 1 - row);

                for (int dot = 0; dot < dots.Length; dot++)
                {
                    if (dots[dot] != '1')
                        continue;

                    Effects.SendLocationEffect(new Point3D(column + dot, y, z), map, Pillar, PillarDuration, 0, 0);
                }
            }
        }

        /// <summary>
        /// The dot pattern of one glyph, top row first. Most glyphs are 3 wide;
        /// M, N and W are 4, because 3 columns cannot tell them apart. A null
        /// return means there is no pattern for that character.
        /// </summary>
        private static string[] Glyph(char c)
        {
            switch (c)
            {
                case 'A': return new[] { "010", "101", "111", "101", "101" };
                case 'B': return new[] { "110", "101", "110", "101", "110" };
                case 'C': return new[] { "011", "100", "100", "100", "011" };
                case 'D': return new[] { "110", "101", "101", "101", "110" };
                case 'E': return new[] { "111", "100", "110", "100", "111" };
                case 'F': return new[] { "111", "100", "110", "100", "100" };
                case 'G': return new[] { "011", "100", "101", "101", "011" };
                case 'H': return new[] { "101", "101", "111", "101", "101" };
                case 'I': return new[] { "111", "010", "010", "010", "111" };
                case 'J': return new[] { "001", "001", "001", "101", "010" };
                case 'K': return new[] { "101", "101", "110", "101", "101" };
                case 'L': return new[] { "100", "100", "100", "100", "111" };
                case 'M': return new[] { "1001", "1111", "1111", "1001", "1001" };
                case 'N': return new[] { "1001", "1101", "1101", "1011", "1001" };
                case 'O': return new[] { "111", "101", "101", "101", "111" };
                case 'P': return new[] { "110", "101", "110", "100", "100" };
                case 'Q': return new[] { "111", "101", "101", "111", "001" };
                case 'R': return new[] { "110", "101", "110", "101", "101" };
                case 'S': return new[] { "111", "100", "111", "001", "111" };
                case 'T': return new[] { "111", "010", "010", "010", "010" };
                case 'U': return new[] { "101", "101", "101", "101", "111" };
                case 'V': return new[] { "101", "101", "101", "101", "010" };
                case 'W': return new[] { "1001", "1001", "1111", "1111", "1001" };
                case 'X': return new[] { "101", "101", "010", "101", "101" };
                case 'Y': return new[] { "101", "101", "010", "010", "010" };
                case 'Z': return new[] { "111", "001", "010", "100", "111" };
                case '0': return new[] { "111", "101", "101", "101", "111" };
                case '1': return new[] { "010", "110", "010", "010", "111" };
                case '2': return new[] { "111", "001", "111", "100", "111" };
                case '3': return new[] { "111", "001", "111", "001", "111" };
                case '4': return new[] { "101", "101", "111", "001", "001" };
                case '5': return new[] { "111", "100", "111", "001", "111" };
                case '6': return new[] { "111", "100", "111", "101", "111" };
                case '7': return new[] { "111", "001", "001", "001", "001" };
                case '8': return new[] { "111", "101", "111", "101", "111" };
                case '9': return new[] { "111", "101", "111", "001", "111" };
                case '-': return new[] { "000", "000", "111", "000", "000" };
                case '.': return new[] { "000", "000", "000", "000", "010" };
                case ' ': return new[] { " ", " ", " ", " ", " " };
                default: return null;
            }
        }
    }
}
