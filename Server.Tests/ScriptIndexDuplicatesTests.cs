// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;

using Server.Crucible.Frameworks.ScriptIndex;

using Xunit;

namespace Server.Tests
{
    //
    // ScriptIndex.Find answers with the first type of a name, so a duplicate is
    // silent by design. Duplicates(entries) is the pure half of the check that
    // tells the Lab about it; the built index calls the same method.
    //
    public sealed class ScriptIndexDuplicatesTests
    {
        private static ScriptEntry Entry(string name, string assembly)
        {
            return new ScriptEntry
            {
                Name = name,
                Assembly = assembly,
                Kind = "creature"
            };
        }

        [Fact]
        public void Unique_names_are_not_reported()
        {
            List<ScriptEntry> entries = ScriptIndex.Duplicates(
                new[] { Entry("Orc", "Scripts"), Entry("Savage", "Scripts") });

            Assert.Empty(entries);
        }

        [Fact]
        public void Both_rows_of_a_duplicate_are_returned()
        {
            List<ScriptEntry> entries = ScriptIndex.Duplicates(
                new[]
                {
                    Entry("Orc", "Scripts"),
                    Entry("LordSoth", "Scripts"),
                    Entry("LordSoth", "Server")
                });

            Assert.Equal(2, entries.Count);
            Assert.All(entries, entry => Assert.Equal("LordSoth", entry.Name));
        }

        [Fact]
        public void A_case_difference_counts_as_a_clash()
        {
            List<ScriptEntry> entries = ScriptIndex.Duplicates(
                new[] { Entry("Orc", "Scripts"), Entry("orc", "Server") });

            Assert.Equal(2, entries.Count);
        }

        [Fact]
        public void Ordered_by_name_then_assembly()
        {
            List<ScriptEntry> entries = ScriptIndex.Duplicates(
                new[]
                {
                    Entry("Zombie", "Scripts"),
                    Entry("Orc", "Scripts"),
                    Entry("Zombie", "Server"),
                    Entry("Orc", "Server"),
                    Entry("Orc", "Server")
                });

            Assert.Equal("Scripts", entries[0].Assembly);
            Assert.Equal("Orc", entries[0].Name);
            Assert.Equal("Server", entries[1].Assembly);
            Assert.Equal("Server", entries[2].Assembly);
            Assert.Equal("Zombie", entries[3].Name);
            Assert.Equal("Server", entries[4].Assembly);
        }

        [Fact]
        public void A_null_list_is_empty()
        {
            Assert.Empty(ScriptIndex.Duplicates((IEnumerable<ScriptEntry>)null));
        }
    }
}
