using System;
using OpenScct.Physics.Collision;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Game.Movement;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Bots at the original PS2 objectives: modems on walls, a vial carried into a volume, and the mercs' answers.</summary>
public sealed class Ps2BotTests
{
    private static readonly AiDifficulty Calm = AiDifficulty.For(AiSkill.Hard) with { DecisionNoise = 0f, GadgetUse = 0f };

    private static SComputerObjectiveTrigger Console(PawnRig rig, FVector at) => rig.Level.SpawnActor(new SComputerObjectiveTrigger
    {
        bStatic = false, bNoDelete = false, bPS2Objective = true, StaticMesh = AssetRef.None, UseRelativeLocation = default,
    }, at, new FRotator(0, 49152, 0))!;

    private static SBombTargetObjectiveTrigger Target(PawnRig rig, FVector console, int seconds = 30)
    {
        var target = rig.Level.SpawnActor(new SBombTargetObjectiveTrigger
        {
            bStatic = false, bNoDelete = false, bPS2Objective = true, Ps2Computer = Console(rig, console), CaptureTime = seconds,
            CollisionRadius = 200f, CollisionHeight = 200f,
        }, console, default)!;
        var objective = new SObjective { bStatic = false, bNoDelete = false, ObjectiveName = "Sabotage" };
        objective.Triggers.Add(target);
        rig.Level.SpawnActor(objective, default, default);
        objective.Reset();
        return target;
    }

    private static Ps2Modem? ModemIn(PawnRig rig)
    {
        foreach (Ps2Modem modem in rig.Level.AllActors<Ps2Modem>())
            if (!modem.bDeleteMe) return modem;
        return null;
    }

    private static CollisionDataBuilder WallAt(float y)
    {
        CollisionDataBuilder level = Floor();
        level.AddBox(V(-500, y, 0), V(500, y + 20, 300));
        return level;
    }

