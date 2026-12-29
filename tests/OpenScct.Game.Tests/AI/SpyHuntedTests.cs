using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>A spy a merc is after: he goes on getting away once the merc's line is broken, and runs out of a frag's blast.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class SpyHuntedTests
{
    [Fact]
    public void AHitSpyKeepsAwayAfterTheLineIsBroken()
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { GadgetUse = 0f, MeleeUse = 0f }, seed: 3);
        Assert.True(s.Pair(700f, 1200f, 3), "No place for the two.");
        s.Step(1.6f);
        s.Release(s.Spy);
        s.Step(0.5f);
        SBasePawn spy = s.Spy.Pawn!;
        spy.Health -= 25;
        s.Step(0.4f);
        float still = 0f, longest = 0f;
        s.Step(4f, () =>
        {
            int goal = ((SpyAi)s.Spy.Brain!).Goal;
            Assert.True(goal is not (SpyAi.GHack or SpyAi.GObjective or SpyAi.GErrand), $"Back to {SpyAi.GoalName(goal)} while hunted.");
            bool seen = s.World.LineOpen(AiSight.Eye(s.Merc.Pawn!), AiSight.BodyCenter(spy));
            still = seen && NavFollower.Horizontal(spy.Velocity) < 60f ? still + (1f / Sim.Hz) : 0f;
            longest = Math.Max(longest, still);
        });
        Assert.True(longest < 1f, $"He stood {longest:F1} s in the merc's line.");
    }

    [Fact]
    public void ASpyRunsFromAMercWhoNoticedHimFromBehind()
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { GadgetUse = 0f, MeleeUse = 0f }, seed: 7);
        Assert.True(s.Pair(700f, 1200f, 7), "No place for the two.");
        SBasePawn spy = s.Spy.Pawn!;
        // His back to the merc, who stands still and makes no sound.
        Assert.True(s.Put(s.Spy, spy.Location - new FVector(0f, 0f, spy.CollisionHeight), NavFollower.YawTo(s.Merc.Pawn!.Location, spy.Location)));
        s.Step(0.3f);
        Assert.False(((SpyAi)s.Spy.Brain!).Hunted);
        s.Release(s.Spy);
        Assert.True(s.Until(() =>
        {
            s.Seen();
            return ((SpyAi)s.Spy.Brain!).Hunted && NavFollower.Horizontal(spy.Velocity) > 200f;
        }, 2f), "He did not run.");
    }

    [Fact]
    public void ASpyRunsOutOfTheBlastOfAFrag()
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { GadgetUse = 0f, MeleeUse = 0f }, seed: 5);
        Assert.True(s.Pair(900f, 1300f, 5, facing: false), "No place for the two.");
        s.Step(1.6f);
        SBasePawn spy = s.Spy.Pawn!;
        FVector to = (s.Merc.Pawn!.Location - spy.Location).SafeNormal();
        SProjFrag? frag = s.World.Level.SpawnActor(new SProjFrag(), spy.Location + (to * 200f), default);
        Assert.NotNull(frag);
        s.Release(s.Spy);
        s.Step(0.6f);
        // Nobody looks at him and nothing has hurt him: only the frag can be what he runs from.
        Assert.Equal(SpyAi.GEvade, ((SpyAi)s.Spy.Brain!).Goal);
        s.Step(2.4f);
        Assert.True(spy.Health > 50, $"Health {spy.Health} after the frag.");
    }
}
