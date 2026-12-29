using System;
using System.Linq;
using OpenScct.Core;
using OpenScct.Game.AI;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>The traits a host sets for a bot (docs/AI.md, "Traits").</summary>
public sealed class AiTraitsTests
{
    private static readonly AiTrait[] All = Enum.GetValues<AiTrait>();

    [Fact]
    public void NothingSetPlaysAsTheSkillAndTheStyle()
    {
        foreach (AiSkill skill in Enum.GetValues<AiSkill>())
        {
            AiDifficulty usual = AiDifficulty.For(skill);
            Assert.Same(usual, usual.With(AiTraits.None));
            // Taken away again, nothing stays behind for the next bot.
            Assert.Equal(usual, AiDifficulty.For(skill).With(AiTraits.None));
        }

        foreach (AiStyle style in Enum.GetValues<AiStyle>())
        {
            AiPersonality born = AiPersonality.Create(style, new SimRandom(7, 1, 1));
            Assert.Equal(born, AiTraits.None.Apply(born));
            Assert.Equal(1f / born.Aggression, born.Patience);
        }

        Assert.All(All, t => Assert.Equal((0f, 1f), (AiTraits.None.Lean(t), AiTraits.None.Factor(t))));
    }

    /// <summary>A skill's own place on a slider gives the skill's own numbers, so moving a slider and back changes nothing much.</summary>
    [Fact]
    public void TheSkillsStandOnTheSliders()
    {
        foreach (AiSkill skill in Enum.GetValues<AiSkill>())
        {
            AiDifficulty usual = AiDifficulty.For(skill);
            AiTraits set = AiTraits.None;
            foreach (AiTrait trait in All.Where(AiTraits.FollowsSkill))
                set = set.With(trait, AiTraits.Preset(trait, 1, skill, null));
            Assert.Equal(usual, usual.With(set) with { Traits = AiTraits.None });
        }
    }

    [Fact]
    public void MoreOfASkillIsBetter()
    {
        AiDifficulty Of(AiTrait trait, int value) => AiDifficulty.For(AiSkill.Normal).With(AiTraits.None.With(trait, value));
        for (int v = 0; v < 100; v += 5)
        {
            Assert.True(Of(AiTrait.Aim, v).AimSettledDegrees > Of(AiTrait.Aim, v + 5).AimSettledDegrees);
            Assert.True(Of(AiTrait.Reaction, v).ReactionTime > Of(AiTrait.Reaction, v + 5).ReactionTime);
            Assert.True(Of(AiTrait.Awareness, v).SightRange < Of(AiTrait.Awareness, v + 5).SightRange);
            Assert.True(Of(AiTrait.Stealth, v).Stealth < Of(AiTrait.Stealth, v + 5).Stealth);
            Assert.True(BlindK.WildChance(v) < BlindK.WildChance(v + 5));
        }
    }

    [Fact]
    public void TextComesBackAndWhatIsWrongIsMadeSafe()
    {
        AiTraits some = AiTraits.None.With(AiTrait.Aim, 0).With(AiTrait.Holding, 100).With(AiTrait.BlindFire, 37);
        Assert.Equal(some, AiTraits.Parse(some.ToText()));
        Assert.Equal((0, 100, 37, null), (some[AiTrait.Aim]!.Value, some[AiTrait.Holding]!.Value, some[AiTrait.BlindFire]!.Value, some[AiTrait.Reaction]));
        Assert.Equal(string.Empty, AiTraits.None.ToText());

        // Every trait set, and still short.
        AiTraits all = All.Aggregate(AiTraits.None, (t, trait) => t.With(trait, 100));
        Assert.Equal(AiTraits.Count, All.Length);
        Assert.Equal(all, AiTraits.Parse(all.ToText()));
        Assert.InRange(all.ToText().Length, 1, 3 * AiTraits.Count);

        Assert.Equal(100, AiTraits.Parse("aff")[AiTrait.Aim]);
        Assert.Equal(AiTraits.None.With(AiTrait.Reaction, 16), AiTraits.Parse("z20a-1b10c"));
        Assert.Equal(AiTraits.None, AiTraits.Parse(null));
        Assert.Equal((0, 100), (AiTraits.None.With(AiTrait.Aim, -5)[AiTrait.Aim], AiTraits.None.With(AiTrait.Aim, 900)[AiTrait.Aim]));

        Assert.Null(all.For(0)[AiTrait.Traps]);
        Assert.Null(all.For(1)[AiTrait.Stealth]);
        Assert.Equal(15, All.Count(t => all.For(0)[t] is not null));
        Assert.Equal(17, All.Count(t => all.For(1)[t] is not null));
    }

    [Fact]
    public void ATraitTakesThePlaceOfTheStyles()
    {
        AiPersonality born = AiPersonality.Create(AiStyle.Aggressive, new SimRandom(3, 1, 1));
        AiPersonality calm = AiTraits.None.With(AiTrait.Aggression, 0).With(AiTrait.Teamwork, 80).Apply(born);
        Assert.Equal((0.5f, 1f, born.Utility, born.Patience), (calm.Aggression, calm.Teamwork, calm.Utility, calm.Patience));
        Assert.True(AiTraits.Preset(AiTrait.Aggression, 1, AiSkill.Normal, AiStyle.Aggressive) > AiTraits.Preset(AiTrait.Aggression, 1, AiSkill.Normal, AiStyle.Patient));
        Assert.True(AiTraits.Preset(AiTrait.Patience, 1, AiSkill.Normal, AiStyle.Patient) > 50);
        Assert.True(AiTraits.Preset(AiTrait.Teamwork, 1, AiSkill.Normal, AiStyle.Support) > AiTraits.Preset(AiTrait.Teamwork, 1, AiSkill.Normal, null));
    }
}