    private static void Run(PawnRig rig, AiWorld world, AiController bot, float seconds, Func<bool> done)
    {
        for (int i = 0; i < seconds * Sim.Hz && !done(); i++)
        {
            world.BeginTick();
            bot.Tick();
            rig.World.Step();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void ASpyPutsAModemOnAWallByTheConsoleOnce(int otherGadgets)
    {
        PawnRig rig = Rig(WallAt(400), null, V(-300, -300, 0));
        CombatEquipment.Install(rig.Level);
        SBombTargetObjectiveTrigger target = Target(rig, V(100, 340, 60));
        AiWorld world = World(rig, V(-500, -500, -100), V(500, 420, 300));
        // The modem is the fifth gadget of a full kit, which no number key reaches.
        for (int i = 0; i < otherGadgets; i++) rig.Level.SpawnActor(new SGadSmokeGrenade(), rig.Pawn.Location, default)!.GiveTo(rig.Pawn);
        SGadBomb gadget = rig.Level.SpawnActor(new SGadBomb(), rig.Pawn.Location, default)!;
        gadget.GiveTo(rig.Pawn);
        gadget.Charge = 1;
        rig.Controller.Player = new AiViewport();
        var bot = new AiController(world, rig.Controller, Calm, 0);
        Run(rig, world, bot, 25f, () => target.bTriggering);
        Assert.True(target.bTriggering, $"{bot.Status}; {string.Join(" / ", bot.Events.Since(0))}; at {rig.Pawn.Location} view {rig.Controller.Rotation} why {gadget.WhyCantUse}");
        Assert.True(target.Ps2Contains(ModemIn(rig)!.Location));
        Assert.Equal(0, gadget.Charge);
        Run(rig, world, bot, 3f, () => false);
        Assert.Null(((SpyAi)bot.Brain!).OtherObjectiveTarget);
        Assert.Equal(1, ((SpyAi)bot.Brain!).ModemsPlaced);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMercShootsAModemOrTakesItOffTheWall(bool rifle)
    {
        PawnRig rig = Rig(WallAt(700), null, V(-200, 0, 0), PawnTeam.Merc);
        CombatEquipment.Install(rig.Level);
        SBombTargetObjectiveTrigger target = Target(rig, V(0, 600, 60), 40);
        AiWorld world = World(rig, V(-500, -300, -100), V(500, 720, 300));
        rig.Controller.IManager = rig.Level.SpawnActor(new SInteractionManager(), default, default, rig.Controller);
        if (rifle) rig.Level.SpawnActor(new SWeaponDefense(), rig.Pawn.Location, default)!.GiveTo(rig.Pawn);
        var bot = new AiController(world, rig.Controller, Calm, 0);
        Run(rig, world, bot, 0.5f, () => false);
        Ps2Modem modem = rig.Level.SpawnActor(new Ps2Modem { Target = target }, V(120, 699.5f, 110), new FRotator(0, 49152, 0))!;
        Assert.True(target.bTriggering);
        Run(rig, world, bot, 20f, () => modem.bDeleteMe);
        Assert.True(modem.bDeleteMe, $"{bot.Status} at {rig.Pawn.Location} {rig.Controller.GetStateName()}");
        Assert.False(target.bTriggering);
        Assert.NotEqual(true, target.Objective?.ObjectiveTaken);
    }

    private static (SFlag Flag, SFlagDropZone Zone, SObjective Objective) Vial(PawnRig rig, FVector console, FVector zoneAt)
    {
        SFlagDropZone zone = rig.Level.SpawnActor(new SFlagDropZone
        {
            bStatic = false, bNoDelete = false, bPS2Objective = true, StaticMesh = AssetRef.None, bHidden = true, CollisionRadius = 100f, CollisionHeight = 100f,
        }, zoneAt, default)!;
        var flag = new SFlag { bStatic = false, bNoDelete = false, bPS2Objective = true, Ps2Computer = Console(rig, console), ResetTime = 15 };
        flag.DropZone[0] = zone;
        rig.Level.SpawnActor(flag, console, default);
        var objective = new SObjective { bStatic = false, bNoDelete = false, ObjectiveName = "Extraction" };
        objective.Triggers.Add(flag);
        rig.Level.SpawnActor(objective, default, default);
        objective.Reset();
        return (flag, zone, objective);
    }

    [Fact]
    public void ACarrierWalksIntoTheDropVolumeAndNotBefore()
    {
        PawnRig rig = Rig(Floor(), null, V(0, -500, 0));
        AiWorld world = World(rig, V(-400, -700, -100), V(400, 700, 300));
        (SFlag flag, SFlagDropZone zone, SObjective objective) = Vial(rig, V(300, -600, 60), V(0, 500, 90));
        DiskCarryRules.PickupFlag(rig.Controller, flag);
        Assert.Same(flag, rig.Pawn.CarriedFlag);
        var bot = new AiController(world, rig.Controller, Calm, 0);
        float at = float.MaxValue;
        Run(rig, world, bot, 20f, () =>
        {
            at = NavFollower.Horizontal(rig.Pawn.Location - zone.Location);
            return objective.ObjectiveTaken;
        });
        Assert.True(objective.ObjectiveTaken, $"{bot.Status} at {rig.Pawn.Location}");
        Assert.InRange(at, 0f, zone.CollisionRadius + rig.Pawn.CollisionRadius + 10f);
        Assert.Null(rig.Pawn.CarriedFlag);
    }

    /// <summary>The vial is taken: one merc holds the zone and the other goes to cut the way there. Where the carrier really is changes nothing.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void OneMercHoldsTheZoneAndTheOtherCutsTheWay(int carrierSpot)
    {
        PawnRig rig = Rig(Floor(), null, V(0, 300, 0), PawnTeam.Merc);
        RigMate mate = rig.AddMate(PawnTeam.Merc, V(300, -200, 0), 0);
        AiWorld world = World(rig, V(-500, -1500, -100), V(500, 700, 300));
        (SFlag flag, _, _) = Vial(rig, V(0, -1300, 60), V(0, 500, 90));
        AiDifficulty deaf = Calm with { SightRange = 1f, HearingScale = 0f };
        AiController[] bots = [new(world, rig.Controller, deaf, 0), new(world, mate.Controller, deaf, 1)];
        var goals = new System.Collections.Generic.List<FVector>();
        Both(0.5f);
        RigMate spy = rig.AddMate(PawnTeam.Spy, carrierSpot == 0 ? V(-2500, -2500, 0) : V(2500, 2500, 0), 0);
        DiskCarryRules.PickupFlag(spy.Controller, flag);
        Both(6f);
        Assert.Equal(MercAi.GVial, bots[1].Brain!.Goal);
        Assert.NotEqual(MercAi.GVial, bots[0].Brain!.Goal);
        // First ahead of him on the straight way from the console to the zone, then back along it to the console.
        Assert.NotEmpty(goals);
        Assert.All(goals, goal => Assert.InRange(goal.X, -200f, 200f));
        Assert.InRange(goals[0].Y, -1100f, 550f);
        Assert.InRange(goals[^1].Y, -1400f, -1100f);

        void Both(float seconds)
        {
            for (int i = 0; i < seconds * Sim.Hz; i++)
            {
                world.BeginTick();
                foreach (AiController bot in bots) bot.Tick();
                rig.World.Step();
                if (((MercAi)bots[1].Brain!).VialGoal is { } goal && (goals.Count == 0 || goals[^1] != goal)) goals.Add(goal);
            }
        }
    }

    /// <summary>A lost modem is not lost for the life: a crate has another for a spy who needs it, and nothing else for him.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASpyGetsAnotherModem(bool crate)
    {
        PawnRig rig = Rig(WallAt(400), null, V(-300, -300, 0));
        CombatEquipment.Install(rig.Level);
        SBombTargetObjectiveTrigger target = Target(rig, V(100, 340, 60));
        AiWorld world = World(rig, V(-500, -500, -100), V(500, 420, 300));
        SAmmoStock? stock = crate ? rig.Level.SpawnActor(new SAmmoStock { bStatic = false, bNoDelete = false }, V(-350, -350, 40), default) : null;
        SGadBomb gadget = rig.Level.SpawnActor(new SGadBomb(), rig.Pawn.Location, default)!;
        gadget.GiveTo(rig.Pawn);
        gadget.Charge = 1;
        rig.Controller.Player = new AiViewport();
        if (stock is not null) Assert.False(Assert.IsType<SAmmoStockInteraction>(stock.InteractionObj).CanUse(rig.Controller));
        var bot = new AiController(world, rig.Controller, Calm, 0);
        Run(rig, world, bot, 25f, () => target.bTriggering);
        Ps2Modem modem = ModemIn(rig)!;
        Assert.Equal(0, gadget.Charge);
        modem.eventTakeDamage(10, null, modem.Location, default, SDamageType.SDTBase);
        Assert.False(target.bTriggering);
        if (stock is null)
        {
            Assert.Equal(1, gadget.Charge);
            return;
        }

        Assert.Equal(0, gadget.Charge);
        Run(rig, world, bot, 40f, () => gadget.Charge > 0);
        Assert.True(gadget.Charge == 1, $"{bot.Status}; {string.Join(" / ", bot.Events.Since(0))}");
        Assert.False(((SAmmoStockInteraction)stock.InteractionObj!).CanUse(rig.Controller));
    }
}
