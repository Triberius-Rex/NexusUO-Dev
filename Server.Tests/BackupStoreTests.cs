// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;

using Xunit;

namespace Server.Tests
{
    //
    // The queued restore used to be checked only by a throwaway harness. These
    // tests drive BackupStore against the test output directory (Core.BaseDirectory)
    // with probe names, so they never touch the repository's Saves/ or Backups/.
    //
    public sealed class BackupStoreTests : IDisposable
    {
        private readonly string _base = string.IsNullOrEmpty(Core.BaseDirectory)
            ? AppContext.BaseDirectory
            : Core.BaseDirectory;
        private readonly string _probe = "probe" + Guid.NewGuid().ToString("N");
        private readonly HashSet<string> _keptBefore = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public BackupStoreTests()
        {
            foreach (string name in BackupStore.Kept())
            {
                _keptBefore.Add(name);
            }
        }

        public void Dispose()
        {
            try
            {
                foreach (string name in BackupStore.Kept())
                {
                    if (!_keptBefore.Contains(name) &&
                        (name.StartsWith("kept-probe", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("kept-empty", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("kept-before-restore", StringComparison.OrdinalIgnoreCase)))
                    {
                        Directory.Delete(Path.Combine(BackupStore.KeptRoot, name), true);
                    }
                }

                if (File.Exists(BackupStore.RequestPath))
                {
                    File.Delete(BackupStore.RequestPath);
                }

                DeleteIfExists(Path.Combine(_base, "Saves", "Mobiles", _probe + ".dat"));
                DeleteIfExists(Path.Combine(_base, "Saves", "Mobiles", _probe + "-untouched.dat"));
                DeleteIfExists(Path.Combine(_base, "Encyclopedia", _probe + ".txt"));
                DeleteIfExists(Path.Combine(_base, "Data", _probe + ".txt"));

                foreach (string folder in new[]
                         {
                             Path.Combine(_base, "Saves", "Encyclopedia"),
                             Path.Combine(_base, "Saves", "Data")
                         })
                {
                    if (Directory.Exists(folder) &&
                        Directory.GetFileSystemEntries(folder).Length == 0)
                    {
                        Directory.Delete(folder, true);
                    }
                }
            }
            catch (IOException)
            {
                // A leftover probe in the test output is harmless.
            }
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private string ProbeFile(string folder, string content)
        {
            string path = Path.Combine(_base, folder, _probe + ".txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, content);
            return path;
        }

        [Fact]
        public void QueuedKeptRestoreReplacesWorldKeepsUndoAndSkipsContentInSaves()
        {
            string world = Path.Combine(_base, "Saves", "Mobiles", _probe + ".dat");
            Directory.CreateDirectory(Path.GetDirectoryName(world));
            File.WriteAllText(world, "snapshot");

            string encyclopedia = ProbeFile("Encyclopedia", "encyclopedia-snapshot");
            string data = ProbeFile("Data", "data-snapshot");

            string kept = BackupStore.Keep("probe");

            Assert.NotNull(kept);

            File.WriteAllText(world, "changed-after-keep");
            File.WriteAllText(encyclopedia, "encyclopedia-changed");
            File.WriteAllText(data, "data-changed");

            string queued = BackupStore.Queue(kept, out string error);

            Assert.Null(error);
            Assert.Equal("Kept/" + kept, queued);

            string request = File.ReadAllText(BackupStore.RequestPath);

            Assert.Contains("\"folder\": \"" + kept + "\"", request);

            Assert.True(BackupStore.RunPending());

            Assert.Equal("snapshot", File.ReadAllText(world));
            Assert.Equal("encyclopedia-snapshot", File.ReadAllText(encyclopedia));
            Assert.Equal("data-snapshot", File.ReadAllText(data));
            Assert.False(Directory.Exists(Path.Combine(_base, "Saves", "Encyclopedia")));
            Assert.False(Directory.Exists(Path.Combine(_base, "Saves", "Data")));
            Assert.False(File.Exists(BackupStore.RequestPath));

            string undo = null;

            foreach (string name in BackupStore.Kept())
            {
                if (name.StartsWith("kept-before-restore-", StringComparison.OrdinalIgnoreCase))
                {
                    undo = Path.Combine(BackupStore.KeptRoot, name);

                    if (File.Exists(Path.Combine(undo, "Mobiles", _probe + ".dat")))
                    {
                        break;
                    }
                }
            }

            Assert.NotNull(undo);
            Assert.Equal(
                "changed-after-keep",
                File.ReadAllText(Path.Combine(undo, "Mobiles", _probe + ".dat")));
        }

        [Fact]
        public void QueueRejectsUnknownNamesAndStoresTheBareKeptName()
        {
            string name = "kept-probe" + _probe;
            string keptFolder = Path.Combine(BackupStore.KeptRoot, name);

            Directory.CreateDirectory(Path.Combine(keptFolder, "Mobiles", _probe));
            File.WriteAllText(Path.Combine(keptFolder, "Mobiles", _probe, "world.dat"), "x");

            Assert.Null(BackupStore.Queue("no-such-folder-" + _probe, out string error));
            Assert.False(String.IsNullOrEmpty(error));

            Assert.Null(BackupStore.Queue("../" + name, out error));
            Assert.False(String.IsNullOrEmpty(error));

            Assert.Equal("Kept/" + name, BackupStore.Queue(name, out error));
            Assert.Null(error);

            string request = File.ReadAllText(BackupStore.RequestPath);

            Assert.Contains("\"folder\": \"" + name + "\"", request);
            Assert.DoesNotContain("Kept/", request);
        }

        [Fact]
        public void FailedRestoreLeavesSavesAndRequestAlone()
        {
            string name = "kept-empty" + _probe;
            string keptFolder = Path.Combine(BackupStore.KeptRoot, name);

            Directory.CreateDirectory(Path.Combine(keptFolder, "Encyclopedia"));
            File.WriteAllText(Path.Combine(keptFolder, "Encyclopedia", _probe + ".txt"), "only content");

            string marker = Path.Combine(_base, "Saves", "Mobiles", _probe + "-untouched.dat");
            Directory.CreateDirectory(Path.GetDirectoryName(marker));
            File.WriteAllText(marker, "live-world");

            string queued = BackupStore.Queue(name, out string error);

            Assert.NotNull(queued);
            Assert.Null(error);

            Assert.False(BackupStore.RunPending());
            Assert.Equal("live-world", File.ReadAllText(marker));
            Assert.True(File.Exists(BackupStore.RequestPath));
            Assert.False(Directory.Exists(Path.Combine(_base, "Saves", "Encyclopedia")));

            foreach (string folder in Directory.GetDirectories(_base, "Saves-Restore-*"))
            {
                Assert.Fail("a staging folder was left behind: " + folder);
            }
        }
    }
}
