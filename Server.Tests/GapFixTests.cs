// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

using Server.Crucible.Content;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Events;
using Server.Crucible.Frameworks.Prototyping;
using Server.Crucible.Frameworks.Quests;
using Server.Engines.JsonSpawner;
using Server.Mobiles;

using Xunit;

namespace Server.Tests
{
    public class GapFixTests
    {
        [Fact]
        public void BuildPassNodeReachedFromEventIsRefused()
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

            List<string> errors =
                PrototypeGraph.DoubleRunErrors(document.RootElement);

            Assert.Single(errors);
            Assert.Contains("stats", errors[0]);
            Assert.Contains("creature.stats", errors[0]);
            Assert.DoesNotContain("looseGold", errors[0]);
        }

        [Fact]
        public void UniqueFlagIsReadFromTheDefinitionFile()
        {
            string directory = Path.Combine(
                Core.BaseDirectory,
                "Encyclopedia",
                "creatures");

            string uniqueFile = Path.Combine(directory, "gap-unique-probe.json");
            string normalFile = Path.Combine(directory, "gap-normal-probe.json");

            Directory.CreateDirectory(directory);
            File.WriteAllText(
                uniqueFile,
                "{\"kind\":\"creature\",\"id\":\"gap-unique-probe\",\"unique\":true}");
            File.WriteAllText(
                normalFile,
                "{\"kind\":\"creature\",\"id\":\"gap-normal-probe\",\"unique\":false}");

            try
            {
                Assert.True(UniqueSpawns.IsUnique("gap-unique-probe"));
                Assert.False(UniqueSpawns.IsUnique("gap-normal-probe"));
                Assert.False(UniqueSpawns.IsUnique("gap-missing-probe"));
            }
            finally
            {
                File.Delete(uniqueFile);
                File.Delete(normalFile);
            }
        }

        [Fact]
        public void SafeOverrideListRefusesUnlistedWritableProperties()
        {
            ScriptCompiler.Assemblies = new[]
            {
                typeof(Server.Mobiles.Orc).Assembly,
                typeof(ScriptCompiler).Assembly
            };

            using JsonDocument document = JsonDocument.Parse(
                """
                {
                  "name": "Gap Safe Probe",
                  "kind": "creature",
                  "baseType": "Orc",
                  "overrides": {
                    "Name": "Safe Probe",
                    "Hits": "100",
                    "Blessed": "true"
                  }
                }
                """);

            List<string> errors = PrototypeApi.Validate(document.RootElement);

            string error = Assert.Single(errors);
            Assert.Contains("Blessed", error);
            Assert.Contains("safe override list", error);
            Assert.True(PrototypeApi.IsSafeOverride("Hits"));
            Assert.True(PrototypeApi.IsSafeOverride("Attributes.CastSpeed"));
            Assert.False(PrototypeApi.IsSafeOverride("Blessed"));
            Assert.False(PrototypeApi.IsSafeOverride("Map"));
        }

        [Fact]
        public void GraphAttachmentCooldownsSurviveSerialize()
        {
            string file = Path.Combine(
                Path.GetTempPath(),
                "nexusuo-cooldown-" + Guid.NewGuid().ToString("N") + ".bin");

            try
            {
                var original = new PrototypeGraphAttachment("gap-probe");

                Assert.True(original.TryCooldown("n1", 120));
                Assert.False(original.TryCooldown("n1", 120));

                using (var writer = new BinaryFileWriter(file, true))
                {
                    original.Serialize(writer);
                }

                var loaded = new PrototypeGraphAttachment();

                using (var stream = File.OpenRead(file))
                using (var binary = new BinaryReader(stream))
                {
                    loaded.Deserialize(new BinaryFileReader(binary));
                }

                Assert.Equal("gap-probe", loaded.DefinitionId);
                Assert.False(loaded.TryCooldown("n1", 120));
                Assert.True(loaded.TryCooldown("n2", 120));
                Assert.False(loaded.TryCooldown("n2", 120));
            }
            finally
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }

