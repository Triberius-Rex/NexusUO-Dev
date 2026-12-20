// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;
using System.Text.Json;

using Server;
using Server.Crucible.Frameworks.Quests;
using Server.Engines.Quests;
using Server.Mobiles;

using Xunit;

namespace Server.Tests
{
    public class QuestGapTests
    {
        public QuestGapTests()
        {
            ScriptCompiler.Assemblies = new[]
            {
                typeof(Rat).Assembly,
                typeof(ScriptCompiler).Assembly
            };
        }

        [Fact]
        public void ParseReadsVisitConditionsAmbushTuningAndRewardDecoration()
        {
            const string json = @"{
                ""kind"": ""quest"",
                ""name"": ""Gap Test"",
                ""title"": ""Gap Test"",
                ""objectives"": [
                    {
                        ""kind"": ""visit"",
                        ""name"": ""the shrine"",
                        ""location"": ""100,200"",
                        ""radius"": 6,
                        ""onFoot"": true,
                        ""night"": true
                    },
                    {
                        ""kind"": ""ambush"",
                        ""name"": ""the guardian"",
                        ""type"": ""Rat"",
                        ""location"": ""100,200"",
                        ""spawnAtPlayer"": true,
                        ""alone"": true,
                        ""amount"": 2
                    }
                ],
                ""rewards"": [
                    {
                        ""kind"": ""item"",
                        ""type"": ""GoldRing"",
                        ""amount"": 1,
                        ""name"": ""a ring"",
                        ""hue"": 1157,
                        ""itemName"": ""the ring of testing""
                    }
                ]
            }";

            using JsonDocument document = JsonDocument.Parse(json);

            QuestDefinition definition = QuestDefinitions.Parse(
                document.RootElement,
                "gap-test",
                out string error);

            Assert.Null(error);
            Assert.NotNull(definition);
            Assert.Equal(2, definition.Objectives.Count);

            QuestObjectiveDefinition visit = definition.Objectives[0];
            Assert.True(visit.OnFoot);
            Assert.True(visit.Night);
            Assert.False(visit.SpawnAtPlayer);
            Assert.False(visit.Alone);

            QuestObjectiveDefinition ambush = definition.Objectives[1];
            Assert.True(ambush.SpawnAtPlayer);
            Assert.True(ambush.Alone);
            Assert.False(ambush.OnFoot);
            Assert.False(ambush.Night);

            QuestRewardDefinition reward = definition.Rewards[0];
            Assert.Equal(1157, reward.Hue);
            Assert.Equal("the ring of testing", reward.ItemName);
        }

        [Fact]
        public void ValidateRejectsConditionsOnTheWrongKindAndBadRewardDecoration()
        {
            var definition = new QuestDefinition
            {
                Id = "gap-test",
                Name = "Gap Test"
            };

            definition.Objectives.Add(
                new QuestObjectiveDefinition
                {
                    Kind = "slay",
                    TypeName = "Rat",
                    Name = "rat",
                    Amount = 1,
                    OnFoot = true,
                    Alone = true
                });

            definition.Rewards.Add(
                new QuestRewardDefinition
                {
                    Kind = "gold",
                    Amount = 10,
                    Hue = 70000,
                    ItemName = "too much"
                });

            List<string> issues = QuestDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.Contains("onFoot and night only apply to a visit objective."));
            Assert.Contains(
                issues,
                issue => issue.Contains("spawnAtPlayer and alone only apply to an ambush objective."));
            Assert.Contains(issues, issue => issue.Contains("hue must be 0-65535."));
            Assert.Contains(
                issues,
                issue => issue.Contains("itemName only applies to an item reward."));
        }

        [Fact]
        public void ValidateAcceptsVisitConditionsAmbushTuningAndHuedReward()
        {
            var definition = new QuestDefinition
            {
                Id = "gap-test",
                Name = "Gap Test"
            };

            definition.Objectives.Add(
                new QuestObjectiveDefinition
                {
                    Kind = "visit",
                    Name = "the shrine",
                    Location = "100,200",
                    Radius = 4,
                    OnFoot = true,
                    Night = true
                });

            definition.Objectives.Add(
                new QuestObjectiveDefinition
                {
                    Kind = "ambush",
                    Name = "the guardian",
                    TypeName = "Rat",
                    Location = "100,200",
                    Radius = 4,
                    Amount = 1,
                    SpawnAtPlayer = true,
                    Alone = true
                });

            definition.Rewards.Add(
                new QuestRewardDefinition
                {
                    Kind = "item",
                    TypeName = "GoldRing",
                    Amount = 1,
                    Hue = 1157,
                    ItemName = "the ring of testing"
                });

            List<string> issues = QuestDefinitions.Validate(definition);

            Assert.True(
                issues.Count == 0,
                "Unexpected issues: " + string.Join("; ", issues));
        }

        [Fact]
        public void PrototypeQuestCarriesTheNewFieldsIntoItsObjectivesAndRewards()
        {
            var definition = new QuestDefinition
            {
                Id = "gap-test",
                Name = "Gap Test"
            };

            definition.Objectives.Add(
                new QuestObjectiveDefinition
                {
                    Kind = "visit",
                    Name = "the shrine",
                    Location = "100,200",
                    Radius = 4,
                    OnFoot = true,
                    Night = true
                });

            definition.Objectives.Add(
                new QuestObjectiveDefinition
                {
                    Kind = "ambush",
                    Name = "the guardian",
                    TypeName = "Rat",
                    Location = "100,200",
                    Radius = 4,
                    Amount = 1,
                    SpawnAtPlayer = true,
                    Alone = true
                });

            definition.Rewards.Add(
                new QuestRewardDefinition
                {
                    Kind = "item",
                    TypeName = "GoldRing",
                    Amount = 1,
                    Hue = 1157,
                    ItemName = "the ring of testing"
                });

            var quest = new PrototypeQuest(definition);

            Assert.Equal(2, quest.Objectives.Count);

            var visit = Assert.IsType<VisitObjective>(quest.Objectives[0]);
            Assert.True(visit.OnFoot);
            Assert.True(visit.Night);

            var ambush = Assert.IsType<AmbushObjective>(quest.Objectives[1]);
            Assert.True(ambush.SpawnAtPlayer);
            Assert.True(ambush.Alone);

            Assert.Single(quest.Rewards);

            var reward = Assert.IsType<DocumentReward>(quest.Rewards[0]);
            Assert.Equal(1157, reward.ItemHue);
            Assert.Equal("the ring of testing", reward.ItemName);
        }

        [Fact]
        public void NightHoursAreTwentyTwoToFour()
        {
            Assert.True(VisitObjective.IsNightHours(22));
            Assert.True(VisitObjective.IsNightHours(23));
            Assert.True(VisitObjective.IsNightHours(0));
            Assert.True(VisitObjective.IsNightHours(3));
            Assert.False(VisitObjective.IsNightHours(4));
            Assert.False(VisitObjective.IsNightHours(12));
            Assert.False(VisitObjective.IsNightHours(21));
        }
    }
}
