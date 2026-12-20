// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 NexusUO

using System;
using System.Collections.Generic;

using Server.Crucible.Frameworks.MyRunUO;

using Xunit;

namespace Server.Tests;

//
// The rules behind a profile's skill list. The old MyRunUO did this inside its
// database writer; here it is a pure function, so it can be tested without a
// shard, a client or a database.
//
public class MyRunUOTests
{
    private static readonly SkillValue[] Skills =
    {
        new SkillValue(1, "Magery", 100.0),
        new SkillValue(2, "Evaluate Intelligence", 70.4),
        new SkillValue(3, "Meditation", 55.0),
        new SkillValue(4, "Fishing", 20.0),
        new SkillValue(5, "Camping", 0.0)
    };

    [Fact]
    public void Select_keeps_every_trained_skill_at_its_exact_value()
    {
        List<SkillProfile> result = CharacterProfiles.Select(Skills);

        Assert.Equal(4, result.Count);
        Assert.Equal("Magery", result[0].Name);
        Assert.Equal(100.0, result[0].Value);
        Assert.Equal("Evaluate Intelligence", result[1].Name);
        Assert.Equal(70.4, result[1].Value);
        Assert.Equal(20.0, result[3].Value);
    }

    [Fact]
    public void Select_sorts_by_value_then_skill_id()
    {
        var tied = new[]
        {
            new SkillValue(9, "Second", 50.0),
            new SkillValue(3, "First", 50.0)
        };

        List<SkillProfile> result = CharacterProfiles.Select(tied);

        Assert.Equal("First", result[0].Name);
        Assert.Equal("Second", result[1].Name);
    }

    [Fact]
    public void Select_drops_unused_skills()
    {
        List<SkillProfile> result = CharacterProfiles.Select(Skills);

        Assert.DoesNotContain(result, skill => skill.Name == "Camping");
    }

    [Fact]
    public void Select_drops_skills_below_one_tenth()
    {
        var skills = new[]
        {
            new SkillValue(1, "Below", 0.09),
            new SkillValue(2, "At", 0.1),
            new SkillValue(3, "Above", 0.11)
        };

        List<SkillProfile> result = CharacterProfiles.Select(skills);

        Assert.Equal(2, result.Count);
        Assert.Equal("At", result[1].Name);
        Assert.Equal("Above", result[0].Name);
    }

    [Fact]
    public void Select_rounds_to_one_decimal_place()
    {
        var skills = new[] { new SkillValue(1, "Magery", 55.54) };

        Assert.Equal(55.5, CharacterProfiles.Select(skills)[0].Value);
    }

    [Fact]
    public void Select_on_a_new_character_is_empty()
    {
        Assert.Empty(CharacterProfiles.Select(new List<SkillValue>()));
        Assert.Empty(CharacterProfiles.Select(null));
    }

    [Fact]
    public void Listed_is_false_without_a_character()
    {
        Assert.False(CharacterProfiles.Listed(null));
    }

    [Fact]
    public void WholeSeconds_and_WholeDays_truncate_and_clamp()
    {
        Assert.Equal(3661, CharacterProfiles.WholeSeconds(TimeSpan.FromSeconds(3661.9)));
        Assert.Equal(0, CharacterProfiles.WholeSeconds(TimeSpan.FromSeconds(-5)));
        Assert.Equal(3, CharacterProfiles.WholeDays(TimeSpan.FromDays(3.9)));
        Assert.Equal(0, CharacterProfiles.WholeDays(TimeSpan.Zero));
    }

    [Fact]
    public void FormatUtc_treats_saved_ticks_as_utc_and_skips_the_default()
    {
        Assert.Null(CharacterProfiles.FormatUtc(DateTime.MinValue));

        var value = new DateTime(2026, 12, 17, 15, 4, 5, DateTimeKind.Unspecified);

        Assert.Equal("2026-12-17T15:04:05Z", CharacterProfiles.FormatUtc(value));
    }

    [Fact]
    public void Matches_accepts_character_name_guild_name_and_guild_abbreviation()
    {
        Assert.True(CharacterProfiles.Matches(
            "Headless Player",
            "Knights of Nexus",
            "KNT",
            "headless"));
        Assert.True(CharacterProfiles.Matches(
            "Headless Player",
            "Knights of Nexus",
            "KNT",
            "knights of nexus"));
        Assert.True(CharacterProfiles.Matches(
            "Headless Player",
            "Knights of Nexus",
            "KNT",
            "knt"));
        Assert.False(CharacterProfiles.Matches(
            "Headless Player",
            "Knights of Nexus",
            "KNT",
            "mages"));
    }

    [Fact]
    public void Matches_a_guild_query_returns_every_member_of_that_guild()
    {
        string[] members = { "Alpha", "Beta", "Gamma" };

        foreach (string member in members)
        {
            Assert.True(CharacterProfiles.Matches(
                member,
                "Iron Wolves",
                "IW",
                "Iron Wolves"));
            Assert.True(CharacterProfiles.Matches(
                member,
                "Iron Wolves",
                "IW",
                "iw"));
        }
    }

    [Fact]
    public void GuildMatches_matches_name_and_abbreviation_only_on_a_real_search()
    {
        Assert.True(CharacterProfiles.GuildMatches(
            "Nexus Test Guild",
            "NTG",
            "nexus"));
        Assert.True(CharacterProfiles.GuildMatches(
            "Nexus Test Guild",
            "NTG",
            "ntg"));
        Assert.False(CharacterProfiles.GuildMatches(
            "Nexus Test Guild",
            "NTG",
            "headless"));
        Assert.False(CharacterProfiles.GuildMatches(
            "Nexus Test Guild",
            "NTG",
            "  "));
    }

    [Fact]
    public void SafeWebsite_accepts_web_links_and_adds_https_to_a_bare_host()
    {
        Assert.Equal(
            "https://example.com/",
            CharacterProfiles.SafeWebsite(" example.com "));
        Assert.Equal(
            "http://example.com/guild",
            CharacterProfiles.SafeWebsite("http://example.com/guild"));
        Assert.Null(CharacterProfiles.SafeWebsite(""));
        Assert.Null(CharacterProfiles.SafeWebsite(null));
        Assert.Null(CharacterProfiles.SafeWebsite("javascript:alert(1)"));
        Assert.Null(CharacterProfiles.SafeWebsite("ftp://example.com"));
        Assert.Null(CharacterProfiles.SafeWebsite("two words.com"));
    }

    [Fact]
    public void Matches_trims_the_query_and_treats_blank_as_all()
    {
        Assert.True(CharacterProfiles.Matches(null, null, null, "  "));
        Assert.False(CharacterProfiles.Matches("Solo", null, null, "guild"));
        Assert.True(CharacterProfiles.Matches(
            "Headless Player",
            null,
            null,
            "  player  "));
    }
}