        [Fact]
        public void NamedRouteResolves()
        {
            const string nodeId = "gap-probe-named-route";
            const string routeId = "gap-probe-route-store";

            var definition = new SpawnDefinition
            {
                Id = nodeId,
                MapName = "Trammel",
                RouteId = routeId
            };

            var route = new SpawnRoute
            {
                Id = routeId,
                MapName = "Trammel",
                Points = new List<SpawnRoutePoint>
                {
                    new SpawnRoutePoint(new Point3D(100, 200, 0)),
                    new SpawnRoutePoint(new Point3D(120, 200, 0))
                }
            };

            SpawnRouteStore.Put(route);
            JsonSpawnerEngine.Definitions[nodeId] = definition;

            try
            {
                Assert.True(SpawnRouteStore.IsValidId("route-1"));
                Assert.False(SpawnRouteStore.IsValidId("bad id"));
                Assert.False(SpawnRouteStore.IsValidId(""));

                InvasionRoute.RoutePlan plan = InvasionRoute.ResolveRoute(definition);

                Assert.NotNull(plan);
                Assert.Equal(2, plan.Points.Count);
                Assert.False(plan.Patrol);
                Assert.Equal(routeId, plan.RouteId);
                Assert.True(InvasionRoute.HasRoute(definition));

                definition.MapName = "Felucca";
                Assert.Null(InvasionRoute.ResolveRoute(definition));
                Assert.False(InvasionRoute.HasRoute(definition));

                definition.MapName = "Trammel";
                definition.RouteId = "gap-missing-route";
                Assert.Null(InvasionRoute.ResolveRoute(definition));
                Assert.False(InvasionRoute.HasRoute(definition));
            }
            finally
            {
                JsonSpawnerEngine.Definitions.Remove(nodeId);
                SpawnRouteStore.Remove(routeId);
            }
        }

        [Fact]
        public void RoutedCreatureGateEligibility()
        {
            const string nodeId = "gap-gate-moongate-node";
            const string routeId = "gap-gate-moongate-route";

            var definition = new SpawnDefinition
            {
                Id = nodeId,
                MapName = "Trammel",
                RouteId = routeId
            };
            var route = new SpawnRoute
            {
                Id = routeId,
                MapName = "Trammel",
                Points = new List<SpawnRoutePoint>
                {
                    new SpawnRoutePoint(new Point3D(100, 200, 0)),
                    new SpawnRoutePoint(new Point3D(120, 200, 0))
                }
            };

            SpawnRouteStore.Put(route);
            JsonSpawnerEngine.Definitions[nodeId] = definition;

            var attachment = new JsonSpawnerAttachment(nodeId, "entry-1", "Orc")
            {
                RouteId = routeId,
                RouteIndex = 0
            };
            var plain = new JsonSpawnerAttachment("gap-plain-node", "entry-1", "Orc")
            {
                RouteIndex = 0
            };

            try
            {
                Assert.True(InvasionRoute.IsRoutedAttachment(attachment));
                Assert.False(InvasionRoute.IsRoutedAttachment(null));
                Assert.False(InvasionRoute.IsRoutedAttachment(plain));

                attachment.RouteId = "gap-missing-route";
                Assert.True(InvasionRoute.IsRoutedAttachment(attachment));

                attachment.RouteId = routeId;
                attachment.SpawnerId = "gap-missing-node";
                Assert.False(InvasionRoute.IsRoutedAttachment(attachment));

                attachment.SpawnerId = nodeId;
                attachment.RouteIndex = JsonSpawnerAttachment.RouteIndexSettled;
                Assert.False(InvasionRoute.IsRoutedAttachment(attachment));

                definition.RoutePatrol = true;
                Assert.True(InvasionRoute.IsRoutedAttachment(attachment));
            }
            finally
            {
                JsonSpawnerEngine.Definitions.Remove(nodeId);
                SpawnRouteStore.Remove(routeId);
            }
        }

