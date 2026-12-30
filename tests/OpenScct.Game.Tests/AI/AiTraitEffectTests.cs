using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Every slider does what its line in the menu says, for either side (docs/AI.md, "Traits").</summary>
public sealed class AiTraitEffectTests
{
    /// <summary>What a trait promises, as a number that is higher at 100 than at 0.</summary>
    private static readonly Dictionary<(AiTrait Trait, int Team), Func<BotScene, float>> Promises = new()
    {
        [(AiTrait.Aim, 0)] = s => -s.Spy.Difficulty.AimSettledDegrees,
        [(AiTrait.Aim, 1)] = s => -s.Merc.Difficulty.AimSettledDegrees,
        [(AiTrait.Reaction, 0)] = s => -s.Spy.ReactionTime,
        [(AiTrait.Reaction, 1)] = s => -s.Merc.ReactionTime,
        [(AiTrait.Awareness, 0)] = s => s.Spy.Difficulty.SightRange * s.Spy.Difficulty.HearingScale,
        [(AiTrait.Awareness, 1)] = s => s.Merc.Difficulty.SightRange * s.Merc.Difficulty.HearingScale,
        [(AiTrait.Aggression, 0)] = s => s.Spy.Personality.Aggression,
        [(AiTrait.Aggression, 1)] = s => -RangeAfter(s, 1000f, 1400f, 3f),
        [(AiTrait.Patience, 0)] = s => s.Spy.Traits.Factor(AiTrait.Patience),
        [(AiTrait.Patience, 1)] = s => s.Merc.Difficulty.SearchSeconds * s.Merc.Personality.Patience,
        [(AiTrait.Caution, 0)] = s => -Ticked(s).Nerve,
        [(AiTrait.Caution, 1)] = s => RangeAfter(s, 420f, 650f, 2.5f),
        [(AiTrait.Teamwork, 0)] = s => s.Spy.Teamwork,
        [(AiTrait.Teamwork, 1)] = s => -Share(i => s.Merc.PlaysAlone(1000f + (i * 30f))),
        [(AiTrait.Curiosity, 0)] = s => -Ticked(s).LookBackFactor,
        [(AiTrait.Curiosity, 1)] = s => Ticked(s, merc: true).ChaseLean(new AiContact(s.Spy.Pawn!) { Source = AiContactSource.Heard }),
        [(AiTrait.Composure, 0)] = s => s.Spy.Traits.Lean(AiTrait.Composure),
        [(AiTrait.Composure, 1)] = s => -Ticked(s, merc: true).UnderFireSpread,
        [(AiTrait.Objective, 0)] = s => Ticked(s).ObjectiveLean,
        [(AiTrait.Objective, 1)] = s => -Ticked(s, merc: true).AlarmDelay,
        [(AiTrait.Hunting, 0)] = s => Ticked(s).HuntLean,
        [(AiTrait.Hunting, 1)] = s => Ticked(s, merc: true).ChaseLean(new AiContact(s.Spy.Pawn!)),
        [(AiTrait.Holding, 1)] = s => Ticked(s, merc: true).HoldFactor,
        [(AiTrait.Stealth, 0)] = s => s.Spy.Difficulty.Stealth,
        [(AiTrait.Gadgets, 0)] = s => s.Spy.Utility,
        [(AiTrait.Gadgets, 1)] = s => Ticked(s, merc: true).FlareChance + s.Merc.Utility,
        [(AiTrait.Vision, 0)] = s => s.Spy.Traits.Factor(AiTrait.Vision),
        [(AiTrait.Vision, 1)] = s => Ticked(s, merc: true).GuardMotionShare,
        [(AiTrait.CloseCombat, 0)] = s => s.Spy.Difficulty.MeleeUse,
        [(AiTrait.CloseCombat, 1)] = s => s.Merc.Difficulty.MeleeUse,
        [(AiTrait.Traps, 1)] = TrapsWanted,
        [(AiTrait.BlindFire, 1)] = BurstsAtAVanishedSpy,
    };

