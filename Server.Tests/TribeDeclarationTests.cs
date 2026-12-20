// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server.Crucible.Frameworks.Tribes;

using Xunit;

namespace Server.Tests
{
    //
    // [PrototypeInfo reads a definition's group from the document rather than
    // from a built creature, so the reader has to agree with the two readers
    // that already exist: DefinitionSpawner.Overrides (overrides first, any
    // value stringified) and PrototypeGraph (a node needs an id, the first
    // node with an id wins, and an empty group clears the override).
    //
    public sealed class TribeDeclarationTests
    {
        [Fact]
        public void Group_reads_the_override()
        {
            Assert.Equal(
                "Barrab",
                TribeDeclaration.Group(
                    "{\"overrides\":{\"TribeOverride\":\"Barrab\"}}"));
        }

        [Fact]
        public void Group_ignores_key_case()
        {
            Assert.Equal(
                "Savage",
                TribeDeclaration.Group(
                    "{\"overrides\":{\"tribeoverride\":\"  Savage  \"}}"));
        }

        [Fact]
        public void Group_is_null_when_the_document_says_nothing()
        {
            Assert.Null(
                TribeDeclaration.Group(
                    "{\"baseType\":\"Orc\",\"overrides\":{\"Hue\":\"1150\"},\"nodes\":[]}"));
        }

        [Fact]
        public void Tribe_node_wins_over_the_override()
        {
            Assert.Equal(
                "Undead",
                TribeDeclaration.Group(
                    "{\"overrides\":{\"TribeOverride\":\"Barrab\"}," +
                    "\"nodes\":[{\"id\":\"n1\",\"type\":\"creature.tribe\"," +
                    "\"props\":{\"group\":\"Undead\"}}]}"));
        }

        [Fact]
        public void Empty_tribe_node_clears_the_override()
        {
            Assert.Null(
                TribeDeclaration.Group(
                    "{\"overrides\":{\"TribeOverride\":\"Barrab\"}," +
                    "\"nodes\":[{\"id\":\"n1\",\"type\":\"creature.tribe\"," +
                    "\"props\":{\"group\":\"\"}}]}"));
        }

        [Fact]
        public void Tribe_node_without_a_group_clears_the_override()
        {
            Assert.Null(
                TribeDeclaration.Group(
                    "{\"overrides\":{\"TribeOverride\":\"Barrab\"}," +
                    "\"nodes\":[{\"id\":\"n1\",\"type\":\"creature.tribe\"," +
                    "\"props\":{}}]}"));
        }

        [Fact]
        public void Node_without_an_id_is_ignored()
        {
            Assert.Equal(
                "Barrab",
                TribeDeclaration.Group(
                    "{\"overrides\":{\"TribeOverride\":\"Barrab\"}," +
                    "\"nodes\":[{\"type\":\"creature.tribe\"," +
                    "\"props\":{\"group\":\"Undead\"}}]}"));
        }

        [Fact]
        public void Duplicate_node_id_keeps_the_first()
        {
            Assert.Equal(
                "Undead",
                TribeDeclaration.Group(
                    "{\"nodes\":[" +
                    "{\"id\":\"n1\",\"type\":\"creature.tribe\",\"props\":{\"group\":\"Undead\"}}," +
                    "{\"id\":\"n1\",\"type\":\"creature.tribe\",\"props\":{\"group\":\"Orc\"}}]}"));
        }

        [Fact]
        public void Numeric_group_is_read()
        {
            Assert.Equal(
                "7",
                TribeDeclaration.Group(
                    "{\"nodes\":[{\"id\":\"n1\",\"type\":\"creature.tribe\"," +
                    "\"props\":{\"group\":7}}]}"));
        }

        [Fact]
        public void Numeric_override_is_read()
        {
            Assert.Equal(
                "123",
                TribeDeclaration.Group(
                    "{\"overrides\":{\"TribeOverride\":123}}"));
        }

        [Fact]
        public void BaseType_reads_the_document()
        {
            Assert.Equal(
                "Orc",
                TribeDeclaration.BaseType("{\"baseType\":\" Orc \"}"));
        }

        [Fact]
        public void Invalid_document_reads_as_nothing()
        {
            Assert.Null(TribeDeclaration.Group("{not json"));
            Assert.Null(TribeDeclaration.Group(""));
            Assert.Null(TribeDeclaration.BaseType("{not json"));
        }
    }
}
