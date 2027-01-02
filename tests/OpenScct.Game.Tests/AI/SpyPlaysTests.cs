using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>The camouflage suit, plays two spies make together, and how much a spy risks.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class SpyPlaysTests
{
    // Not told where the mercs are: one who is keeps away from them and has other plays.
    private static readonly AiDifficulty Plain = AiDifficulty.For(AiSkill.Expert) with { GadgetUse = 0f, MeleeUse = 0f, MercIntel = 0f };

    private static string Log(AiController bot) => string.Join("\n", bot.Events.Since(0).Select(e => $"{e.Time:0.0} {e.Text}"));

    private static void Sees(BotScene s, AiController spy) =>
        spy.Memory.Observe(s.Merc.Pawn!, new AiSighting(true, 1f, 1f, 1f, true), s.Now, 1f, spy.Difficulty);

    private static void TerminalsOnly(BotScene s)
    {
        foreach (SObjectiveTrigger t in s.World.Level.DynamicActors<SObjectiveTrigger>())
            if (t is not SComputerObjectiveTrigger) t.bActive = false;
        // The fixture's terminal is wider than its use spot (AiMatchTests).
        foreach (SComputerObjectiveTrigger t in s.World.Terminals) t.SetCollision(t.bCollideActors, t.bBlockActors, false);
    }

    /// <summary>Puts <paramref name="spy"/> on the standing floor nearest to <paramref name="range"/> from <paramref name="at"/>.</summary>
    private static void PutNear(BotScene s, AiController spy, FVector at, float range)
    {
        NavGraph g = s.World.SpyNav;
        var nodes = new List<int>();
        g.NodesNear(at, range + 300f, nodes);
        foreach (int n in nodes.OrderBy(n => MathF.Abs((g.Node(n).Floor - at).Size() - range)))
            if (g.Node(n).Standing && MathF.Abs(g.Node(n).Floor.Z - at.Z) < 150f && s.Put(spy, g.Node(n).Floor, 0)) return;
        Assert.Fail("no floor there");
    }

    /// <summary>In the light, a merc a few steps off who looks past him: the spy lets him go by in the suit, and then goes on.</summary>
    [Fact]
    public void ASpyInTheLightLetsAMercPassInTheSuit()
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { MeleeUse = 0f, MercIntel = 0f }, spyGear: new BotGear(true, "", []));
        Assert.True(s.Pair(450f, 750f, 2));
        var past = new FRotator(0, (s.Merc.Pawn!.Rotation.Yaw + 20000) & 0xFFFF, 0);
        s.Release(s.Spy);
        var brain = (SpyAi)s.Spy.Brain!;
        Assert.True(s.Until(() =>
        {
            s.Merc.Pawn.Rotation = past;
            s.Merc.Controller.SetViewRotation(past);
            Sees(s, s.Spy);
            return brain.Cloaked;
        }, 6f), $"no suit: {s.Spy.Status}\n{Log(s.Spy)}");
        FVector at = s.Spy.Pawn!.Location;
        Assert.True(s.Until(() => (s.Spy.Pawn!.Location - at).Size() > 300f, 25f), $"he stays there: {s.Spy.Status}\n{Log(s.Spy)}");
    }

    /// <summary>The same merc with the cloak switched off by the host: the bot never presses the key.</summary>
    [Fact]
    public void ABotDoesNotTryASwitchedOffSuit()
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { MeleeUse = 0f, MercIntel = 0f }, spyGear: new BotGear(true, "", []));
        Assert.True(s.Pair(450f, 750f, 2));
        s.Spy.Controller.HostRules!.CloakDisabled = true;
        var past = new FRotator(0, (s.Merc.Pawn!.Rotation.Yaw + 20000) & 0xFFFF, 0);
        s.Release(s.Spy);
        s.Step(6f, () =>
        {
            s.Merc.Pawn.Rotation = past;
            s.Merc.Controller.SetViewRotation(past);
            Sees(s, s.Spy);
            Assert.Equal(0, s.Spy.Controller.bCloak);
        });
        Assert.Equal(0, ((SpyAi)s.Spy.Brain!).Cloaks);
    }

    [Fact]
    public void AMercWhoLooksAtHimIsNoReasonForTheSuit()
    {
        using BotScene s = BotScene.Start(difficulty: Plain);
        Assert.True(s.Pair(450f, 750f, 2));
        s.Release(s.Spy);
        s.Step(0.7f, () =>
        {
            Sees(s, s.Spy);
            Assert.False(((SpyAi)s.Spy.Brain!).Cloaked);
        });
    }

    /// <summary>Two spies on their way to two terminals: the first one there waits, so both alarms go off at once.</summary>
    [Fact]
    public void TwoSpiesStartTheirHacksTogether()
    {
        using BotScene s = BotScene.Start(spies: 2, difficulty: Plain);
        TerminalsOnly(s);
        SComputerObjectiveTrigger[] all = [.. s.World.Terminals];
        s.Merc.Pawn!.Rotation = default;
        SComputerObjectiveTrigger a = all[0], b = all.OrderByDescending(t => (t.Location - all[0].Location).SizeSquared()).First();
        foreach (SComputerObjectiveTrigger t in all) t.bActive = ReferenceEquals(t, a) || ReferenceEquals(t, b);
        PutNear(s, s.Spies[0], a.Location, 250f);
        PutNear(s, s.Spies[1], b.Location, 900f);
        // Their choices and the walks they measured from where they spawned are void.
        s.Step(AiK.FieldFreshSeconds + 0.5f);
        foreach (AiController spy in s.Spies) spy.Brain!.Reset();
        s.Release([.. s.Spies]);
        float first = -1f, second = -1f;
        s.Until(() =>
        {
            if (first < 0f && (a.bTriggering || b.bTriggering)) first = s.Now;
            if (second < 0f && a.bTriggering && b.bTriggering) second = s.Now;
            return second >= 0f;
        }, 40f);
        Assert.True(second >= 0f, $"never both: {string.Join(" ", all.Select(t => $"{t.Location} {t.bActive}"))} {((SpyAi)s.Spies[0].Brain!).Target?.Location} {((SpyAi)s.Spies[1].Brain!).Target?.Location} {s.Spies[0].Status} | {s.Spies[1].Status}\n{Log(s.Spies[0])}\n--\n{Log(s.Spies[1])}");
        Assert.InRange(second - first, 0f, 2f);
    }

    /// <summary>A guard stands at a terminal: the other spy draws him, or is asked to, and the first one does not wait for ever.</summary>
    [Fact]
    public void AGuardIsDrawnOffByTheOtherSpy()
    {
        using BotScene s = BotScene.Start(spies: 2, difficulty: Plain);
        TerminalsOnly(s);
        SComputerObjectiveTrigger goal = s.World.Terminals.First();
        foreach (SComputerObjectiveTrigger t in s.World.Terminals) t.bActive = ReferenceEquals(t, goal);
        PutNear(s, s.Merc, goal.Location, 200f);
        PutNear(s, s.Spies[0], goal.Location, 1100f);
        PutNear(s, s.Spies[1], goal.Location, 1500f);
        AiSpyPlays plays = s.World.Teams[0].Plays;
        s.Release([.. s.Spies]);
        Assert.True(s.Until(() =>
        {
            foreach (AiController spy in s.Spies) Sees(s, spy);
            return plays.Diversions > 0;
        }, 12f), $"nobody asked: {s.Spies[0].Status} | {s.Spies[1].Status}");
        Assert.True(s.Until(() => plays.Objective is null, SpyPlayK.DiversionSeconds + 1f), "the play never ends");
    }

    [Fact]
    public void ADiversionEndsWithItsHelper()
    {
        using BotScene s = BotScene.Start(spies: 2, difficulty: Plain);
        var plays = new AiSpyPlays();
        SComputerObjectiveTrigger goal = s.World.Terminals.First();
        Pawn lead = s.Spies[0].Pawn!;
        AiController helper = s.Spies[1];
        helper.Held = false;
        Assert.True(plays.Begin(helper, lead, goal, goal.Location, s.Now));
        Assert.True(plays.MustHold(lead, goal, s.Now + 1f));
        Assert.True(plays.IsHelper(helper, s.Now + 1f));
        plays.Draw(helper);
        Assert.False(plays.MustHold(lead, goal, s.Now + 1f));
        Assert.False(plays.Begin(helper, lead, goal, goal.Location, s.Now + 1f));
        plays.GiveUp(helper);
        Assert.True(plays.Begin(helper, lead, goal, goal.Location, s.Now + 1f));
        // The one who waits does not wait longer than this for anyone.
        Assert.False(plays.MustHold(lead, goal, s.Now + 1f + SpyPlayK.HoldSeconds + SpyPlayK.HoldSkillSeconds));
        helper.Pawn!.Health = 0;
        Assert.False(plays.MustHold(lead, goal, s.Now + 1.1f));
        Assert.Null(plays.Objective);
    }

    [Fact]
    public void AMateHearsAboutAMercWhoIsDown()
    {
        using BotScene s = BotScene.Start(spies: 2, difficulty: Plain);
        AiSpyPlays plays = s.World.Teams[0].Plays;
        Pawn merc = s.Merc.Pawn!;
        plays.NoteDown(merc, s.Spies[0], s.Now, s.Now + 4f);
        Assert.Equal(4f, plays.DownFor(merc, s.Spies[0], s.Now), 3);
        Assert.Equal(0f, plays.DownFor(merc, s.Spies[1], s.Now + 0.1f));
        Assert.True(plays.DownFor(merc, s.Spies[1], s.Now + 1f) > 2.9f);
        Assert.Equal(0f, plays.DownFor(merc, s.Spies[1], s.Now + 4f));
    }

    [Fact]
    public void OnlyADeathMakesHimTryAnotherObjectiveFirst()
    {
        using BotScene s = BotScene.Start(difficulty: Plain);
        TerminalsOnly(s);
        var brain = (SpyAi)s.Spy.Brain!;
        s.Release(s.Spy);
        Assert.True(s.Until(() => brain.Target is not null, 5f));
        // As after a team goal: he lives on.
        brain.Reset();
        Assert.Null(brain.LastLifeTarget);
        Assert.True(s.Until(() => brain.Target is not null, 5f));
        Actor target = brain.Target!;
        s.Spy.Pawn!.Health = 0;
        brain.Reset();
        Assert.Same(target, brain.LastLifeTarget);
        // The second reset of the same death, for the new pawn, keeps it.
        brain.Reset();
        Assert.Same(target, brain.LastLifeTarget);
    }

    [Fact]
    public void TheClockAndTheLivesDecideWhatHeRisks()
    {
        float late = SpyAi.NerveOf(1f, false, 3, 50f, 1f), even = SpyAi.NerveOf(0f, false, 3, 300f, 1f), ahead = SpyAi.NerveOf(-0.6f, false, 3, 300f, 1f);
        Assert.True(late > even && even > ahead);
        Assert.True(SpyAi.NerveOf(0f, false, 1, 300f, 1f) < even);
        // No reason to save a life the clock takes anyway.
        Assert.Equal(late, SpyAi.NerveOf(1f, false, 1, 50f, 1f));
        // A match without a limit of lives counts 0.
        Assert.Equal(even, SpyAi.NerveOf(0f, false, 0, 300f, 1f));
        // A weak player reads it less.
        Assert.True(SpyAi.NerveOf(1f, false, 3, 50f, 0f) < late);
    }
}
