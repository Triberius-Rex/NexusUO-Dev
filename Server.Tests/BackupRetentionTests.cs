// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.IO;

using Server.Misc;

using Xunit;

namespace Server.Tests
{
    //
    // The size cap is a disk guard, not a retention policy. A wrong BackupMaxMB
    // once deleted two of the three world snapshots, and these tests are here so
    // that cannot come back: a cap the folder can never meet removes the copies
    // and leaves every snapshot alone.
    //
    // BackupRetention.Prune takes the folder and the limits as parameters for
    // this reason: the tests drive a scratch tree in the temp directory and
    // never look at Saves/ or Backups/.
    //
    // AutoSave itself cannot be called from here: touching it runs its static
    // constructor, which starts a timer and needs a running shard. That is why
    // the rule lives in its own class.
    //
    public sealed class BackupRetentionTests : IDisposable
    {
        private const int Megabyte = 1024 * 1024;

        private static readonly string[] Slots = { "Most Recent", "Second Backup", "Third Backup" };

        private readonly string _root;

        public BackupRetentionTests()
        {
            _root = Path.Combine(
                Path.GetTempPath(),
                "nexusuo-tests",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, true);
            }
            catch (IOException)
            {
                // A leftover temp folder is not a reason to fail a test run.
            }
        }

        private string Backups => Path.Combine(_root, "Backups");

        [Fact]
        public void A_tiny_cap_removes_copies_and_keeps_every_world_snapshot()
        {
            foreach (string slot in Slots)
                Write(Path.Combine(Backups, "Automatic", slot, "Saves", "world.wsc"), Megabyte);

            string pending = Write(
                Path.Combine(Backups, "Automatic", "Saves-Pending", "Saves", "world.wsc"),
                Megabyte);

            Write(Path.Combine(Backups, "Crashed", "old-crash", "world.wsc"), Megabyte / 4);
            Write(Path.Combine(Backups, "Crashed", "new-crash", "world.wsc"), Megabyte / 4);
            Write(Path.Combine(Backups, "Recovered", "old-recovered", "world.wsc"), Megabyte / 4);
            Write(Path.Combine(Backups, "Recovered", "new-recovered", "world.wsc"), Megabyte / 4);

            // One megabyte against 3 MB of snapshots: the budget cannot be met
            // even with every copy gone, so the rule has to choose between a
            // snapshot and a warning. It warns and keeps the snapshots. The keep
            // counts are above the copy counts, so the count rule stays out of
            // the way and only the size rule runs.
            BackupRetention.Prune(Backups, 1, 3, 3, "Backups");

            foreach (string slot in Slots)
            {
                string file = Path.Combine(Backups, "Automatic", slot, "Saves", "world.wsc");

                Assert.True(File.Exists(file), $"the size cap removed the world snapshot '{slot}'");
            }

            Assert.True(File.Exists(pending), "the size cap removed the slot a save was writing");

            Assert.Empty(Directory.GetDirectories(Path.Combine(Backups, "Crashed")));
            Assert.Empty(Directory.GetDirectories(Path.Combine(Backups, "Recovered")));
        }

        [Fact]
        public void A_cap_that_the_copies_can_meet_removes_copies_and_stops()
        {
            foreach (string slot in Slots)
                Write(Path.Combine(Backups, "Automatic", slot, "Saves", "world.wsc"), Megabyte * 2);

            Write(Path.Combine(Backups, "Crashed", "old-crash", "world.wsc"), Megabyte);
            Write(Path.Combine(Backups, "Crashed", "new-crash", "world.wsc"), Megabyte);
            Write(Path.Combine(Backups, "Recovered", "old-recovered", "world.wsc"), Megabyte);
            Write(Path.Combine(Backups, "Recovered", "new-recovered", "world.wsc"), Megabyte);

            // 10 MB of files and an 8 MB cap: the two crash copies are enough to
            // get under it, so the recovered copies stay. This is the half of the
            // rule that shows a copy is the first thing to go.
            BackupRetention.Prune(Backups, 8, 3, 3, "Backups");

            Assert.Empty(Directory.GetDirectories(Path.Combine(Backups, "Crashed")));
            Assert.Equal(2, Directory.GetDirectories(Path.Combine(Backups, "Recovered")).Length);

            foreach (string slot in Slots)
            {
                Assert.True(
                    File.Exists(Path.Combine(Backups, "Automatic", slot, "Saves", "world.wsc")),
                    $"the size cap removed the world snapshot '{slot}'");
            }
        }

        private static string Write(string file, int bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));

            File.WriteAllBytes(file, new byte[bytes]);

            return file;
        }
    }
}
