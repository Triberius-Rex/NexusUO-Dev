// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using Server.Crucible.Content;
using Server.Crucible.Definitions;
using Server.Crucible.Frameworks.Prototyping;

using Xunit;

namespace Server.Tests
{
    public class PrototypeGapTests
    {
        private static void EnsureNodesAndAssemblies()
        {
            ScriptCompiler.Assemblies = new[]
            {
                typeof(Server.Mobiles.Orc).Assembly,
                typeof(ScriptCompiler).Assembly
            };

            new NodeContentSource().Contribute(null, NodeRegistry.Current);
        }

        private static List<string> ValidateSingleNode(string nodeJson)
        {
            using JsonDocument document = JsonDocument.Parse(
                "{\"name\":\"Gap Probe\",\"kind\":\"creature\",\"baseType\":\"Orc\",\"nodes\":[" +
                nodeJson + "]}");

            return PrototypeApi.Validate(document.RootElement);
        }

        [Fact]
        public void DescriptorsAreClosedSchemasWithFilledVocabulary()
        {
            EnsureNodesAndAssemblies();

            Assert.Empty(PrototypeGraph.VerifyRegistry());

            Assert.True(NodeRegistry.Current.TryGet("ability.summonAdds", out NodeDescriptor adds));
            Assert.True(NodeRegistry.Current.TryGet("ability.summonUndead", out NodeDescriptor undead));

            Assert.Equal(
                adds.Properties.Select(property => property.Name).ToArray(),
                undead.Properties.Select(property => property.Name).ToArray());

            foreach (NodeDescriptor descriptor in NodeRegistry.Current.All())
            {
                foreach (NodePropertyDescriptor property in descriptor.Properties)
                {
                    if (property.Type == NodePropertyType.Choice)
                    {
                        Assert.False(
                            property.Options.Count == 0,
                            $"{descriptor.Id}.{property.Name} has no options");
                    }

                    foreach (NodePropertyDescriptor column in property.Columns)
                    {
                        if (column.Type == NodePropertyType.Choice)
                        {
                            Assert.False(
                                column.Options.Count == 0,
                                $"{descriptor.Id}.{property.Name}.{column.Name} has no options");
                        }
                    }
                }
            }
        }

        [Fact]
        public void UnknownPropertiesOnPropLessNodesAreRefused()
        {
            EnsureNodesAndAssemblies();

            List<string> onDeath = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"event.onDeath\",\"props\":{\"bogus\":1}}");

            Assert.Contains(onDeath, error => error.Contains("bogus"));

            List<string> foreachErrors = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"flow.foreach\",\"props\":{\"bogus\":1}}");

            Assert.Contains(foreachErrors, error => error.Contains("bogus"));
        }

        [Fact]
        public void SummonUndeadAliasValidatesSummonAddsProperties()
        {
            EnsureNodesAndAssemblies();

            List<string> valid = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"ability.summonUndead\",\"props\":{\"types\":\"Skeleton\",\"min\":1,\"max\":2}}");

            Assert.DoesNotContain(valid, error => error.Contains("summonUndead"));

            List<string> invalid = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"ability.summonUndead\",\"props\":{\"unknownProp\":1}}");

            Assert.Contains(invalid, error => error.Contains("unknownProp"));
        }

        [Fact]
        public void CreatureFactionNodeIsDeclaredAndValidatesChoices()
        {
            EnsureNodesAndAssemblies();

            Assert.True(NodeRegistry.Current.TryGet("creature.faction", out NodeDescriptor descriptor));
            Assert.True(descriptor.Declarative);

            List<string> valid = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"creature.faction\",\"props\":{\"faction\":\"Minax\"}}");

            Assert.Empty(valid);

            List<string> none = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"creature.faction\",\"props\":{\"faction\":\"None\"}}");

            Assert.Empty(none);

            List<string> invalid = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"creature.faction\",\"props\":{\"faction\":\"Pirates\"}}");

            Assert.Contains(invalid, error => error.Contains("faction") || error.Contains("must be one of"));
        }

        [Fact]
        public void TableChoicesAndTypeNamesAreValidatedAtSave()
        {
            EnsureNodesAndAssemblies();

            List<string> skill = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"creature.skills\",\"props\":{\"skills\":[{\"skill\":\"NotASkill\",\"min\":10,\"max\":20}]}}");

            Assert.Contains(skill, error => error.Contains("NotASkill") || error.Contains("must be one of"));

            List<string> type = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"item.create\",\"props\":{\"type\":\"NoSuchItemTypeAnywhere\"}}");

            Assert.Contains(type, error => error.Contains("NoSuchItemTypeAnywhere"));

            List<string> sign = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"world.sign\",\"props\":{\"type\":\"Sign\",\"text\":[\"Hello\"]}}");

            Assert.Empty(sign);

            List<string> listed = ValidateSingleNode(
                "{\"id\":\"n1\",\"type\":\"value.list\",\"props\":{\"items\":[\"one\",\"two\"]}}");

            Assert.Empty(listed);
        }

        [Fact]
        public void PendingUniqueRespawnsRoundTrip()
        {
            string path = Path.Combine(
                Path.GetTempPath(),
                "nexusuo-unique-pending-" + Guid.NewGuid().ToString("N") + ".json");

            try
            {
                DateTime due = new DateTime(
                    2026, 12, 20, 1, 2, 3, DateTimeKind.Utc);

                UniqueSpawns.SavePendingFile(
                    path,
                    new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "gap-unique-probe", due }
                    });

                Dictionary<string, DateTime> loaded =
                    UniqueSpawns.LoadPendingFile(path);

                Assert.Single(loaded);
                Assert.True(loaded.TryGetValue("gap-unique-probe", out DateTime value));
                Assert.Equal(due, value.ToUniversalTime());
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }

            Assert.Empty(UniqueSpawns.LoadPendingFile(path));

            string broken = path + ".broken";

            try
            {
                File.WriteAllText(broken, "{not json");
                Assert.Empty(UniqueSpawns.LoadPendingFile(broken));
            }
            finally
            {
                if (File.Exists(broken))
                {
                    File.Delete(broken);
                }
            }
        }

        [Fact]
        public void FixedCreatureDocumentsNoLongerDoubleRun()
        {
            string root = AppContext.BaseDirectory;

            while (!File.Exists(Path.Combine(root, "Encyclopedia", "creatures", "orcishnecromancer.json")) &&
                   Directory.GetParent(root) != null)
            {
                root = Directory.GetParent(root).FullName;
            }

            foreach (string name in new[] { "orcishnecromancer", "ubersquirrel" })
            {
                string path = Path.Combine(
                    root,
                    "Encyclopedia",
                    "creatures",
                    name + ".json");

                using JsonDocument document = JsonDocument.Parse(
                    File.ReadAllText(path));

                List<string> errors =
                    PrototypeGraph.DoubleRunErrors(document.RootElement);

                Assert.True(
                    errors.Count == 0,
                    name + ": " + string.Join("; ", errors));
            }
        }
    }
}
