// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;

using Server.Crucible.Content;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Events;

using Xunit;

namespace Server.Tests
{
    //
    // A spawner step creates a temporary spawn node for one definition at
    // a location. These tests cover the document checks, the canonical
    // fields, the node id and the content reference. The live create and
    // remove path is exercised against the running shard, not here.
    //
    public sealed class EventSpawnerTests
    {
        private static EventDefinition NewDefinition(string id)
        {
            return new EventDefinition
            {
                Id = id,
                Name = "Spawner Step Probe",
                DurationMinutes = 10
            };
        }

        private static EventStep SpawnerStep(
            string item,
            string where,
            int amount)
        {
            return new EventStep
            {
                Id = "spawn-force",
                AtMinutes = 0,
                Kind = "spawner",
                Missed = "skip",
                Item = item,
                Where = where,
                Amount = amount
            };
        }

        [Fact]
        public void SpawnerKindNeedsItemAmountAndWhere()
        {
            EventActionKind kind = EventActionKinds.Find("spawner");

            Assert.NotNull(kind);
            Assert.True(kind.NeedsItem);
            Assert.True(kind.NeedsAmount);
            Assert.True(kind.NeedsWhere);
            Assert.False(kind.NeedsNode);
        }

        [Fact]
        public void SpawnerNeedsALocation()
        {
            EventDefinition definition = NewDefinition("gap-spawner-probe");
            definition.Steps.Add(SpawnerStep("trinsic-invader", string.Empty, 10));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.StartsWith(
                    "error: step 1 (spawner) needs a location",
                    System.StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void SpawnerNeedsAnEncyclopediaDefinition()
        {
            EventDefinition definition = NewDefinition("gap-spawner-probe");
            definition.Steps.Add(
                SpawnerStep("no-such-creature", "1808,2781,Trammel", 10));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.Contains(
                    "is not in Encyclopedia/",
                    System.StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void SpawnerAmountMustBeOneToHundred()
        {
            EventDefinition definition = NewDefinition("gap-spawner-probe");
            definition.Steps.Add(
                SpawnerStep("trinsic-invader", "1808,2781,Trammel", 101));

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.Contains(
                    "amount must be between 1 and 100",
                    System.StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void SpawnerRoundTripsItemAmountAndWhere()
        {
            EventDefinition definition = NewDefinition("gap-spawner-probe");
            definition.Steps.Add(
                SpawnerStep("trinsic-invader", "1808,2781,Trammel", 15));

            string json = EventDefinitions.Serialize(definition);

            Assert.Contains("\"kind\": \"spawner\"", json);
            Assert.Contains("\"item\": \"trinsic-invader\"", json);
            Assert.Contains("\"amount\": 15", json);
            Assert.Contains("\"where\": \"1808,2781,Trammel\"", json);

            EventDefinition parsed = EventDefinitions.ParseDocument(
                json,
                out string id,
                out string error);

            Assert.Null(error);
            Assert.Equal("gap-spawner-probe", id);
            Assert.NotNull(parsed);

            EventStep step = Assert.Single(parsed.Steps);
            Assert.Equal("spawner", step.Kind);
            Assert.Equal("trinsic-invader", step.Item);
            Assert.Equal(15, step.Amount);
            Assert.Equal("1808,2781,Trammel", step.Where);
        }

        [Fact]
        public void SpawnerContributesATypeReference()
        {
            EventDefinition definition = NewDefinition("gap-spawner-probe");
            definition.Steps.Add(
                SpawnerStep("trinsic-invader", "1808,2781,Trammel", 15));

            ContentDescriptor descriptor = EventContentSource.Describe(definition);

            Assert.NotNull(descriptor);

            ContentReference reference = Assert.Single(
                descriptor.References,
                item => item.Field == "steps[1].item");

            Assert.Equal("trinsic-invader", reference.Id);
            Assert.Equal(ContentKind.Type, reference.Kind);
            Assert.True(reference.Required);
        }

        [Fact]
        public void SpawnerNodeIdIsDerivedFromEventAndStep()
        {
            Assert.Equal(
                "evt-trinsic-invasion-spawn-force",
                EventActionKinds.SpawnerNodeId(
                    "Trinsic-Invasion",
                    "spawn-force"));
        }
    }
}