        [Fact]
        public void RouteIdIsWrittenOnlyWhenSet()
        {
            string plain = JsonSerializer.Serialize(new SpawnDefinition { Id = "gap-plain" });
            string routed = JsonSerializer.Serialize(
                new SpawnDefinition { Id = "gap-routed", RouteId = "gap-route" });

            Assert.DoesNotContain("\"RouteId\"", plain);
            Assert.Contains("\"RouteId\":\"gap-route\"", routed);
        }

        [Fact]
        public void DefaultRouteFieldsAreOmittedFromSavedNodes()
        {
            string plain = JsonSerializer.Serialize(new SpawnDefinition { Id = "gap-plain" });

            Assert.DoesNotContain("\"Kind\"", plain);
            Assert.DoesNotContain("\"Route\"", plain);
            Assert.DoesNotContain("\"RoutePatrol\"", plain);

            string invasion = JsonSerializer.Serialize(
                new SpawnDefinition
                {
                    Id = "gap-invasion",
                    Kind = InvasionRoute.InvasionKind,
                    Route = new List<Point3D> { new Point3D(1450, 1700, 0) },
                    RoutePatrol = true
                });

            Assert.Contains("\"Kind\":\"invasion\"", invasion);
            Assert.Contains("\"Route\":[", invasion);
            Assert.Contains("\"RoutePatrol\":true", invasion);

            var loaded = JsonSerializer.Deserialize<SpawnDefinition>(invasion);
            Assert.Equal(InvasionRoute.InvasionKind, loaded.Kind);
            Assert.Single(loaded.Route);
            Assert.True(loaded.RoutePatrol);

            var plainLoaded = JsonSerializer.Deserialize<SpawnDefinition>(plain);
            Assert.Equal("standard", plainLoaded.Kind);
            Assert.Empty(plainLoaded.Route);
            Assert.False(plainLoaded.RoutePatrol);
        }

        [Fact]
        public void ArrivalEventIsWrittenOnlyWhenSet()
        {
            string plain = JsonSerializer.Serialize(new SpawnDefinition { Id = "gap-plain" });
            string hooked = JsonSerializer.Serialize(
                new SpawnDefinition
                {
                    Id = "gap-hooked",
                    ArrivalEvent = "top-prize-test"
                });

            Assert.DoesNotContain("\"ArrivalEvent\"", plain);
            Assert.Contains("\"ArrivalEvent\":\"top-prize-test\"", hooked);
        }

        [Fact]
        public void ArrivalEventContributesAnEventReference()
        {
            var definition = new SpawnDefinition
            {
                Id = "gap-arrival-reference",
                ArrivalEvent = " top-prize-test "
            };

            ContentDescriptor descriptor = SpawnContentSource.Describe(definition);

            Assert.NotNull(descriptor);

            ContentReference reference = Assert.Single(
                descriptor.References,
                item => item.Field == "ArrivalEvent");

            Assert.Equal("event:top-prize-test", reference.Id);
            Assert.Equal(ContentKind.Event, reference.Kind);
            Assert.True(reference.Required);
        }

        [Fact]
        public void FailureEventAndTimeoutAreWrittenOnlyWhenSet()
        {
            string plain = JsonSerializer.Serialize(new SpawnDefinition { Id = "gap-plain" });
            string hooked = JsonSerializer.Serialize(
                new SpawnDefinition
                {
                    Id = "gap-failure-hooked",
                    FailureEvent = "top-prize-fail",
                    FailureTimeout = TimeSpan.FromSeconds(30)
                });

            Assert.DoesNotContain("\"FailureEvent\"", plain);
            Assert.DoesNotContain("\"FailureTimeout\"", plain);
            Assert.Contains("\"FailureEvent\":\"top-prize-fail\"", hooked);

            var loaded = JsonSerializer.Deserialize<SpawnDefinition>(hooked);

            Assert.Equal("top-prize-fail", loaded.FailureEvent);
            Assert.Equal(TimeSpan.FromSeconds(30), loaded.FailureTimeout);
        }

