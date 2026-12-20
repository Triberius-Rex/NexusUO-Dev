// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Mobiles;

using Xunit;

namespace Server.Tests;

//
// The daily play-time buckets stored on a character. These read and write the
// dictionary the character saves, without a shard or a client.
//
public class DailyPlayTimeTests
{
    [Fact]
    public void Session_crossing_midnight_splits_at_utc_midnight()
    {
        var buckets = new Dictionary<int, TimeSpan>();

        DateTime start = new DateTime(2026, 12, 16, 23, 30, 0, DateTimeKind.Utc);
        DateTime end = new DateTime(2026, 12, 17, 0, 30, 0, DateTimeKind.Utc);

        PlayerMobile.AccumulateDailyPlayTime(buckets, start, end, 30);

        Assert.Equal(
            TimeSpan.FromMinutes(30),
            buckets[PlayerMobile.DailyPlayTimeKey(start)]);
        Assert.Equal(
            TimeSpan.FromMinutes(30),
            buckets[PlayerMobile.DailyPlayTimeKey(end)]);
        Assert.Equal(
            new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc),
            PlayerMobile.DailyPlayTimeDate(PlayerMobile.DailyPlayTimeKey(end)));
    }

    [Fact]
    public void Second_session_on_the_same_day_adds_to_the_bucket()
    {
        var buckets = new Dictionary<int, TimeSpan>();

        DateTime day = new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

        PlayerMobile.AccumulateDailyPlayTime(buckets, day, day.AddMinutes(20), 30);
        PlayerMobile.AccumulateDailyPlayTime(
            buckets,
            day.AddHours(2),
            day.AddHours(2).AddMinutes(15),
            30);

        Assert.Single(buckets);
        Assert.Equal(
            TimeSpan.FromMinutes(35),
            buckets[PlayerMobile.DailyPlayTimeKey(day)]);
    }

    [Fact]
    public void Buckets_older_than_the_keep_window_are_removed()
    {
        var buckets = new Dictionary<int, TimeSpan>();

        DateTime old = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
        DateTime current = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

        buckets[PlayerMobile.DailyPlayTimeKey(old)] = TimeSpan.FromMinutes(5);

        PlayerMobile.AccumulateDailyPlayTime(
            buckets,
            current,
            current.AddMinutes(10),
            30);

        Assert.False(buckets.ContainsKey(PlayerMobile.DailyPlayTimeKey(old)));
        Assert.Equal(
            TimeSpan.FromMinutes(10),
            buckets[PlayerMobile.DailyPlayTimeKey(current)]);
    }

    [Fact]
    public void Empty_or_backwards_session_adds_nothing()
    {
        var buckets = new Dictionary<int, TimeSpan>();
        DateTime day = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

        PlayerMobile.AccumulateDailyPlayTime(buckets, day, day, 30);
        PlayerMobile.AccumulateDailyPlayTime(buckets, day, day.AddMinutes(-5), 30);
        PlayerMobile.AccumulateDailyPlayTime(buckets, DateTime.MinValue, day, 30);

        Assert.Empty(buckets);
    }
}
