// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Mobiles;

using Xunit;

namespace Server.Tests;

//
// Play time folded in at a save or logout: the time between the last mark and
// now goes into both game time and the daily bucket, and a second call at the
// same moment adds nothing.
//
public class PlayTimeFlushTests
{
    [Fact]
    public void Flush_folds_the_elapsed_time_into_game_time_and_the_day_bucket()
    {
        var buckets = new Dictionary<int, TimeSpan>();
        TimeSpan gameTime = TimeSpan.FromMinutes(5);
        DateTime mark = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
        DateTime now = mark.AddMinutes(15);

        PlayerMobile.FoldPlayTime(ref gameTime, ref mark, buckets, now);

        Assert.Equal(TimeSpan.FromMinutes(20), gameTime);
        Assert.Equal(now, mark);
        Assert.Equal(
            TimeSpan.FromMinutes(15),
            buckets[PlayerMobile.DailyPlayTimeKey(mark)]);
    }

    [Fact]
    public void Second_flush_at_the_same_time_adds_nothing()
    {
        var buckets = new Dictionary<int, TimeSpan>();
        TimeSpan gameTime = TimeSpan.Zero;
        DateTime mark = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
        DateTime now = mark.AddMinutes(10);

        PlayerMobile.FoldPlayTime(ref gameTime, ref mark, buckets, now);
        PlayerMobile.FoldPlayTime(ref gameTime, ref mark, buckets, now);

        Assert.Equal(TimeSpan.FromMinutes(10), gameTime);
        Assert.Equal(
            TimeSpan.FromMinutes(10),
            buckets[PlayerMobile.DailyPlayTimeKey(now)]);
    }

    [Fact]
    public void Time_between_two_saves_is_split_across_midnight()
    {
        var buckets = new Dictionary<int, TimeSpan>();
        TimeSpan gameTime = TimeSpan.Zero;
        DateTime mark = new DateTime(2026, 12, 19, 23, 50, 0, DateTimeKind.Utc);

        PlayerMobile.FoldPlayTime(ref gameTime, ref mark, buckets, mark.AddMinutes(20));

        Assert.Equal(TimeSpan.FromMinutes(20), gameTime);
        Assert.Equal(
            TimeSpan.FromMinutes(10),
            buckets[PlayerMobile.DailyPlayTimeKey(mark)]);
        Assert.Equal(
            TimeSpan.FromMinutes(10),
            buckets[PlayerMobile.DailyPlayTimeKey(mark.AddMinutes(20))]);
    }

    [Fact]
    public void Flush_with_no_mark_adds_nothing()
    {
        var buckets = new Dictionary<int, TimeSpan>();
        TimeSpan gameTime = TimeSpan.FromMinutes(3);
        DateTime mark = DateTime.MinValue;

        PlayerMobile.FoldPlayTime(
            ref gameTime,
            ref mark,
            buckets,
            new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc));

        Assert.Equal(TimeSpan.FromMinutes(3), gameTime);
        Assert.Equal(DateTime.MinValue, mark);
        Assert.Empty(buckets);
    }
}
