// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;

using Server.Crucible.Audit;

using Xunit;

namespace Server.Tests
{
    //
    // The panel audit reader and its size rotation. The live paths point at
    // Saves/Crucible, so these tests drive the two steps directly against a
    // scratch folder in the temp directory.
    //
    public sealed class PanelAuditTests : IDisposable
    {
        private const string FirstLine =
            "{\"at\":\"2026-12-14T05:53:18Z\",\"actor\":\"first\",\"from\":\"127.0.0.1\"," +
            "\"method\":\"POST\",\"path\":\"/api/auth/login\",\"outcome\":\"ok\",\"summary\":\"one\"}";

        private const string SecondLine =
            "{\"at\":\"2026-12-14T05:53:19Z\",\"actor\":\"second\",\"from\":\"127.0.0.1\"," +
            "\"method\":\"POST\",\"path\":\"/api/console/run\",\"outcome\":\"ok\",\"summary\":\"two\"}";

        private readonly string _directory;

        public PanelAuditTests()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "nexusuo-tests",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(_directory);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_directory, true);
            }
            catch (IOException)
            {
                // A leftover temp folder is not a reason to fail a test run.
            }
        }

        private string Live => Path.Combine(_directory, "panel-audit.jsonl");

        private string Rotated => Live + ".1";

        [Fact]
        public void Recent_reads_newest_first_across_both_files()
        {
            File.WriteAllText(Rotated, FirstLine + "\n");
            File.WriteAllText(Live, SecondLine + "\n");

            List<PanelAuditEntry> entries =
                PanelAudit.ReadNewest(new[] { Live, Rotated }, 10);

            Assert.Equal(2, entries.Count);
            Assert.Equal("second", entries[0].Actor);
            Assert.Equal("two", entries[0].Summary);
            Assert.Equal("first", entries[1].Actor);
            Assert.Equal("/api/auth/login", entries[1].Path);
            Assert.Equal("2026-12-14T05:53:18Z", entries[1].At);
        }

        [Fact]
        public void Recent_skips_a_line_that_is_not_json()
        {
            File.WriteAllText(
                Live,
                FirstLine + "\nnot json\n" + SecondLine + "\n");

            List<PanelAuditEntry> entries =
                PanelAudit.ReadNewest(new[] { Live }, 10);

            Assert.Equal(2, entries.Count);
            Assert.Equal("second", entries[0].Actor);
            Assert.Equal("first", entries[1].Actor);
        }

        [Fact]
        public void Recent_stops_at_the_requested_count()
        {
            File.WriteAllText(Rotated, FirstLine + "\n");
            File.WriteAllText(Live, SecondLine + "\n");

            List<PanelAuditEntry> entries =
                PanelAudit.ReadNewest(new[] { Live, Rotated }, 1);

            Assert.Single(entries);
            Assert.Equal("second", entries[0].Actor);
        }

        [Fact]
        public void Rotate_moves_the_file_when_it_reaches_the_limit()
        {
            File.WriteAllText(Live, FirstLine + "\n");

            bool rotated = PanelAudit.RotateIfNeeded(Live, 10);

            Assert.True(rotated);
            Assert.False(File.Exists(Live));
            Assert.Equal(FirstLine, File.ReadAllText(Rotated).Trim());
        }

        [Fact]
        public void Rotate_leaves_a_small_file_alone()
        {
            File.WriteAllText(Live, FirstLine + "\n");

            bool rotated = PanelAudit.RotateIfNeeded(
                Live,
                PanelAudit.MaxBytes);

            Assert.False(rotated);
            Assert.True(File.Exists(Live));
            Assert.False(File.Exists(Rotated));
        }
    }
}
