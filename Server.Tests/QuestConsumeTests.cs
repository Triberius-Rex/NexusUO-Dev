// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

using Server;
using Server.Crucible.Frameworks.Quests;
using Server.Engines.Quests;
using Server.Items;
using Server.Misc;
using Server.Mobiles;

using Xunit;

namespace Server.Tests
{
    public class QuestConsumeTests
    {
        private static bool s_MapsReady;
        private static bool s_TileDataReady;
        private static bool s_TimerReady;
        private static bool s_WorldReady;

        public QuestConsumeTests()
        {
            ScriptCompiler.Assemblies = new[]
            {
                typeof(Rat).Assembly,
                typeof(ScriptCompiler).Assembly
            };
        }

        [Fact]
        public void TwoConsumingObtainsOfSameItemRequireTheTotal()
        {
            var definition = BuildTwoBoneObtains();
            var quest = new PrototypeQuest(definition);

            Assert.Equal(2, quest.Objectives.Count);

            // Four bones cannot satisfy 3 + 2, so neither objective may take any.
            Assert.False(
                ObtainTypeObjective.CanConsumeAll(quest, type => 4));

            // Five bones satisfy both objectives together.
            Assert.True(
                ObtainTypeObjective.CanConsumeAll(quest, type => 5));
        }

        [Fact]
        public void TurnInWithShortTotalDeletesNothing()
        {
            EnsureRuntime();

            var definition = BuildTwoBoneObtains();
            var quest = new PrototypeQuest(definition);
            var player = new PlayerMobile();
            var pack = new Backpack();
            var bones = new Bone(4);

            try
            {
                player.AddItem(pack);

                Assert.Same(pack, player.Backpack);
                Assert.True(player.AddToBackpack(bones));

                quest.Owner = player;
                player.Quests.Add(quest);

                // Both objectives count the same carried bones. Completing them
                // with four bones would allow turn-in if each objective took its
                // own amount without checking the combined total.
                foreach (var objective in quest.Objectives)
                {
                    if (objective is ObtainTypeObjective obtain)
                    {
                        obtain.UpdateTime();
                    }
                }

                Assert.True(quest.Completed);
                Assert.Equal(4, ObtainTypeObjective.CountItems(player, typeof(Bone)));

                bool deleted = QuestHelper.TryDeleteItems(quest);

                Assert.False(deleted);
                Assert.Equal(4, ObtainTypeObjective.CountItems(player, typeof(Bone)));
                Assert.False(bones.Deleted);
                Assert.Equal(4, bones.Amount);
            }
            finally
            {
                if (!bones.Deleted)
                    bones.Delete();

                if (!pack.Deleted)
                    pack.Delete();

                MondainQuestData.QuestData?.Remove(player);

                if (!player.Deleted)
                    player.Delete();
            }
        }

        [Fact]
        public void TurnInWithFullTotalRemovesAllBones()
        {
            EnsureRuntime();

            var definition = BuildTwoBoneObtains();
            var quest = new PrototypeQuest(definition);
            var player = new PlayerMobile();
            var pack = new Backpack();
            var bones = new Bone(5);

            try
            {
                player.AddItem(pack);

                Assert.Same(pack, player.Backpack);
                Assert.True(player.AddToBackpack(bones));

                quest.Owner = player;
                player.Quests.Add(quest);

                foreach (var objective in quest.Objectives)
                {
                    if (objective is ObtainTypeObjective obtain)
                    {
                        obtain.UpdateTime();
                    }
                }

                Assert.True(quest.Completed);
                Assert.Equal(5, ObtainTypeObjective.CountItems(player, typeof(Bone)));

                bool deleted = QuestHelper.TryDeleteItems(quest);

                Assert.True(deleted);
                Assert.Equal(0, ObtainTypeObjective.CountItems(player, typeof(Bone)));
                Assert.True(bones.Deleted);

                foreach (var objective in quest.Objectives)
                {
                    if (objective is ObtainTypeObjective obtain)
                    {
                        Assert.True(obtain.Consumed);
                    }
                }
            }
            finally
            {
                if (!bones.Deleted)
                    bones.Delete();

                if (!pack.Deleted)
                    pack.Delete();

                MondainQuestData.QuestData?.Remove(player);

                if (!player.Deleted)
                    player.Delete();
            }
        }

        private static void EnsureRuntime()
        {
            EnsureMaps();
            EnsureTimer();
            EnsureWorld();
            EnsureQuestData();
            EnsureTileData();
        }

        private static QuestDefinition BuildTwoBoneObtains()
        {
            var definition = new QuestDefinition
            {
                Id = "two-bone-obtains",
                Name = "Two Bone Obtains"
            };

            definition.Objectives.Add(
                new QuestObjectiveDefinition
                {
                    Kind = "obtain",
                    TypeName = "Bone",
                    Name = "bone",
                    Amount = 3,
                    Consume = true
                });

            definition.Objectives.Add(
                new QuestObjectiveDefinition
                {
                    Kind = "obtain",
                    TypeName = "Bone",
                    Name = "bone",
                    Amount = 2,
                    Consume = true
                });

            return definition;
        }

        private static void EnsureMaps()
        {
            if (s_MapsReady)
                return;

            MapDefinitions.Configure();
            s_MapsReady = true;
        }

        private static void EnsureTimer()
        {
            if (s_TimerReady)
                return;

            Timer.Init(Core.TickCount);
            s_TimerReady = true;
        }

        private static void EnsureWorld()
        {
            if (s_WorldReady)
                return;

            PropertyInfo mobiles = typeof(World).GetProperty(
                nameof(World.Mobiles),
                BindingFlags.Public | BindingFlags.Static);

            PropertyInfo items = typeof(World).GetProperty(
                nameof(World.Items),
                BindingFlags.Public | BindingFlags.Static);

            mobiles?.SetValue(null, new Dictionary<Serial, Mobile>());
            items?.SetValue(null, new Dictionary<Serial, Item>());

            s_WorldReady = true;
        }

        private static void EnsureQuestData()
        {
            if (MondainQuestData.QuestData != null &&
                MondainQuestData.ChainData != null)
            {
                return;
            }

            MondainQuestData.QuestData =
                new Dictionary<PlayerMobile, List<BaseQuest>>();

            MondainQuestData.ChainData =
                new Dictionary<PlayerMobile, Dictionary<QuestChain, BaseChain>>();
        }

        private static void EnsureTileData()
        {
            if (s_TileDataReady)
                return;

            //
            // Creating a Backpack or Bone reads TileData. The test output has no
            // tiledata.mul, so make a zero-filled file with the 7.0.0.0 layout
            // and load it from the temp folder. Items only need valid table
            // entries; the test does not check graphics or weights.
            //
            string dir = Path.Combine(
                Path.GetTempPath(),
                "nexusuo-quest-test-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(dir);

            string path = Path.Combine(dir, "tiledata.mul");

            using (FileStream stream = File.Create(path))
            {
                stream.SetLength(1644544);
            }

            Core.DataDirectories.Add(dir);

            try
            {
                _ = TileData.MaxItemValue;

                Assert.True(TileData.MaxItemValue > 0);
            }
            finally
            {
                Core.DataDirectories.Remove(dir);
                Directory.Delete(dir, true);
            }

            s_TileDataReady = true;
        }
    }
}
