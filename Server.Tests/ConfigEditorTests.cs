// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Xunit;

namespace Server.Tests
{
    //
    // The Owner-only config page rewrites single lines of Config/*.cfg, so the
    // editor is tested against a copy of the real folder inside the test
    // output. Core.BaseDirectory points there, and nothing here touches the
    // repository's own Config folder.
    //
    public sealed class ConfigEditorTests : IDisposable
    {
        private static readonly string Root =
            Path.Combine(AppContext.BaseDirectory, "Config");

        public ConfigEditorTests()
        {
            Copy();
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, true);
                }
            }
            catch (IOException)
            {
                // A leftover copy in the test output is harmless.
            }
        }

        [Fact]
        public void ReadListsEditableAndLockedKeys()
        {
            List<ConfigDocument> documents = ConfigEditor.Read();

            Assert.True(documents.Count >= 30);

            ConfigDocument loot = documents.Single(d => d.Path == "Loot.cfg");

            Assert.True(loot.Editable);
            Assert.Equal(8, loot.Values.Count);

            ConfigValue maxProps = loot.Values.Single(v => v.Key == "MaxProps");

            Assert.True(maxProps.Editable);
            Assert.Equal("Loot.MaxProps", maxProps.FullKey);
            Assert.Equal("8", maxProps.Value);
            Assert.Equal("Max props", maxProps.Help);

            ConfigDocument server = documents.Single(d => d.Path == "Server.cfg");
            ConfigValue port = server.Values.Single(v => v.Key == "Port");

            Assert.False(port.Editable);
            Assert.False(String.IsNullOrEmpty(port.Reason));

            //
            // A locked file carries its reason and a count, and no values, so
            // the certificate password never leaves the shard.
            //
            ConfigDocument kestrel = documents.Single(d => d.Path == "Kestrel.cfg");

            Assert.False(kestrel.Editable);
            Assert.Equal(6, kestrel.Count);
            Assert.Empty(kestrel.Values);
            Assert.False(String.IsNullOrEmpty(kestrel.Reason));
        }

        [Fact]
        public void SaveChangesOnlyTheValue()
        {
            string path = Path.Combine(Root, "Loot.cfg");
            string[] before = File.ReadAllText(path).Split('\n');

            string error;

            Assert.True(ConfigEditor.TryWrite("Loot.cfg", "MaxProps", "9", false, out error));
            Assert.Null(error);

            string[] after = File.ReadAllText(path).Split('\n');

            Assert.Equal(before.Length, after.Length);

            for (int index = 0; index < before.Length; index++)
            {
                string was = before[index].TrimEnd('\r');
                string now = after[index].TrimEnd('\r');

                if (was.StartsWith("MaxProps=", StringComparison.Ordinal))
                {
                    Assert.Equal("MaxProps=9", now);

                    continue;
                }

                Assert.Equal(was, now);
            }

            ConfigDocument document = ConfigEditor.Find("Loot.cfg");
            ConfigValue value = document.Values.Single(v => v.Key == "MaxProps");

            Assert.Equal("9", value.Value);
        }

        [Fact]
        public void TheDefaultTickAddsAndRemovesTheAtSign()
        {
            string path = Path.Combine(Root, "Loot.cfg");
            string error;

            Assert.True(ConfigEditor.TryWrite("Loot.cfg", "MaxProps", "8", true, out error));

            string text = File.ReadAllText(path);

            Assert.Contains("@MaxProps=8", text);
            Assert.DoesNotContain("\nMaxProps=8", text);

            Assert.True(ConfigEditor.TryWrite("Loot.cfg", "MaxProps", "8", false, out error));

            text = File.ReadAllText(path);

            Assert.Contains("\nMaxProps=8", text);
            Assert.DoesNotContain("@MaxProps", text);
        }

        [Fact]
        public void ATickedKeyReadsAsADefault()
        {
            string error;

            Assert.True(ConfigEditor.TryWrite("Loot.cfg", "MaxProps", "8", true, out error));

            ConfigDocument document = ConfigEditor.Find("Loot.cfg");
            ConfigValue value = document.Values.Single(v => v.Key == "MaxProps");

            Assert.True(value.UseDefault);
        }

        [Fact]
        public void EachSaveLeavesABackup()
        {
            string error;

            Assert.True(ConfigEditor.TryWrite("Loot.cfg", "MaxProps", "7", false, out error));

            string folder = Path.Combine(Root, "Backups");

            Assert.True(Directory.Exists(folder));

            string[] backups = Directory.GetFiles(folder, "Loot.cfg.*.bak");

            Assert.Single(backups);
            Assert.Contains("MaxProps=8", File.ReadAllText(backups[0]));
        }

        [Fact]
        public void RefusesLockedFilesLockedKeysAndBadValues()
        {
            string error;

            Assert.False(ConfigEditor.TryWrite("Kestrel.cfg", "HttpsPort", "0", false, out error));
            Assert.False(String.IsNullOrEmpty(error));

            Assert.False(ConfigEditor.TryWrite("Server.cfg", "Port", "2594", false, out error));
            Assert.False(String.IsNullOrEmpty(error));

            Assert.False(ConfigEditor.TryWrite("Accounts.cfg", "ProtectPasswords", "None", false, out error));
            Assert.False(String.IsNullOrEmpty(error));

            Assert.False(ConfigEditor.TryWrite("Loot.cfg", "MaxProps", "8\nMaxProps=9", false, out error));
            Assert.False(String.IsNullOrEmpty(error));

            Assert.False(ConfigEditor.TryWrite("Loot.cfg", "MaxProps", new string('1', 513), false, out error));
            Assert.False(String.IsNullOrEmpty(error));

            Assert.False(ConfigEditor.TryWrite("../Config/Loot.cfg", "MaxProps", "9", false, out error));
            Assert.False(String.IsNullOrEmpty(error));

            Assert.False(ConfigEditor.TryWrite("NoSuchFile.cfg", "MaxProps", "9", false, out error));
            Assert.False(String.IsNullOrEmpty(error));
        }

        private static void Copy()
        {
            string source = FindSource();

            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, true);
            }

            Directory.CreateDirectory(Root);

            foreach (string file in Directory.GetFiles(source, "*.cfg"))
            {
                File.Copy(file, Path.Combine(Root, Path.GetFileName(file)), true);
            }
        }

        //
        // The repository's Config folder, found above the test output. The
        // search starts at the parent of the output so a copy left in the
        // output by an earlier run is never taken for the source.
        //
        private static string FindSource()
        {
            DirectoryInfo directory =
                new DirectoryInfo(AppContext.BaseDirectory).Parent;

            while (directory != null)
            {
                string candidate = Path.Combine(directory.FullName, "Config");

                if (File.Exists(Path.Combine(candidate, "Server.cfg")) &&
                    File.Exists(Path.Combine(directory.FullName, "NexusUO.sln")))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }

            throw new InvalidOperationException(
                "The Config folder was not found above the test output.");
        }
    }
}
