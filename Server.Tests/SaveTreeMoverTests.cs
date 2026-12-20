// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;

using Server.Misc;

using Xunit;

namespace Server.Tests
{
    //
    // SaveTreeMover holds the per-child fallback and its rollback, pulled out
    // of AutoSave so these paths can be forced without starting the save timer.
    //
    public sealed class SaveTreeMoverTests : IDisposable
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(),
            "nexusuo-savetreemover-" + Guid.NewGuid().ToString("N"));

        public SaveTreeMoverTests()
        {
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_root))
                {
                    Directory.Delete(_root, true);
                }
            }
            catch (IOException)
            {
            }
        }

        private static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);

            foreach (string file in Directory.GetFiles(source))
            {
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
            }

            foreach (string folder in Directory.GetDirectories(source))
            {
                CopyDirectory(folder, Path.Combine(destination, Path.GetFileName(folder)));
            }
        }

        private string Layout(out string source, out string pending)
        {
            source = Path.Combine(_root, "Saves");
            pending = Path.Combine(_root, "Pending");

            Directory.CreateDirectory(Path.Combine(source, "MobileA"));
            Directory.CreateDirectory(Path.Combine(source, "MobileB"));
            File.WriteAllText(Path.Combine(source, "MobileA", "a.dat"), "a");
            File.WriteAllText(Path.Combine(source, "MobileB", "b.dat"), "b");
            File.WriteAllText(Path.Combine(source, "loose.dat"), "loose");

            Directory.CreateDirectory(pending);

            return source;
        }

        [Fact]
        public void RefusedChildIsCopiedAndLiveCopyStays()
        {
            string source = Layout(out _, out string pending);
            var moved = new List<string>();
            var copied = new List<string>();

            SaveTreeMover.MoveChildren(
                source,
                pending,
                Directory.GetFileSystemEntries,
                Directory.Exists,
                (from, to) =>
                {
                    if (Path.GetFileName(from) == "MobileB")
                    {
                        throw new IOException("forced refusal");
                    }

                    Directory.Move(from, to);
                },
                File.Move,
                CopyDirectory,
                (from, to) => File.Copy(from, to, true),
                (name, error) => copied.Add(name),
                error => { },
                name => moved.Add(name));

            Assert.Contains("MobileA", moved);
            Assert.Contains("loose.dat", moved);
            Assert.DoesNotContain("MobileB", moved);
            Assert.Equal(new[] { "MobileB" }, copied);

            Assert.True(File.Exists(Path.Combine(source, "MobileB", "b.dat")));
            Assert.True(File.Exists(Path.Combine(pending, "MobileB", "b.dat")));
            Assert.False(Directory.Exists(Path.Combine(source, "MobileA")));
            Assert.True(Directory.Exists(Path.Combine(pending, "MobileA")));
            Assert.False(File.Exists(Path.Combine(source, "loose.dat")));
            Assert.True(File.Exists(Path.Combine(pending, "loose.dat")));
        }

        [Fact]
        public void AbortPutsEveryMovedChildBack()
        {
            string source = Layout(out _, out string pending);
            var moved = new List<string>();

            Assert.Throws<InvalidOperationException>(
                () => SaveTreeMover.MoveChildren(
                    source,
                    pending,
                    Directory.GetFileSystemEntries,
                    Directory.Exists,
                    (from, to) =>
                    {
                        if (Path.GetFileName(from) == "MobileB")
                        {
                            throw new InvalidOperationException("forced abort");
                        }

                        Directory.Move(from, to);
                    },
                    File.Move,
                    CopyDirectory,
                    (from, to) => File.Copy(from, to, true),
                    (name, error) => { },
                    error => { },
                    name => moved.Add(name)));

            // MobileA moved before the abort on MobileB; rollback put it back.
            Assert.True(File.Exists(Path.Combine(source, "MobileA", "a.dat")));
            Assert.False(Directory.Exists(Path.Combine(pending, "MobileA")));
            Assert.True(Directory.Exists(Path.Combine(source, "MobileB")));
            Assert.DoesNotContain("MobileA", moved);
        }
    }
}
