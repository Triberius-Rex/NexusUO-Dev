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
}
