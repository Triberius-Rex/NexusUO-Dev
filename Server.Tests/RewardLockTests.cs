// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System.Collections.Generic;
using System.Reflection;

using Server;
using Server.Network;

using Xunit;

namespace Server.Tests
{
    //
    // Unconfirmed event reward items are locked until the next world save.
    // These tests check the lock itself and the shared hooks it uses; they
    // do not deliver a live reward.
    //
    public class RewardLockTests
    {
        private sealed class StackableProbe : Item
        {
            public StackableProbe()
                : base(0x1)
            {
                Stackable = true;
            }
        }

        private static void EnsureRuntime()
        {
            EnsureWorld();
            EnsureTileData();
        }

        private static void EnsureTileData()
        {
            // Creating an Item reads TileData; the test output has no tiledata.mul,
            // so use a zero-filled file in the temp folder (same as QuestConsumeTests).
            string dir = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "nexusuo-rewardlock-test-" + System.Guid.NewGuid().ToString("N"));

            System.IO.Directory.CreateDirectory(dir);

            string path = System.IO.Path.Combine(dir, "tiledata.mul");

            using (System.IO.FileStream stream = System.IO.File.Create(path))
            {
                stream.SetLength(1644544);
            }

            Core.DataDirectories.Add(dir);

            try
            {
                _ = TileData.ItemTable;
            }
            finally
            {
                Core.DataDirectories.Remove(dir);
                System.IO.Directory.Delete(dir, true);
            }
        }

        private static void EnsureWorld()
        {
            PropertyInfo items = typeof(World).GetProperty(
                "Items",
                BindingFlags.Public | BindingFlags.Static);

            if (World.Items == null)
            {
                items.GetSetMethod(true).Invoke(null, new object[] { new Dictionary<Serial, Item>() });
            }

            PropertyInfo mobiles = typeof(World).GetProperty(
                "Mobiles",
                BindingFlags.Public | BindingFlags.Static);

            if (World.Mobiles == null)
            {
                mobiles.GetSetMethod(true).Invoke(null, new object[] { new Dictionary<Serial, Mobile>() });
            }
        }

        [Fact]
        public void LockedItemIsRefusedForLiftTradeEquipAndStack()
        {
            EnsureRuntime();

            var item = new Item(0x1);
            var stacked = new StackableProbe();
            var stack = new StackableProbe();
            var mobile = new Mobile();

            try
            {
                Assert.False(RewardHoldLock.IsLocked(item));

                RewardHoldLock.Lock(item);

                Assert.True(RewardHoldLock.IsLocked(item));
                Assert.True(RewardHoldLock.Count >= 1);

                LRReason reject = LRReason.Inspecific;
                Assert.False(item.CheckLift(null, item, ref reject));
                Assert.Equal(LRReason.CannotLift, reject);

                Assert.False(item.CheckEquip(mobile, false));
                Assert.False(mobile.CheckTrade(null, item, null, false, false, 0, 0));

                RewardHoldLock.Lock(stacked);

                Assert.False(stacked.StackWith(null, stack, false));
                Assert.False(stack.Deleted);
                Assert.Equal(1, stack.Amount);

                RewardHoldLock.Unlock(item);
                RewardHoldLock.Unlock(stacked);

                Assert.False(RewardHoldLock.IsLocked(item));
                Assert.True(item.CheckEquip(mobile, false));
                Assert.True(mobile.CheckTrade(null, item, null, false, false, 0, 0));
                Assert.True(stacked.StackWith(null, stack, false));
            }
            finally
            {
                RewardHoldLock.Unlock(item);
                RewardHoldLock.Unlock(stacked);

                if (!item.Deleted)
                {
                    item.Delete();
                }

                if (!stacked.Deleted)
                {
                    stacked.Delete();
                }

                if (!stack.Deleted)
                {
                    stack.Delete();
                }
            }
        }

        [Fact]
        public void ItemDoubleClickEventReachesSubscribers()
        {
            EnsureRuntime();

            var item = new Item(0x1);
            Item seenItem = null;
            Mobile seenFrom = null;

            ItemDoubleClickEventHandler handler = (clicked, from) =>
            {
                seenItem = clicked;
                seenFrom = from;
            };

            try
            {
                EventSink.ItemDoubleClick += handler;

                try
                {
                    EventSink.InvokeItemDoubleClick(item, null);
                }
                finally
                {
                    EventSink.ItemDoubleClick -= handler;
                }

                Assert.Same(item, seenItem);
                Assert.Null(seenFrom);
            }
            finally
            {
                if (!item.Deleted)
                {
                    item.Delete();
                }
            }
        }
    }
}
