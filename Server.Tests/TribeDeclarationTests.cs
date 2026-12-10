using Server.Crucible.Frameworks.Tribes;

using Xunit;

namespace Server.Tests
{
    //
    // [PrototypeInfo reads a definition's group from the document rather than
    // from a built creature, so the reader must agree with DefinitionSpawner
    // and PrototypeGraph: overrides first, then every creature.tribe node in
    // array order, with an empty group clearing the override.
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
                    "\"nodes\":[{\"type\":\"creature.tribe\",\"props\":{\"group\":\"Undead\"}}]}"));
        }

        [Fact]
        public void Empty_tribe_node_clears_the_override()
        {
            Assert.Null(
                TribeDeclaration.Group(
                    "{\"overrides\":{\"TribeOverride\":\"Barrab\"}," +
                    "\"nodes\":[{\"type\":\"creature.tribe\",\"props\":{\"group\":\"\"}}]}"));
        }

        [Fact]
        public void Tribe_node_without_a_group_clears_the_override()
        {
            Assert.Null(
                TribeDeclaration.Group(
                    "{\"overrides\":{\"TribeOverride\":\"Barrab\"}," +
                    "\"nodes\":[{\"type\":\"creature.tribe\",\"props\":{}}]}"));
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
