using System.Collections.Generic;

using Server.Crucible.Frameworks.MyRunUO;

using Xunit;

namespace Server.Tests;

//
// The rules that decide what a private character shows. The old MyRunUO did
// this inside its database writer; here it is a pure function, so it can be
// tested without a shard, a client or a database.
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

    [Theory]
    [InlineData(100.0, 100.0)]
    [InlineData(99.9, 90.0)]
    [InlineData(70.4, 70.0)]
    [InlineData(9.9, 0.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(-5.0, 0.0)]
    public void Coarse_rounds_down_to_ten(double value, double expected)
    {
        Assert.Equal(expected, CharacterProfiles.Coarse(value));
    }

    [Fact]
    public void Select_private_keeps_three_best_at_a_general_level()
    {
        List<SkillProfile> result =
            CharacterProfiles.Select(Skills, false, CharacterProfiles.PublicSkillCount);

        Assert.Equal(3, result.Count);
        Assert.Equal("Magery", result[0].Name);
        Assert.Equal(100.0, result[0].Value);
        Assert.Equal("Evaluate Intelligence", result[1].Name);
        Assert.Equal(70.0, result[1].Value);
        Assert.Equal("Meditation", result[2].Name);
        Assert.Equal(50.0, result[2].Value);
    }

    [Fact]
    public void Select_public_keeps_every_skill_at_its_exact_value()
    {
        List<SkillProfile> result =
            CharacterProfiles.Select(Skills, true, CharacterProfiles.PublicSkillCount);

        Assert.Equal(4, result.Count);
        Assert.Equal(70.4, result[1].Value);
        Assert.Equal(20.0, result[3].Value);
    }

    [Fact]
    public void Select_drops_unused_skills()
    {
        List<SkillProfile> result =
            CharacterProfiles.Select(Skills, true, CharacterProfiles.PublicSkillCount);

        Assert.DoesNotContain(result, skill => skill.Name == "Camping");
    }

    [Fact]
    public void Select_on_a_new_character_is_empty()
    {
        Assert.Empty(CharacterProfiles.Select(new List<SkillValue>(), false, 3));
        Assert.Empty(CharacterProfiles.Select(null, true, 3));
    }
}
