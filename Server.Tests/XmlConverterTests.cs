// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

using Server;
using Server.Engines.JsonSpawner;

using Xunit;

namespace Server.Tests
{
    //
    // The XML -> JSON converter is the only thing that turns XMLSpawner's MX
    // and PR into an entry's MaxCount and Weight, and it runs against a whole
    // folder, so these tests give it a scratch folder and read the file back.
    // ScriptCompiler.Assemblies is set so a template name resolves the way it
    // does in the shard; without that every entry is skipped as unknown.
    //
    public sealed class XmlConverterTests : IDisposable
    {
        private readonly string _root;

        public XmlConverterTests()
        {
            _root = Path.Combine(
                Path.GetTempPath(),
                "nexusuo-converter-tests",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(_root);

            ScriptCompiler.Assemblies = new[]
            {
                typeof(Server.Mobiles.Rat).Assembly,
                typeof(ScriptCompiler).Assembly
            };
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, true);
            }
            catch
            {
            }
        }

        private List<SpawnDefinition> Convert(string objects2, string nodeMaxCount)
        {
            string source = Path.Combine(_root, "in");
            string output = Path.Combine(_root, "out.json");

            Directory.CreateDirectory(source);

            string maxCount = String.IsNullOrEmpty(nodeMaxCount)
                ? String.Empty
                : $"<MaxCount>{nodeMaxCount}</MaxCount>";

            File.WriteAllText(
                Path.Combine(source, "scratch.xml"),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                "<Spawner><Points>" +
                "<Name>PoolTest#1</Name>" +
                "<UniqueId>pooltest-scratch-1</UniqueId>" +
                "<Map>Trammel</Map>" +
                "<CentreX>100</CentreX><CentreY>200</CentreY><CentreZ>0</CentreZ>" +
                "<Range>5</Range>" +
                maxCount +
                "<MinDelay>30</MinDelay><MaxDelay>60</MaxDelay>" +
                "<DelayInSec>true</DelayInSec>" +
                "<Objects2>" + objects2 + "</Objects2>" +
                "</Points></Spawner>");

            Assert.True(
                XmlToNativeJsonConverter.RunPrioritizedLayeredMigration(source, output),
                "the converter reported failure");

            return JsonSerializer.Deserialize<List<SpawnDefinition>>(
                File.ReadAllText(output));
        }

        [Fact]
        public void Mx_becomes_the_entry_maximum_and_pr_the_weight()
        {
            List<SpawnDefinition> defs = Convert(
                "Rat:MX=3:SB=0:PR=80" +
                ":OBJ=Hind,1:MX=2:PR=20" +
                ":OBJ=Troll:MX=1:PR=0",
                "4");

            Assert.Single(defs);

            SpawnDefinition def = defs[0];

            Assert.Equal("pooltest-scratch-1", def.Id);
            Assert.Equal(3, def.SpawnEntries.Count);

            Assert.Equal("Rat", def.SpawnEntries[0].TemplateName);
            Assert.Equal(3, def.SpawnEntries[0].MaxCount);
            Assert.Equal(80, def.SpawnEntries[0].Weight);

            Assert.Equal("Hind", def.SpawnEntries[1].TemplateName);
            Assert.Equal(2, def.SpawnEntries[1].MaxCount);
            Assert.Equal(20, def.SpawnEntries[1].Weight);
            Assert.Single(def.SpawnEntries[1].SpawnArguments);
            Assert.Equal("1", def.SpawnEntries[1].SpawnArguments[0]);

            Assert.Equal("Troll", def.SpawnEntries[2].TemplateName);
            Assert.Equal(1, def.SpawnEntries[2].MaxCount);

            //
            // PR=0 is "no weight", stored as 0 and counted as 1 by the fill.
            //
            Assert.Equal(0, def.SpawnEntries[2].Weight);
        }

        [Fact]
        public void The_node_maxcount_becomes_the_total_cap()
        {
            // sum MX is 6, so the node total is the smaller of 4 and 6.
            List<SpawnDefinition> defs = Convert(
                "Rat:MX=3:PR=80:OBJ=Hind:MX=2:PR=20:OBJ=Troll:MX=1",
                "4");

            Assert.Equal(4, defs[0].TotalCap);
        }

        [Fact]
        public void A_node_without_maxcount_has_no_total()
        {
            List<SpawnDefinition> defs = Convert(
                "Rat:MX=3:PR=80",
                null);

            Assert.Equal(0, defs[0].TotalCap);
            Assert.Equal(3, defs[0].SpawnEntries[0].MaxCount);
        }

