// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;

namespace NexusUO.Headless.Scenarios
{
    /// <summary>
    ///     The scenarios that ship with the client. Most need a GameMaster account,
    ///     because they speak a command; the vendor and house checks need a vendor or
    ///     house sign near the character instead. They are deliberately short: a
    ///     scenario that takes a minute is a scenario nobody runs.
    /// </summary>
    public static class BuiltIn
    {
        /// <summary>The flame pillar id `[FlameText` uses (0x3709).</summary>
        public const int FlamePillar = 0x3709;

        /// <summary>The item the vendor check trades unless --item names another.</summary>
        public const string DefaultVendorItem = "0xF6B";

        public static List<ScenarioDefinition> All()
        {
            return new List<ScenarioDefinition>
            {
                Login(),
                Walk(),
                FlameText(),
                FlameTextWord(),
                ShardAnswers(),
                Vendor(),
                House()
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

        public static ScenarioDefinition Vendor(string item = DefaultVendorItem) => new ScenarioDefinition
        {
            Name = "vendor",
            Description = item == DefaultVendorItem
                ? "Finds the nearest vendor within 8 tiles, opens its buy window, buys a Torch, opens the sell window and sells a Torch back."
                : $"Finds the nearest vendor within 8 tiles, opens its buy window, buys one {item}, opens the sell window and sells it back.",
            Steps = new List<ScenarioStep>
            {
                new ScenarioStep
                {
                    OpenVendor = "*",
                    ExpectVendorStock = 1,
                    Note = "open the nearest vendor and read its stock"
                },
                new ScenarioStep
                {
                    Buy = item,
                    Note = item == DefaultVendorItem
                        ? "buy one torch (graphic 0xF6B) from the vendor"
                        : $"buy {item} from the vendor"
                },
                new ScenarioStep
                {
                    SellWindow = true,
                    ExpectVendorWanted = 1,
                    Note = "open the sell window; the bought item is wanted"
                },
                new ScenarioStep
                {
                    Sell = item,
                    Note = item == DefaultVendorItem
                        ? "sell one torch back to the vendor"
                        : $"sell {item} back to the vendor"
                }
            }
        };

        public static ScenarioDefinition House() => new ScenarioDefinition
        {
            Name = "house",
            Description = "Uses the nearest house sign within 5 tiles as the owner or a friend, and expects the house window with its Information button.",
            Steps = new List<ScenarioStep>
            {
                new ScenarioStep { UseHouseSign = true, Note = "use the nearest house sign" },
                new ScenarioStep { ExpectGumpButton = 2, Note = "the house window has the Information page button" }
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
