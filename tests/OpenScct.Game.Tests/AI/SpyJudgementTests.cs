using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What a spy bot does with a chance or a threat: he decides once, and changes his mind for a reason.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class SpyJudgementTests
{
    private static string Log(AiController bot) => string.Join("\n", bot.Events.Since(0).Select(e => $"{e.Time:0.0} {e.Text}"));

    private static AiSighting Sure => new(true, 1f, 1f, 1f, true);

    private static void SpySees(BotScene s, AiController merc) => s.Spy.Memory.Observe(merc.Pawn!, Sure, s.Now, 1f, s.Spy.Difficulty);

    /// <summary>The spy at a terminal with his hack under way, the merc far off.</summary>
    private static SComputerObjectiveTrigger StartHack(BotScene s, SpyAi brain)
    {
        foreach (SObjectiveTrigger t in s.World.Level.DynamicActors<SObjectiveTrigger>())
            if (t is not SComputerObjectiveTrigger) t.bActive = false;
        // The fixture's terminal is wider than its use spot (AiMatchTests).
        foreach (SComputerObjectiveTrigger t in s.World.Terminals) t.SetCollision(t.bCollideActors, t.bBlockActors, false);
        // The merc keeps his back to the spy, on the way and at the terminal.
        Assert.True(s.Pair(1300f, 3000f, 1, facing: false));
        s.Release(s.Spy);
        Assert.True(s.Until(() =>
        {
            Turn(s);
            return brain.Goal == SpyAi.GHack && brain.Target is { bTriggering: true };
        }, 90f), $"no hack: {s.Spy.Status}\n{Log(s.Spy)}");
        s.Step(0.5f, () => Turn(s));
        return brain.Target!;
    }

    private static void Turn(BotScene s)
    {
        var away = new FRotator(0, NavFollower.YawTo(s.Spy.Pawn!.Location, s.Merc.Pawn!.Location) & 0xFFFF, 0);
        s.Merc.Pawn.Rotation = away;
        s.Merc.Controller.SetViewRotation(away);
    }

    /// <summary>Puts the merc on a floor node with a line to the spy, facing him, <paramref name="near"/> to <paramref name="far"/> away.</summary>
    private static void MercAt(BotScene s, float near, float far)
    {
        NavGraph graph = s.World.MercNav;
        FVector spy = s.Spy.Pawn!.Location;
        var nodes = new List<int>();
        graph.NodesNear(spy, far, nodes);
        foreach (int n in nodes)
        {
            FVector floor = graph.Node(n).Floor;
            if (!graph.Node(n).Standing || (floor - spy).Size() < near || MathF.Abs(floor.Z - NavFollower.Feet(s.Spy.Pawn).Z) > 30f ||
                !s.World.LineOpen(floor + new FVector(0f, 0f, 150f), spy)) continue;
            if (s.Put(s.Merc, floor, NavFollower.YawTo(floor, spy))) return;
        }

        Assert.Fail("no place for the merc");
    }

    [Fact]
    public void AHackIsLeftWhenAMercComesUpWithMostOfItToGo()
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { GadgetUse = 0f, MeleeUse = 0f });
        var brain = (SpyAi)s.Spy.Brain!;
        SComputerObjectiveTrigger terminal = StartHack(s, brain);
        MercAt(s, 350f, 900f);
        Assert.True(s.Until(() =>
        {
            SpySees(s, s.Merc);
            return !terminal.bTriggering;
        }, 2.5f), $"he hacks on in front of the merc: {s.Spy.Status}");
    }

    [Fact]
    public void AHackWithASecondToGoIsFinishedUnderFire()
    {
        using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { GadgetUse = 0f, MeleeUse = 0f });
        var brain = (SpyAi)s.Spy.Brain!;
        SComputerObjectiveTrigger terminal = StartHack(s, brain);
        Assert.True(s.Until(() => terminal.CaptureTime - terminal.DeltaCaptureTime < 1.1f, 20f), $"{terminal.CaptureTime} {terminal.SkinState}\n{Log(s.Spy)}");
        s.Spy.Pawn!.Health -= 10;
        s.Step(1.5f);
        Assert.True(s.World.IsTaken(terminal), $"left a second before the end: {s.Spy.Status}");
    }

    /// <summary>A merc's back at some distance: once he goes for it he goes all the way, whatever the seed.</summary>
    [Fact]
    public void AStalkIsNotGivenUpWithoutAReason()
    {
        int stalks = 0;
        for (ulong seed = 1; seed <= 8; seed++)
        {
            using BotScene s = BotScene.Start(seed: seed, difficulty: AiDifficulty.For(AiSkill.Hard) with { GadgetUse = 0f, MeleeUse = 0.5f });
            Assert.True(s.Pair(900f, 1350f, 2, facing: false));
            var brain = (SpyAi)s.Spy.Brain!;
            s.Release(s.Spy);
            if (!s.Until(() =>
                {
                    SpySees(s, s.Merc);
                    return brain.Goal == SpyAi.GGrab;
                }, 4f)) continue;
            stalks++;
            s.Until(() => brain.Goal != SpyAi.GGrab || brain.GrabPresses > 0, 14f);
            Assert.True(brain.GrabPresses > 0, $"seed {seed}: the stalk ended for nothing: {s.Spy.Status}");
        }

        Assert.True(stalks > 0, "nobody went for him");
    }

    /// <summary>A merc below a platform, looking away: the drop is walked to and done.</summary>
    [Fact]
    public void ADropOntoAMercIsCarriedOut()
    {
        var collision = Floor();
        collision.AddBox(V(-300, -300, 0), V(300, 0, 300));
        var rig = Rig(collision, null, V(0, -230, 300));
        AiWorld world = World(rig, V(-500, -500, -100), V(500, 500, 600));
        var merc = rig.AddMate(PawnTeam.Merc, V(0, 70, 0), 16384);
        rig.Controller.Player = new AiViewport();
        rig.Level.Info.LocalPlayerController = null;
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Expert) with { GadgetUse = 0f, DecisionNoise = 0f, MeleeUse = 2f }, 0);
        var brain = Assert.IsType<SpyAi>(bot.Brain ?? Ticked(bot, world));
        for (int i = 0; i < 8 * Sim.Hz && brain.DropTries == 0; i++)
        {
            bot.Memory.Observe(merc.Pawn, Sure, world.Now, 1f, bot.Difficulty);
            world.BeginTick();
            bot.Tick();
            rig.World.Step();
        }

        Assert.True(brain.DropTries > 0, bot.Status);
    }

    private static AiBrain? Ticked(AiController bot, AiWorld world)
    {
        world.BeginTick();
        bot.Tick();
        return bot.Brain;
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ASpyWhoIsHitDoesNotStopForACamera(bool hit, bool draws)
    {
        var rig = Rig(Floor(), null, V(0, -500, 0));
        AiWorld world = World(rig, V(-640, -640, -100), V(640, 640, 400));
        SDisk disk = rig.Level.SpawnActor(new SDisk { bStatic = false, bNoDelete = false }, V(0, 400, 20), default)!;
        disk.PickupInteraction ??= rig.Level.SpawnActor(new SPickupInteraction { bStatic = false, bNoDelete = false }, disk.Location, default, disk);
        disk.Reset();
        var cam = rig.Level.SpawnActor(new SCamera { bStatic = false, bNoDelete = false, bAutoWallSupport = false }, V(0, 100, 220), new FRotator(-4000, -16384, 0))!;
        cam.GotoState(new Name("s_Patrol"));
        cam.VisibilityConeAngle = 90;
        cam.VisibilityMaxDistance = 800;
        var pistol = rig.Level.SpawnActor(new SStickyShocker(), rig.Pawn.Location, default)!;
        pistol.Instigator = rig.Pawn;
        pistol.SetOwner(rig.Pawn);
        pistol.GiveTo(rig.Pawn);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal) with { DecisionNoise = 0f, GadgetUse = 0f }, 0);
        bool stopped = false;
        for (int i = 0; i < 2 * Sim.Hz; i++)
        {
            if (hit && i % 20 == 5) rig.Pawn.Health -= 2;
            world.BeginTick();
            bot.Tick();
            stopped |= i > 5 && ((SpyAi)bot.Brain!).Security.Engaging;
            rig.World.Step();
        }

        Assert.Equal(draws, stopped);
    }

    [Theory]
    [InlineData(0.02f, false)]
    [InlineData(1f, true)]
    public void AFlashIsForAMercWhoHasNoticedHim(float light, bool thrown)
    {
        int flashes = 0;
        for (ulong seed = 1; seed <= 4; seed++)
        {
            using BotScene s = BotScene.Start(seed: seed, difficulty: AiDifficulty.For(AiSkill.Expert) with { MeleeUse = 0f },
                spyGear: new BotGear(true, "", ["SBase.SGadFlashBang"]));
            s.World.Light = new AiLightField([], new Dictionary<int, AiRgb> { [0] = new(light, light, light) }, _ => 0);
            Assert.True(s.Pair(1150f, 1500f, 3));
            s.Release(s.Spy);
            s.Step(2f, () => SpySees(s, s.Merc));
            flashes += s.Spy.Gadgets.Flashes;
        }

        Assert.Equal(thrown, flashes > 0);
    }

    /// <summary>A merc stands at the disk he is after: he takes the other one.</summary>
    [Fact]
    public void AGuardedDiskIsLeftForTheOther()
    {
        var rig = Rig(Floor(), null, V(0, -500, 0));
        AiWorld world = World(rig, V(-900, -900, -100), V(900, 900, 300));
        SDisk near = Disk(rig, V(600, 100, 20)), other = Disk(rig, V(-700, 200, 20));
        var guard = rig.Level.SpawnActor(new SPAWNDEFENSE { Health = 100 }, V(600, 300, 89), new FRotator(0, 16384, 0))!;
        var bot = new AiController(world, rig.Controller,
            AiDifficulty.For(AiSkill.Expert) with { DecisionNoise = 0f, GadgetUse = 0f, MeleeUse = 0f, MercIntel = 0f }, 0);
        var brain = Assert.IsType<SpyAi>(Ticked(bot, world));
        Assert.Same(near, brain.OtherObjectiveTarget);
        for (int i = 0; i < 4 * Sim.Hz && !ReferenceEquals(brain.OtherObjectiveTarget, other); i++)
        {
            bot.Memory.Observe(guard, Sure, world.Now, 1f, bot.Difficulty);
            world.BeginTick();
            bot.Tick();
            rig.World.Step();
        }

        Assert.Same(other, brain.OtherObjectiveTarget);
    }

    /// <summary>With merc intel he knows of the guard before he has seen him, and goes for the other one from the start.</summary>
    [Fact]
    public void AGuardHeIsToldOfSendsHimToTheOtherDisk()
    {
        var rig = Rig(Floor(), null, V(0, -500, 0));
        AiWorld world = World(rig, V(-900, -900, -100), V(900, 900, 300));
        Disk(rig, V(600, 100, 20));
        SDisk other = Disk(rig, V(-700, 200, 20));
        var guard = rig.Level.SpawnActor(new SPAWNDEFENSE { Health = 100 }, V(600, 300, 89), new FRotator(0, 16384, 0))!;
        var bot = new AiController(world, rig.Controller,
            AiDifficulty.For(AiSkill.Expert) with { DecisionNoise = 0f, GadgetUse = 0f, MeleeUse = 0f, MercIntel = 1f }, 0);
        var brain = Assert.IsType<SpyAi>(Ticked(bot, world));
        Assert.Same(other, brain.OtherObjectiveTarget);
        Assert.False(bot.Memory.Find(guard) is { Confirmed: true });
    }

    private static SDisk Disk(PawnRig rig, FVector at)
    {
        SDisk disk = rig.Level.SpawnActor(new SDisk { bStatic = false, bNoDelete = false }, at, default)!;
        disk.PickupInteraction ??= rig.Level.SpawnActor(new SPickupInteraction { bStatic = false, bNoDelete = false }, at, default, disk);
        disk.Reset();
        return disk;
    }
}