        [Fact]
        public void A_total_larger_than_the_pool_is_the_pool()
        {
            // sum MX is 3, so the node total cannot be 10.
            List<SpawnDefinition> defs = Convert(
                "Rat:MX=2:OBJ=Hind:MX=1",
                "10");

            Assert.Equal(3, defs[0].TotalCap);
        }

        //
        // The command's own shape: a source folder and a destination file,
        // with no admin to send messages to. This is how a full migration
        // is run against a scratch copy.
        //
        [Fact]
        public void The_migration_command_writes_to_a_scratch_file()
        {
            string source = Path.Combine(_root, "command-in");
            string output = Path.Combine(_root, "command-out", "migrated.json");

            Directory.CreateDirectory(source);

            File.WriteAllText(
                Path.Combine(source, "scratch.xml"),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                "<Spawner><Points>" +
                "<Name>CommandTest#1</Name>" +
                "<UniqueId>pooltest-command-1</UniqueId>" +
                "<Map>Trammel</Map>" +
                "<CentreX>10</CentreX><CentreY>20</CentreY><CentreZ>0</CentreZ>" +
                "<Range>5</Range><MaxCount>2</MaxCount>" +
                "<Objects2>Rat:MX=2:PR=50:OBJ=Hind:MX=1:PR=10</Objects2>" +
                "</Points></Spawner>");

            Assert.True(JsonSpawnerAdmin.ExecuteMigrationSequence(null, source, output));

            Assert.True(File.Exists(output), "the destination file was not written");

            List<SpawnDefinition> defs = JsonSerializer.Deserialize<List<SpawnDefinition>>(
                File.ReadAllText(output));

            Assert.Single(defs);
            Assert.Equal(2, defs[0].TotalCap);
            Assert.Equal(2, defs[0].SpawnEntries[0].MaxCount);
            Assert.Equal(50, defs[0].SpawnEntries[0].Weight);
        }

        [Fact]
        public void Live_migration_preserves_route_fields_and_route_only_nodes()
        {
            string source = Path.Combine(_root, "route-in");
            string output = Path.Combine(_root, "route-out.json");

            Directory.CreateDirectory(source);

            File.WriteAllText(
                Path.Combine(source, "route.xml"),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                "<Spawner><Points>" +
                "<Name>RouteMatch#1</Name>" +
                "<UniqueId>route-match-1</UniqueId>" +
                "<Map>Trammel</Map>" +
                "<CentreX>100</CentreX><CentreY>200</CentreY><CentreZ>0</CentreZ>" +
                "<Range>5</Range>" +
                "<Objects2>Rat:MX=1</Objects2>" +
                "</Points></Spawner>");

            var existing = new List<SpawnDefinition>
            {
                new SpawnDefinition
                {
                    Id = "route-match-1",
                    MapName = "Trammel",
                    Kind = InvasionRoute.InvasionKind,
                    Route = new List<Point3D>
                    {
                        new Point3D(101, 201, 3),
                        new Point3D(110, 210, 4)
                    },
                    RoutePatrol = true,
                    RouteId = "named-route-1",
                    ArrivalEvent = "finale",
                    FailureEvent = "failed",
                    FailureTimeout = TimeSpan.FromSeconds(45)
                },
                new SpawnDefinition
                {
                    Id = "route-extra-1",
                    MapName = "Trammel",
                    Kind = InvasionRoute.InvasionKind,
                    Route = new List<Point3D>
                    {
                        new Point3D(300, 400, 5)
                    },
                    ArrivalEvent = "extra-finale"
                },
                new SpawnDefinition
                {
                    Id = "plain-extra",
                    MapName = "Trammel"
                }
            };

            Assert.True(
                XmlToNativeJsonConverter.RunPrioritizedLayeredMigration(
                    source,
                    output,
                    existing),
                "the converter reported failure");

            List<SpawnDefinition> defs = JsonSerializer.Deserialize<List<SpawnDefinition>>(
                File.ReadAllText(output));

            Assert.Equal(2, defs.Count);

            SpawnDefinition match = defs.Find(def => def.Id == "route-match-1");

            Assert.NotNull(match);
            Assert.Single(match.SpawnEntries);
            Assert.Equal("Rat", match.SpawnEntries[0].TemplateName);
            Assert.Equal(InvasionRoute.InvasionKind, match.Kind);
            Assert.Equal(2, match.Route.Count);
            Assert.Equal(101, match.Route[0].X);
            Assert.Equal(201, match.Route[0].Y);
            Assert.Equal(3, match.Route[0].Z);
            Assert.Equal(110, match.Route[1].X);
            Assert.True(match.RoutePatrol);
            Assert.Equal("named-route-1", match.RouteId);
            Assert.Equal("finale", match.ArrivalEvent);
            Assert.Equal("failed", match.FailureEvent);
            Assert.Equal(TimeSpan.FromSeconds(45), match.FailureTimeout);

            SpawnDefinition extra = defs.Find(def => def.Id == "route-extra-1");

            Assert.NotNull(extra);
            Assert.Equal(InvasionRoute.InvasionKind, extra.Kind);
            Assert.Single(extra.Route);
            Assert.Equal(300, extra.Route[0].X);
            Assert.Equal("extra-finale", extra.ArrivalEvent);
            Assert.Null(defs.Find(def => def.Id == "plain-extra"));
        }

