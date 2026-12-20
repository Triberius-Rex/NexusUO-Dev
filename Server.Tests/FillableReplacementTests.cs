// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using Server.Items;

using Xunit;

namespace Server.Tests
{
    //
    // The fillable chest converter maps each plain dungeon chest, crate or
    // barrel class to the fillable class with the same graphic, and leaves
    // classes without a fillable counterpart alone.
    //
    public sealed class FillableReplacementTests
    {
        [Fact]
        public void The_plain_chests_and_crates_map_to_their_fillable_class()
        {
            Assert.Equal(typeof(FillableWoodenChest), FillableContainer.FillableReplacement(typeof(WoodenChest)));
            Assert.Equal(typeof(FillableMetalChest), FillableContainer.FillableReplacement(typeof(MetalChest)));
            Assert.Equal(typeof(FillableMetalGoldenChest), FillableContainer.FillableReplacement(typeof(MetalGoldenChest)));
            Assert.Equal(typeof(FillableLargeCrate), FillableContainer.FillableReplacement(typeof(LargeCrate)));
            Assert.Equal(typeof(FillableSmallCrate), FillableContainer.FillableReplacement(typeof(SmallCrate)));
            Assert.Equal(typeof(FillableBarrel), FillableContainer.FillableReplacement(typeof(Barrel)));
        }

        [Fact]
        public void A_class_with_no_fillable_counterpart_is_not_replaced()
        {
            Assert.Null(FillableContainer.FillableReplacement(typeof(FullBookcase)));
            Assert.Null(FillableContainer.FillableReplacement(typeof(FillableWoodenChest)));
            Assert.Null(FillableContainer.FillableReplacement(typeof(Bag)));
        }
    }
}