        [Fact]
        public void FailureEventContributesAnEventReference()
        {
            var definition = new SpawnDefinition
            {
                Id = "gap-failure-reference",
                FailureEvent = " top-prize-fail "
            };

            ContentDescriptor descriptor = SpawnContentSource.Describe(definition);

            Assert.NotNull(descriptor);

            ContentReference reference = Assert.Single(
                descriptor.References,
                item => item.Field == "FailureEvent");

            Assert.Equal("event:top-prize-fail", reference.Id);
            Assert.Equal(ContentKind.Event, reference.Kind);
            Assert.True(reference.Required);
        }

        [Fact]
        public void FailureTimeoutDefaultsToFiveMinutes()
        {
            Assert.Equal(300, InvasionRoute.DefaultFailureTimeoutSeconds);
            Assert.Equal(
                TimeSpan.FromMinutes(5),
                InvasionRoute.FailureTimeoutFor(new SpawnDefinition()));
            Assert.Equal(
                TimeSpan.FromSeconds(12),
                InvasionRoute.FailureTimeoutFor(
                    new SpawnDefinition { FailureTimeout = TimeSpan.FromSeconds(12) }));
        }

        [Fact]
        public void SpawnerAttachmentRouteIndexSurvivesSerialize()
        {
            string file = Path.Combine(
                Path.GetTempPath(),
                "nexusuo-spawner-" + Guid.NewGuid().ToString("N") + ".bin");

            try
            {
                var original = new JsonSpawnerAttachment("node-1", "entry-1", "Orc")
                {
                    RouteId = "gap-route",
                    RouteIndex = 3,
                    RouteLeg = 2,
                    RouteProgressSeq = 7,
                    ArrivalEventFired = true,
                    FailureEventFired = true
                };

                using (var writer = new BinaryFileWriter(file, true))
                {
                    original.Serialize(writer);
                }

                var loaded = new JsonSpawnerAttachment();

                using (var stream = File.OpenRead(file))
                using (var binary = new BinaryReader(stream))
                {
                    loaded.Deserialize(new BinaryFileReader(binary));
                }

                Assert.Equal("node-1", loaded.SpawnerId);
                Assert.Equal("entry-1", loaded.SpawnEntryId);
                Assert.Equal("Orc", loaded.TemplateName);
                Assert.Equal("gap-route", loaded.RouteId);
                Assert.Equal(3, loaded.RouteIndex);
                Assert.Equal(2, loaded.RouteLeg);
                Assert.Equal(7, loaded.RouteProgressSeq);
                Assert.True(loaded.ArrivalEventFired);
                Assert.True(loaded.FailureEventFired);
            }
            finally
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }

        [Fact]
        public void RouteProgressIndexMatchesWaypointBoundary()
        {
            Assert.Equal(2, InvasionRoute.PersistRouteIndex(false, 2));
            Assert.Equal(2, InvasionRoute.PersistRouteIndex(true, 2));
            Assert.Equal(
                JsonSpawnerAttachment.RouteIndexSettled,
                InvasionRoute.PersistRouteIndex(false, -1));
            Assert.Equal(0, InvasionRoute.PersistRouteIndex(true, -1));
        }

        [Fact]
        public void SingleFacetRouteKeepsOldJsonShape()
        {
            var single = new SpawnRoute
            {
                Id = "gap-single",
                MapName = "Trammel",
                Points = new List<SpawnRoutePoint>
                {
                    new SpawnRoutePoint(new Point3D(10, 20, 0)),
                    new SpawnRoutePoint(new Point3D(30, 40, 0))
                }
            };
            var multi = new SpawnRoute
            {
                Id = "gap-multi",
                MapName = "Trammel",
                Points = new List<SpawnRoutePoint>
                {
                    new SpawnRoutePoint(new Point3D(10, 20, 0)),
                    new SpawnRoutePoint(new Point3D(30, 40, 0), "Felucca")
                }
            };

            string singleJson = JsonSerializer.Serialize(single);
            string multiJson = JsonSerializer.Serialize(multi);

            Assert.DoesNotContain("MapName\":\"Felucca", singleJson);
            Assert.DoesNotContain("StartMapName", singleJson);
            Assert.Contains("MapName\":\"Felucca", multiJson);
            Assert.DoesNotContain("StartMapName", multiJson);
        }

