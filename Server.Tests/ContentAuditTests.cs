using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Server.Crucible;

using Xunit;

namespace Server.Tests
{
    //
    // The audit log splits by month: a save in a new month renames last month's
    // file and starts a fresh one. The paths in ContentAudit point at the live
    // Saves folder, so these tests drive the two steps directly - the rename and
    // the newest-first read - against a scratch folder in the temp directory.
    //
    public sealed class ContentAuditTests : IDisposable
    {
        private const string FirstLine =
            "{\"at\":\"2026-11-30T23:59:00Z\",\"kind\":\"definition\",\"id\":\"first\"," +
            "\"action\":\"save\",\"actor\":\"tester\",\"oldRevision\":\"aaaa1111\"," +
            "\"newRevision\":\"bbbb2222\",\"summary\":\"one\"}";

        private const string SecondLine =
            "{\"at\":\"2026-11-30T23:59:30Z\",\"kind\":\"definition\",\"id\":\"second\"," +
            "\"action\":\"save\",\"actor\":\"tester\",\"oldRevision\":\"bbbb2222\"," +
            "\"newRevision\":\"cccc3333\",\"summary\":\"two\"}";

        private const string ThirdLine =
            "{\"at\":\"2026-12-01T00:05:00Z\",\"kind\":\"quest\",\"id\":\"third\"," +
            "\"action\":\"create\",\"actor\":\"tester\",\"oldRevision\":\"new\"," +
            "\"newRevision\":\"dddd4444\",\"summary\":\"three\"}";

        private readonly string _directory;

        public ContentAuditTests()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "nexusuo-tests",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(_directory);
        }

        private string Live => Path.Combine(_directory, "content-audit.jsonl");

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

        [Fact]
        public void Rotate_moves_a_file_whose_last_write_was_an_earlier_month()
        {
            File.AppendAllText(Live, FirstLine + "\n");
            File.SetLastWriteTimeUtc(Live, new DateTime(2026, 11, 30, 23, 59, 0, DateTimeKind.Utc));

            string rotated = ContentAudit.RotateIfNeeded(
                _directory,
                Live,
                new DateTime(2026, 12, 1, 0, 5, 0, DateTimeKind.Utc));

            Assert.Equal(
                Path.Combine(_directory, "content-audit-2026-11.jsonl"),
                rotated);

            Assert.False(File.Exists(Live));
            Assert.Equal(FirstLine, File.ReadAllText(rotated).Trim());
        }

        [Fact]
        public void Rotate_leaves_a_file_in_the_current_month_alone()
        {
            File.AppendAllText(Live, FirstLine + "\n");
            File.SetLastWriteTimeUtc(Live, new DateTime(2026, 12, 1, 0, 1, 0, DateTimeKind.Utc));

            string rotated = ContentAudit.RotateIfNeeded(
                _directory,
                Live,
                new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc));

            Assert.Null(rotated);
            Assert.True(File.Exists(Live));
            Assert.Empty(Directory.GetFiles(_directory, "content-audit-*.jsonl"));
        }

        [Fact]
        public void Rotate_does_not_overwrite_a_month_that_is_already_saved()
        {
            string older = Path.Combine(_directory, "content-audit-2026-11.jsonl");

            File.WriteAllText(older, "already here\n");

            File.AppendAllText(Live, FirstLine + "\n");
            File.SetLastWriteTimeUtc(Live, new DateTime(2026, 11, 30, 23, 59, 0, DateTimeKind.Utc));

            string rotated = ContentAudit.RotateIfNeeded(
                _directory,
                Live,
                new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc));

            Assert.Equal(
                Path.Combine(_directory, "content-audit-2026-11-2.jsonl"),
                rotated);

            Assert.Equal("already here", File.ReadAllText(older).Trim());
            Assert.Equal(FirstLine, File.ReadAllText(rotated).Trim());
        }

        [Fact]
        public void Rotate_returns_null_when_there_is_no_file()
        {
            Assert.Null(
                ContentAudit.RotateIfNeeded(
                    _directory,
                    Live,
                    new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        }

        [Fact]
        public void NewestFirst_orders_by_write_time_not_by_name()
        {
            //
            // A month can hold two files when a backup put Saves/Crucible back
            // and a save recreated the live one. By name, "...-2026-11-2.jsonl"
            // sorts before "...-2026-11.jsonl"; by write time the duplicate is
            // the newer of the two and has to be read first.
            //
            string older = Path.Combine(_directory, "content-audit-2026-11.jsonl");
            string duplicate = Path.Combine(_directory, "content-audit-2026-11-2.jsonl");

            File.WriteAllText(older, FirstLine + "\n");
            File.WriteAllText(duplicate, SecondLine + "\n");
            File.WriteAllText(Live, ThirdLine + "\n");

            File.SetLastWriteTimeUtc(older, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(duplicate, new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(Live, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

            List<string> files = ContentAudit.NewestFirst(_directory, Live);

            Assert.Equal(new[] { Live, duplicate, older }, files);
        }

        [Fact]
        public void Recent_reads_the_live_file_then_the_older_months()
        {
            string rotated = Path.Combine(_directory, "content-audit-2026-11.jsonl");

            File.WriteAllText(rotated, FirstLine + "\n" + SecondLine + "\n");
            File.WriteAllText(Live, ThirdLine + "\n");

            var files = new List<string> { Live, rotated };

            IReadOnlyList<ContentAuditEntry> entries =
                ContentAudit.ReadNewest(files, 4);

            Assert.Equal(3, entries.Count);
            Assert.Equal("third", entries[0].Id);
            Assert.Equal("second", entries[1].Id);
            Assert.Equal("first", entries[2].Id);
        }

        [Fact]
        public void Recent_stops_at_the_count_asked_for()
        {
            string rotated = Path.Combine(_directory, "content-audit-2026-11.jsonl");

            File.WriteAllText(rotated, FirstLine + "\n" + SecondLine + "\n");
            File.WriteAllText(Live, ThirdLine + "\n");

            var files = new List<string> { Live, rotated };

            Assert.Single(ContentAudit.ReadNewest(files, 1));
            Assert.Equal(2, ContentAudit.ReadNewest(files, 2).Count);
        }

        [Fact]
        public void Recent_skips_a_line_it_cannot_parse()
        {
            string rotated = Path.Combine(_directory, "content-audit-2026-11.jsonl");

            File.WriteAllText(rotated, FirstLine + "\nnot json at all\n");

            var entries = ContentAudit.ReadNewest(
                new List<string> { rotated },
                10);

            Assert.Single(entries);
            Assert.Equal("first", entries.First().Id);
        }
    }
}
