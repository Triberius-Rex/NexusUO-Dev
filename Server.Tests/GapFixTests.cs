using System;
using System.Collections.Generic;
using System.Text.Json;

using Server.Crucible.Frameworks.Events;
using Server.Crucible.Frameworks.Prototyping;
using Server.Crucible.Frameworks.Quests;
using Server.Engines.JsonSpawner;

using Xunit;

namespace Server.Tests
{
    public class GapFixTests
    {
        [Fact]
        public void BuildPassNodeReachedFromEventIsWarned()
        {
            using JsonDocument document = JsonDocument.Parse(
                """
                {
                  "nodes": [
                    { "id": "onDeath", "type": "event.onDeath" },
                    { "id": "stats", "type": "creature.stats" },
                    { "id": "looseGold", "type": "loot.gold" }
                  ],
                  "connections": [
                    {
                      "from": { "node": "onDeath", "pin": "Out" },
                      "to": { "node": "stats", "pin": "In" }
                    }
                  ]
                }
                """);

            List<string> warnings =
                PrototypeGraph.DoubleRunWarnings(document.RootElement);

            Assert.Single(warnings);
            Assert.Contains("stats", warnings[0]);
            Assert.Contains("creature.stats", warnings[0]);
            Assert.DoesNotContain("looseGold", warnings[0]);
        }

        [Fact]
        public void RouteGuardFindsAnInvasionNodeAndFormatsItsWarning()
        {
            const string id = "gap-probe-route";

            var definition = new SpawnDefinition
            {
                Id = id,
                Kind = InvasionRoute.InvasionKind
            };

            JsonSpawnerEngine.Definitions[id] = definition;

            try
            {
                Assert.True(JsonSpawnerAdmin.HasLiveRouteNodes(out List<string> ids));
                Assert.Contains(id, ids);

                string warning = JsonSpawnerAdmin.LiveRouteWarning(ids, "BuildWorld");
                Assert.Contains("BuildWorld", warning);
                Assert.Contains(id, warning);
            }
            finally
            {
                JsonSpawnerEngine.Definitions.Remove(id);
            }
        }

        [Fact]
        public void RepeatingEventWithRewardStepGetsANote()
        {
            var definition = new EventDefinition
            {
                Id = "gap-probe-event",
                Name = "Gap Probe Event",
                DurationMinutes = 10,
                RepeatMinutes = 5
            };

            definition.Steps.Add(
                new EventStep
                {
                    Id = "step-1",
                    AtMinutes = 0,
                    Kind = "reward",
                    Missed = "skip",
                    Item = "ringofthecircle",
                    Amount = 1,
                    Objective = 0,
                    MinProgress = 1
                });

            List<string> issues = EventDefinitions.Validate(definition);

            Assert.Contains(
                issues,
                issue => issue.StartsWith(
                    "note: repeat is greater than 0",
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void QuestMinusOneRestartDelayIsAWarning()
        {
            var definition = new QuestDefinition
            {
                Id = "gap-probe-quest",
                RestartDelaySeconds = -1
            };

            List<string> issues = QuestDefinitions.Validate(definition);

            string warning = Assert.Single(
                issues,
                issue => QuestDefinitions.IsWarning(issue));

            Assert.StartsWith("warning:", warning, StringComparison.OrdinalIgnoreCase);
        }
    }
}