        [Fact]
        public void MultiFacetRouteSplitsIntoLegy()
        {
            const string nodeId = "gap-probe-multi-facet-route";
            const string routeId = "gap-probe-multi-facet-store";
            var definition = new SpawnDefinition
            {
                Id = nodeId,
                MapName = "Trammel",
                RouteId = routeId
            };
            var route = new SpawnRoute
            {
                Id = routeId,
                MapName = "Trammel",
                Points = new List<SpawnRoutePoint>
                {
                    new SpawnRoutePoint(new Point3D(100, 200, 0)),
                    new SpawnRoutePoint(new Point3D(110, 200, 0)),
                    new SpawnRoutePoint(new Point3D(300, 400, 0), "Felucca"),
                    new SpawnRoutePoint(new Point3D(310, 400, 0), "Felucca"),
                    new SpawnRoutePoint(new Point3D(120, 200, 0))
                }
            };

            SpawnRouteStore.Put(route);
            JsonSpawnerEngine.Definitions[nodeId] = definition;

            try
            {
                InvasionRoute.RoutePlan plan = InvasionRoute.ResolveRoute(definition);

                Assert.NotNull(plan);
                Assert.Equal(5, plan.Points.Count);
                Assert.Equal(3, plan.Legs.Count);
                Assert.Equal("Trammel", plan.Legs[0].MapName);
                Assert.Equal(2, plan.Legs[0].Count);
                Assert.Equal("Felucca", plan.Legs[1].MapName);
                Assert.Equal(2, plan.Legs[1].StartIndex);
                Assert.Equal("Trammel", plan.Legs[2].MapName);
                Assert.Equal(4, plan.Legs[2].StartIndex);
                Assert.True(route.UsesMap("Felucca"));
                Assert.False(route.UsesMap("Malas"));

                // Nodes still start on the route's start facet.
                definition.MapName = "Felucca";
                Assert.Null(InvasionRoute.ResolveRoute(definition));
            }
            finally
            {
                JsonSpawnerEngine.Definitions.Remove(nodeId);
                SpawnRouteStore.Remove(routeId);
            }
        }