    public static TheoryData<AiTrait, int> Rows()
    {
        var rows = new TheoryData<AiTrait, int>();
        foreach (AiTrait trait in Enum.GetValues<AiTrait>())
            for (int team = 0; team < 2; team++)
                if (AiTraits.Applies(trait, team)) rows.Add(trait, team);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void NoneAndAllOfATraitPlayDifferently(AiTrait trait, int team)
    {
        float none = Measure(0), all = Measure(100);
        Assert.True(all > none, $"{trait} of side {team}: {none} at 0, {all} at 100");

        float Measure(int value)
        {
            using BotScene scene = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Hard).With(AiTraits.None.With(trait, value)));
            return Promises[(trait, team)](scene);
        }
    }

    /// <summary>What a host sets by hand shows at every skill: an Easy bot's noise does not swallow it.</summary>
    [Fact]
    public void ALeaningSetByHandIsNotLostInTheNoise()
    {
        AiDifficulty easy = AiDifficulty.For(AiSkill.Easy);
        Assert.Equal(AiK.SetDecisionNoise, easy.With(AiTraits.None.With(AiTrait.Hunting, 90)).DecisionNoise);
        Assert.Equal(easy.DecisionNoise, easy.With(AiTraits.None.With(AiTrait.Aim, 90)).DecisionNoise);
        Assert.Equal(easy.DecisionNoise, easy.With(AiTraits.None.With(AiTrait.Hunting, 50)).DecisionNoise);
        AiDifficulty expert = AiDifficulty.For(AiSkill.Expert);
        Assert.Equal(expert.DecisionNoise, expert.With(AiTraits.None.With(AiTrait.Hunting, 90)).DecisionNoise);
    }

    [Theory]
    [InlineData(AiSkill.Easy, null, .6f, 1f)]
    [InlineData(AiSkill.Expert, null, 1f, 2f)]
    [InlineData(AiSkill.Expert, 0, 0f, .03f)]
    [InlineData(AiSkill.Expert, 20, .1f, .4f)]
    [InlineData(AiSkill.Easy, 100, 1f, 1f)]
    public void LowGadgetUseMeansFewFlares(AiSkill skill, int? gadgets, float least, float most)
    {
        using BotScene scene = BotScene.Start(difficulty: AiDifficulty.For(skill).With(AiTraits.None.With(AiTrait.Gadgets, gadgets)));
        Assert.InRange(Ticked(scene, merc: true).FlareChance, least, most);
    }

    [Fact]
    public void AnExpertLooksThroughTheTrackerOnSomePosts()
    {
        using BotScene scene = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert));
        Assert.InRange(scene.MercBrain.GuardMotionShare, .1f, .2f);
    }

    private static SpyAi Ticked(BotScene s)
    {
        s.Release(s.Spy);
        s.Step(1f);
        return (SpyAi)s.Spy.Brain!;
    }

    private static MercAi Ticked(BotScene s, bool merc)
    {
        Assert.True(merc);
        return s.MercBrain;
    }

    private static float TrapsWanted(BotScene s)
    {
        float sum = 0f;
        foreach (SObjectiveTrigger t in s.World.Level.AllActors<SObjectiveTrigger>()) sum += s.MercBrain.TrapsWanted(t);
        return sum;
    }

    private static float Share(Func<int, bool> of) => Enumerable.Range(0, 100).Count(of) / 100f;

    /// <summary>How far the merc is from a spy who stands and takes it, after some seconds of the fight.</summary>
    private static float RangeAfter(BotScene s, float near, float far, float seconds)
    {
        float sum = 0f;
        int n = 0;
        for (int pick = 1; pick <= 3; pick++)
        {
            if (!s.Pair(near, far, pick)) continue;
            s.Seen();
            s.Release(s.Merc);
            s.Step(seconds, () => s.Spy.Pawn!.Health = 100);
            s.Merc.Held = true;
            sum += (s.Merc.Pawn!.Location - s.Spy.Pawn!.Location).Size();
            n++;
        }

        Assert.True(n > 0);
        return sum / n;
    }

    private static float BurstsAtAVanishedSpy(BotScene s)
    {
        Assert.True(s.Pair(500f, 900f, 4));
        s.Seen();
        s.Release(s.Merc);
        Assert.True(s.Until(() =>
        {
            s.Spy.Pawn!.Health = 100;
            return s.MercBrain.Bursts > 0;
        }, 4f));
        s.Spy.Pawn!.SetLocation(s.Spy.Pawn.Location + new FVector(0f, 0f, 20000f));
        s.Step(0.1f);
        int before = s.MercBrain.Bursts;
        float runs = s.MercBrain.VanishRuns + s.MercBrain.WildRuns + s.MercBrain.LateStops;
        s.Step(2.5f);
        return s.MercBrain.Bursts - before + runs;
    }
}
