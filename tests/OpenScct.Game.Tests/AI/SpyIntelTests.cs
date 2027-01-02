using System.Linq;
using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What spy bots are told of the mercs (docs/AI.md, "What the spies are told").</summary>
[Collection(AiMatchCollection.Name)]
public sealed class SpyIntelTests
{
    private static AiDifficulty With(float intel) => AiDifficulty.For(AiSkill.Expert) with { MercIntel = intel, GadgetUse = 0f, MeleeUse = 0f };

    [Fact]
    public void AnExpertSpyKnowsWhereAMercHeCannotSeeIsAndLooks()
    {
        using BotScene s = BotScene.Start(difficulty: With(1f));
        s.Release(s.Spy);
        Assert.True(s.Until(() => s.Spy.Memory.Find(s.Merc.Pawn!) is { Visible: false, Source: AiContactSource.Told }, 5f), "he is told nothing");
        var look = new FRotator(0, 20000, 0);
        s.Step(0.5f, () =>
        {
            s.Merc.Pawn!.Rotation = look;
            s.Merc.Controller.SetViewRotation(look);
        });
        AiContact told = s.Spy.Memory.Find(s.Merc.Pawn!)!;
        Assert.InRange((told.Position - s.Merc.Pawn!.Location).Size(), 0f, 5f);
        Assert.InRange(NavFollower.YawError(told.Pose!.Value.Rotation.Yaw & 0xFFFF, 20000), 0, 200);
    }

    [Fact]
    public void ARoughReportIsSomeWayOffAndComesNowAndThen()
    {
        using BotScene s = BotScene.Start(difficulty: With(0.5f));
        s.Release(s.Spy);
        Assert.True(s.Until(() => s.Spy.Memory.Find(s.Merc.Pawn!) is { Visible: false, Source: AiContactSource.Told }, 5f), "he is told nothing");
        float first = s.Spy.Memory.Find(s.Merc.Pawn!)!.Time;
        float off = NavFollower.Horizontal(s.Spy.Memory.Find(s.Merc.Pawn!)!.Position - s.Merc.Pawn!.Location);
        Assert.InRange(off, 0.01f, 1.5f * MercWaysK.ReportBlur);
        Assert.True(s.Until(() => s.Spy.Memory.Find(s.Merc.Pawn)!.Time > first, 5f), "no second report");
        Assert.InRange(s.Spy.Memory.Find(s.Merc.Pawn)!.Time - first, MercWaysK.ReportSeconds - 0.01f, MercWaysK.ReportSeconds + 0.5f);
    }

    [Fact]
    public void WithoutIntelHeIsToldNothing()
    {
        using BotScene s = BotScene.Start(difficulty: With(0f));
        s.Release(s.Spy);
        s.Step(3f);
        Assert.DoesNotContain(s.Spy.Memory.Contacts, c => c.Source == AiContactSource.Told);
    }

    [Fact]
    public void OnlyHardAndExpertSpiesAreTold()
    {
        float[] told = new[] { AiSkill.Easy, AiSkill.Normal, AiSkill.Hard, AiSkill.Expert }.Select(k => AiDifficulty.For(k).MercIntel).ToArray();
        Assert.Equal(0f, told[0]);
        Assert.Equal(0f, told[1]);
        Assert.InRange(told[2], 0.01f, 0.99f);
        Assert.Equal(1f, told[3]);
    }

    /// <summary>The same place costs more in front of a merc than behind him.</summary>
    [Fact]
    public void TheWayInFrontOfAMercCostsMoreThanBehindHim()
    {
        using BotScene s = BotScene.Start(difficulty: With(1f));
        var brain = (SpyAi)s.Spy.Brain!;
        Assert.True(s.Pair(500f, 1200f, 1));
        s.Release(s.Spy);
        s.Step(0.1f);
        s.Spy.Held = true;
        FVector spy = s.Spy.Pawn!.Location;
        int node = s.World.SpyNav.NearestNode(NavFollower.Feet(s.Spy.Pawn));
        Assert.True(node >= 0);
        float Cost(bool facing)
        {
            int yaw = NavFollower.YawTo(s.Merc.Pawn!.Location, spy) + (facing ? 0 : 32768);
            s.Merc.Pawn.Rotation = new FRotator(0, yaw & 0xFFFF, 0);
            return brain.TripCostAt(node, s.Now);
        }

        float front = Cost(true), back = Cost(false);
        Assert.True(front > back + 5f, $"front {front}, back {back}");
    }
}