        [Fact]
        public void MultiFacetRoutePointEditsKeepStartMap()
        {
            var route = new SpawnRoute
            {
                Id = "gap-multi-edit",
                MapName = "Trammel",
                Points = new List<SpawnRoutePoint>
                {
                    new SpawnRoutePoint(new Point3D(10, 20, 0)),
                    new SpawnRoutePoint(new Point3D(30, 40, 0))
                }
            };

            Assert.True(SpawnRouteStore.TryEditRoutePoint(
                route,
                "append",
                0,
                new Point3D(100, 200, 0),
                "Felucca",
                out string error));
            Assert.Null(error);
            Assert.Null(route.Points[0].MapName);
            Assert.Equal("Felucca", route.Points[2].MapName);
            Assert.Equal("Felucca", route.PointMapAt(2));
            Assert.Equal("Trammel", route.PointMapAt(1));

            Assert.False(SpawnRouteStore.TryEditRoutePoint(
                route,
                "move",
                2,
                new Point3D(101, 201, 0),
                "Trammel",
                out error));
            Assert.Contains("Felucca", error);
            Assert.True(SpawnRouteStore.TryEditRoutePoint(
                route,
                "move",
                2,
                new Point3D(101, 201, 0),
                "Felucca",
                out error));
            Assert.Equal("Felucca", route.Points[2].MapName);

            Assert.False(SpawnRouteStore.TryEditRoutePoint(
                route,
                "insert",
                0,
                new Point3D(5, 5, 0),
                "Felucca",
                out error));
            Assert.Contains("start map", error, StringComparison.OrdinalIgnoreCase);

            var twoMap = new SpawnRoute
            {
                Id = "gap-two-map",
                MapName = "Trammel",
                Points = new List<SpawnRoutePoint>
                {
                    new SpawnRoutePoint(new Point3D(1, 1, 0)),
                    new SpawnRoutePoint(new Point3D(2, 2, 0), "Felucca")
                }
            };

            Assert.False(SpawnRouteStore.TryEditRoutePoint(
                twoMap,
                "delete",
                0,
                default,
                "Trammel",
                out error));
            Assert.Contains("start map", error, StringComparison.OrdinalIgnoreCase);

            Assert.True(SpawnRouteStore.TryEditRoutePoint(
                route,
                "delete",
                2,
                default,
                "Felucca",
                out error));
            Assert.Equal(2, route.Points.Count);

            var empty = new SpawnRoute { Id = "gap-empty", MapName = "Trammel" };

            Assert.False(SpawnRouteStore.TryEditRoutePoint(
                empty,
                "append",
                0,
                new Point3D(1, 2, 0),
                "Felucca",
                out error));
            Assert.Contains("start map", error, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void ResetRouteOutcomeClearsLatchesAndTimer()
        {
            var state = new ActiveSpawnState(new SpawnDefinition())
            {
                ArrivalHandled = true,
                FailureHandled = true,
                FailureFired = true,
                FailureProgressKey = 123,
                FailureProgressSet = true,
                FailureProgressSinceUtc = DateTime.UtcNow.AddMinutes(-10)
            };

            state.ResetRouteOutcome();

            Assert.False(state.ArrivalHandled);
            Assert.False(state.FailureHandled);
            Assert.False(state.FailureFired);
            Assert.Equal(0, state.FailureProgressKey);
            Assert.False(state.FailureProgressSet);
            Assert.True(DateTime.UtcNow - state.FailureProgressSinceUtc < TimeSpan.FromSeconds(5));
        }

        [Fact]
        public void NavCrowdGetsLongerPatienceThanABlock()
        {
            Assert.Equal(15000, BaseAI.NavStuckMs);
            Assert.Equal(60000, BaseAI.NavCrowdStuckMs);
            Assert.Equal(15000, BaseAI.NavStuckLimitMs(false));
            Assert.Equal(60000, BaseAI.NavStuckLimitMs(true));
            Assert.True(BaseAI.NavStuckMs < BaseAI.NavCrowdStuckMs);
        }

        [Fact]
        public void AbandonedWaypointMessageNamesNodeAndPoint()
        {
            string message = InvasionRoute.AbandonedWaypointMessage(
                "britain-orc-invasion",
                "Orc",
                1,
                new Point2D(1450, 1700),
                "Trammel",
                15);

            Assert.Equal(
                "[Invasion] britain-orc-invasion: Orc abandoned waypoint 2 at " +
                "1450,1700 on Trammel after 15s without changing tile.",
                message);
        }

        [Fact]
        public void AbandonedWaypointIsWrittenToActivityLog()
        {
            InvasionRoute.RecordAbandoned(
                "gap-abandoned-node",
                "Orc",
                1,
                new Point2D(1450, 1700),
                "Trammel",
                15);

            Assert.Contains(
                EventEngine.LogSnapshot(50),
                entry => entry.EventId == "gap-abandoned-node" &&
                         !entry.Ok &&
                         entry.Message ==
                         "Orc abandoned waypoint 2 at 1450,1700 on Trammel after " +
                         "15s without changing tile.");
        }

        [Fact]
        public void NavPointHeightDecidesReachedAndSkip()
        {
            var high = new Point3D(1450, 1700, 20);

            Assert.False(BaseAI.AtNavPoint(1450, 1700, 0, high, true));
            Assert.True(BaseAI.AtNavPoint(1450, 1700, 12, high, true));
            Assert.True(BaseAI.AtNavPoint(1450, 1700, 0, high, false));
            Assert.False(BaseAI.SameNavHeight(0, 20));
            Assert.True(BaseAI.SameNavHeight(12, 20));
        }

        [Fact]
        public void NearestRouteWaypointUsesHeight()
        {
            var route = new List<Point3D>
            {
                new Point3D(1450, 1700, 0),
                new Point3D(1450, 1700, 20),
                new Point3D(1460, 1700, 20)
            };

            Assert.Equal(1, InvasionRoute.NearestIndex(route, new Point3D(1450, 1700, 22)));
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
        public void RoutePointEditTouchesOnlyOnePoint()
        {
            var points = new List<Point3D>
            {
                new Point3D(10, 20, 0),
                new Point3D(30, 40, 5)
            };

            Assert.True(SpawnRouteStore.TryEditPoint(
                points,
                "append",
                0,
                new Point3D(50, 60, 9),
                out string error));
            Assert.Null(error);
            Assert.Equal(3, points.Count);
            Assert.Equal(50, points[2].X);
            Assert.Equal(60, points[2].Y);
            Assert.Equal(9, points[2].Z);

            Assert.True(SpawnRouteStore.TryEditPoint(
                points,
                "move",
                1,
                new Point3D(35, 45, 7),
                out error));
            Assert.Null(error);
            Assert.Equal(3, points.Count);
            Assert.Equal(10, points[0].X);
            Assert.Equal(35, points[1].X);
            Assert.Equal(45, points[1].Y);
            Assert.Equal(7, points[1].Z);
            Assert.Equal(50, points[2].X);

            Assert.True(SpawnRouteStore.TryEditPoint(
                points,
                "delete",
                1,
                default,
                out error));
            Assert.Null(error);
            Assert.Equal(2, points.Count);
            Assert.Equal(10, points[0].X);
            Assert.Equal(50, points[1].X);

            Assert.True(SpawnRouteStore.TryEditPoint(
                points,
                "insert",
                1,
                new Point3D(99, 88, 3),
                out error));
            Assert.Null(error);
            Assert.Equal(3, points.Count);
            Assert.Equal(99, points[1].X);
            Assert.Equal(50, points[2].X);
        }

        [Fact]
        public void RoutePointEditRefusesBadIndexLastPinAndCap()
        {
            var one = new List<Point3D>
            {
                new Point3D(1, 2, 0)
            };

            Assert.False(SpawnRouteStore.TryEditPoint(
                one,
                "delete",
                0,
                default,
                out string error));
            Assert.Contains("at least one pin", error, StringComparison.OrdinalIgnoreCase);

            Assert.False(SpawnRouteStore.TryEditPoint(
                one,
                "move",
                1,
                new Point3D(3, 4, 0),
                out error));
            Assert.Contains("out of range", error, StringComparison.OrdinalIgnoreCase);

            Assert.False(SpawnRouteStore.TryEditPoint(
                one,
                "insert",
                2,
                new Point3D(3, 4, 0),
                out error));
            Assert.Contains("out of range", error, StringComparison.OrdinalIgnoreCase);

            Assert.False(SpawnRouteStore.TryEditPoint(
                one,
                "unknown",
                0,
                new Point3D(3, 4, 0),
                out error));
            Assert.Contains("unknown", error, StringComparison.OrdinalIgnoreCase);

            var full = new List<Point3D>();

            for (int i = 0; i < SpawnRouteStore.MaxPoints; i++)
            {
                full.Add(new Point3D(i, 0, 0));
            }

            Assert.False(SpawnRouteStore.TryEditPoint(
                full,
                "append",
                0,
                new Point3D(1, 1, 0),
                out error));
            Assert.Contains("1000", error);
            Assert.Equal(SpawnRouteStore.MaxPoints, full.Count);

            Assert.False(SpawnRouteStore.TryEditPoint(
                full,
                "insert",
                0,
                new Point3D(1, 1, 0),
                out error));
            Assert.Contains("1000", error);
            Assert.Equal(SpawnRouteStore.MaxPoints, full.Count);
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