        [Fact]
        public void Migration_skips_route_data_on_a_map_change_but_keeps_arrival_hook()
        {
            var migrated = new List<SpawnDefinition>
            {
                new SpawnDefinition
                {
                    Id = "moved-1",
                    MapName = "Felucca"
                },
                new SpawnDefinition
                {
                    Id = "arrival-1",
                    MapName = "Trammel"
                }
            };
            var existing = new List<SpawnDefinition>
            {
                new SpawnDefinition
                {
                    Id = "moved-1",
                    MapName = "Trammel",
                    Kind = InvasionRoute.InvasionKind,
                    Route = new List<Point3D>
                    {
                        new Point3D(1, 2, 3)
                    },
                    RoutePatrol = true,
                    RouteId = "old-route",
                    ArrivalEvent = "old-event"
                },
                new SpawnDefinition
                {
                    Id = "arrival-1",
                    MapName = "Trammel",
                    ArrivalEvent = "finale-1"
                }
            };

            XmlToNativeJsonConverter.PreserveRouteData(
                migrated,
                existing,
                out int copied,
                out int added,
                out int skippedMapChange);

            Assert.Equal(1, copied);
            Assert.Equal(0, added);
            Assert.Equal(1, skippedMapChange);

            SpawnDefinition moved = migrated.Find(def => def.Id == "moved-1");

            Assert.NotNull(moved);
            Assert.Equal("standard", moved.Kind);
            Assert.Empty(moved.Route);
            Assert.False(moved.RoutePatrol);
            Assert.Null(moved.RouteId);
            Assert.Null(moved.ArrivalEvent);

            SpawnDefinition arrival = migrated.Find(def => def.Id == "arrival-1");

            Assert.NotNull(arrival);
            Assert.Equal("finale-1", arrival.ArrivalEvent);
        }

        [Fact]
        public void Migration_compares_normalized_map_names()
        {
            var migrated = new List<SpawnDefinition>
            {
                new SpawnDefinition
                {
                    Id = "alias-1",
                    MapName = "Tokuno"
                }
            };
            var existing = new List<SpawnDefinition>
            {
                new SpawnDefinition
                {
                    Id = "alias-1",
                    MapName = "Tokuno Islands",
                    Kind = InvasionRoute.InvasionKind,
                    Route = new List<Point3D>
                    {
                        new Point3D(10, 20, 30)
                    },
                    RoutePatrol = true,
                    ArrivalEvent = "alias-finale"
                }
            };

            XmlToNativeJsonConverter.PreserveRouteData(
                migrated,
                existing,
                out int copied,
                out int added,
                out int skippedMapChange);

            Assert.Equal(1, copied);
            Assert.Equal(0, added);
            Assert.Equal(0, skippedMapChange);
            Assert.Equal(InvasionRoute.InvasionKind, migrated[0].Kind);
            Assert.Single(migrated[0].Route);
            Assert.True(migrated[0].RoutePatrol);
            Assert.Equal("alias-finale", migrated[0].ArrivalEvent);
        }

        [Fact]
        public void An_object_without_mx_or_pr_keeps_the_old_defaults()
        {
            List<SpawnDefinition> defs = Convert("Rat", "5");

            Assert.Equal(1, defs[0].SpawnEntries[0].MaxCount);
            Assert.Equal(0, defs[0].SpawnEntries[0].Weight);
            Assert.Equal(1, defs[0].TotalCap);
        }
    }
}
