using System.Collections.Generic;

namespace NexusUO.Headless.Scenarios
{
    /// <summary>
    ///     The scenarios that ship with the client. They need a GameMaster account,
    ///     because every one of them speaks a command. They are deliberately short:
    ///     a scenario that takes a minute is a scenario nobody runs.
    /// </summary>
    public static class BuiltIn
    {
        /// <summary>The flame pillar id `[FlameText` uses (0x3709).</summary>
        public const int FlamePillar = 0x3709;

        public static List<ScenarioDefinition> All()
        {
            return new List<ScenarioDefinition>
            {
                Login(),
                Walk(),
                FlameText(),
                FlameTextWord(),
                ShardAnswers()
            };
        }

        public static ScenarioDefinition Login() => new ScenarioDefinition
        {
            Name = "login",
            Description = "A fresh session logs in, reaches the world and can be read. The baseline: if this fails, nothing else can run.",
            Steps = new List<ScenarioStep>
            {
                new ScenarioStep { Note = "entered the world" }
            }
        };

        public static ScenarioDefinition Walk() => new ScenarioDefinition
        {
            Name = "walk",
            Description = "Walks two steps north and two steps back, and expects the shard to report each new position.",
            Steps = new List<ScenarioStep>
            {
                new ScenarioStep { Walk = new[] { 0, 0 }, Note = "two steps north" },
                new ScenarioStep { Walk = new[] { 4, 4 }, Note = "two steps south" }
            }
        };

        public static ScenarioDefinition FlameText() => new ScenarioDefinition
        {
            Name = "flame-text",
            Description = "Runs [FlameText with no argument and expects the reply and a pillar of dust 0x3709 near the caster.",
            Steps = new List<ScenarioStep>
            {
                new ScenarioStep { Command = "FlameText", Note = "run [FlameText" },
                new ScenarioStep
                {
                    ExpectJournal = "Flames spell",
                    Note = "the reply names the word"
                },
                new ScenarioStep
                {
                    ExpectEffect = FlamePillar,
                    ExpectEffectNearRange = 12,
                    Note = "a pillar was sent nearby"
                }
            }
        };

        public static ScenarioDefinition FlameTextWord() => new ScenarioDefinition
        {
            Name = "flame-text-word",
            Description = "Runs [FlameText with a word and expects that word back in the reply.",
            Steps = new List<ScenarioStep>
            {
                new ScenarioStep { Command = "FlameText TEST", Note = "run [FlameText TEST" },
                new ScenarioStep { ExpectJournal = "TEST", Note = "the reply echoes the word" }
            }
        };

        public static ScenarioDefinition ShardAnswers() => new ScenarioDefinition
        {
            Name = "shard-answers",
            Description = "Speaks a plain sentence and expects it back, which proves the speech path and the journal both work.",
            Steps = new List<ScenarioStep>
            {
                new ScenarioStep { Say = "headless client check", Note = "say a line" },
                new ScenarioStep { ExpectJournal = "headless client check", Note = "the line came back" }
            }
        };
    }
}
