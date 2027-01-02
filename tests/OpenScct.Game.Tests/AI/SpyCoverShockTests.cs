using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>A spy with a merc in his sights shocks him when the other spy goes for an objective or is shot at.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class SpyCoverShockTests
{
    private static readonly AiSighting Sure = new(true, 1f, 1f, 1f, true);

    /// <summary>The first spy behind a merc in the dark, the second one held somewhere else.</summary>
    private static BotScene Stalk(AiDifficulty difficulty)
    {
        BotScene s = BotScene.Start(spies: 2, difficulty: difficulty);
        foreach (SObjectiveTrigger t in s.World.Level.DynamicActors<SObjectiveTrigger>())
            if (t is not SComputerObjectiveTrigger) t.bActive = false;
        // The fixture's terminal is wider than its use spot (AiMatchTests).
        foreach (SComputerObjectiveTrigger t in s.World.Terminals) t.SetCollision(t.bCollideActors, t.bBlockActors, false);
        s.World.Light = new AiLightField([], new Dictionary<int, AiRgb> { [0] = new(0.03f, 0.03f, 0.03f) }, _ => 0);
        return s;
    }

    private static void Watch(BotScene s) => s.Spy.Memory.Observe(s.Merc.Pawn!, Sure, s.Now, 1f, s.Spy.Difficulty);

    /// <summary>Puts <paramref name="spy"/> on open floor the merc looks at.</summary>
    private static bool PutBefore(BotScene s, AiController spy)
    {
        SBasePawn merc = s.Merc.Pawn!;
        NavGraph graph = s.World.SpyNav;
        var nodes = new List<int>();
        graph.NodesNear(NavFollower.Feet(merc), 900f, nodes);
        return nodes.Exists(n =>
        {
            FVector to = graph.Node(n).Floor + new FVector(0f, 0f, 89f) - merc.Location;
            return to.Size() > 200f && (to.SafeNormal() | merc.Rotation.Vector()) > 0.95f && graph.Node(n).Standing &&
                s.World.LineOpen(AiSight.Eye(merc), merc.Location + to) && s.Put(spy, graph.Node(n).Floor, 0);
        });
    }

    [Fact]
    public void AMercIsHeldUpWhileTheOtherSpyHacks()
    {
        using BotScene s = Stalk(AiDifficulty.For(AiSkill.Expert) with { GadgetUse = 0f, MeleeUse = 0f, MercIntel = 0f });
        AiController hacker = s.Spies[1];
        hacker.Brain!.Reset();
        s.Release(hacker);
        Assert.True(s.Until(() => s.World.Terminals.Any(t => t.bTriggering), 60f), $"no hack: {hacker.Status}");
        // Nothing for the first spy to do himself.
        foreach (SComputerObjectiveTrigger t in s.World.Terminals) t.bActive = t.bTriggering;
        Assert.True(s.Pair(600f, 1100f, 3, facing: false), "no open line on the map");
        var brain = (SpyAi)s.Spy.Brain!;
        brain.Reset();
        s.Release(s.Spy, hacker);
        Assert.True(s.Until(() =>
        {
            Watch(s);
            return s.Merc.Pawn!.bStickyShocking;
        }, 5f), $"not shocked: {s.Spy.Status} | {hacker.Status}");
        Assert.Equal(1, brain.ShocksForMate);
    }

    [Fact]
    public void AMercWhoShootsTheOtherSpyIsShocked()
    {
        using BotScene s = Stalk(AiDifficulty.For(AiSkill.Expert) with { GadgetUse = 0f, MeleeUse = 0f, MercIntel = 0f });
        foreach (SComputerObjectiveTrigger t in s.World.Terminals) t.bActive = false;
        bool staged = false;
        for (int pick = 1; pick <= 12 && !staged; pick++) staged = s.Pair(500f, 900f, pick, facing: false) && PutBefore(s, s.Spies[1]);
        Assert.True(staged, "no room before the merc");
        var brain = (SpyAi)s.Spy.Brain!;
        brain.Reset();
        s.Release(s.Spy);
        s.Step(1.5f, () => Watch(s));
        Assert.Equal(0, brain.ShocksForMate);
        s.Spies[1].Pawn!.Health -= 20;
        Assert.True(s.Until(() =>
        {
            Watch(s);
            return brain.ShocksForMate > 0;
        }, 1.5f), $"left alone: {s.Spy.Status}");
    }
}
