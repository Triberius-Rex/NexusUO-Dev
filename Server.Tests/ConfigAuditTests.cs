// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;
using System.Linq;

using Xunit;

namespace Server.Tests
{
    public class ConfigAuditTests
    {
        private static Config.Entry Entry(string file, int index, string scope, string key, bool useDefault)
        {
            return new Config.Entry(file, index, scope, string.Empty, key, "value", useDefault);
        }

        [Fact]
        public void UnreadFromListsOnlyActiveKeysNobodyRead()
        {
            var entries = new[]
            {
                Entry("A.cfg", 0, "Scope", "Used", false),
                Entry("A.cfg", 1, "Scope", "Unused", false),
                Entry("B.cfg", 0, "Other", "Defaulted", true),
                Entry("A.cfg", 2, "Scope", "AlsoUnused", false)
            };

            var unread = Config.UnreadFrom(entries, new[] { "scope.used" });

            Assert.Equal(new[] { "Unused", "AlsoUnused" }, unread.Select(e => e.Key).ToArray());
        }

        [Fact]
        public void UnreadFromKeepsFileOrder()
        {
            var entries = new[]
            {
                Entry("Z.cfg", 0, "Z", "Last", false),
                Entry("A.cfg", 1, "A", "Second", false),
                Entry("A.cfg", 0, "A", "First", false)
            };

            var unread = Config.UnreadFrom(entries, Enumerable.Empty<string>());

            Assert.Equal(new[] { "First", "Second", "Last" }, unread.Select(e => e.Key).ToArray());
        }
    }
}
