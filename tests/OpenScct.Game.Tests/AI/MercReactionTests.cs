using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What a merc does about a hit, a fall, a mate in his line of fire, a mine going off and a second alarm.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercReactionTests
{
    private static readonly AiDifficulty DeafAndBlind = AiDifficulty.For(AiSkill.Hard) with { SightRange = 1f, HearingScale = 0f };

    /// <summary>Hit in the back by someone he neither saw nor heard: he turns to where the hit came from and keeps looking there.</summary>
    [Fact]
    public void AMercHitFromBehindTurnsToWhereItCameFrom()
    {
        var wrong = new List<string>();
        for (int i = 0; i < 8; i++)
        {
            using BotScene s = BotScene.Start(difficulty: DeafAndBlind, seed: (ulong)(20 + i));
            Assert.True(s.Pair(400f, 900f, i, facing: false));
            SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!;
            s.Release(s.Merc);
            s.Step(0.3f);
            FVector at = merc.Location, push = (at - spy.Location).SafeNormal();
            int toward = NavFollower.YawTo(at, spy.Location);
            s.Merc.Controller.PawnTakeDamage(5, spy, at - (push * 30f), push * 100f, SDamageType.SDTBase);
            s.Step(1f);
            float worst = 0f;
            s.Step(0.5f, () => worst = MathF.Max(worst, NavFollower.YawError(s.Merc.Controller.Rotation.Yaw & 0xFFFF, toward & 0xFFFF)));
            if (worst > 8192f) wrong.Add($"scene {i}: {worst * 360f / 65536f:F0} degrees off, goal {MercAi.GoalName(s.MercBrain.Goal)}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    /// <summary>One spy on the floor and another on his feet in sight: the one who can fight back comes first.</summary>
    [Theory]
    [InlineData(true, MercAi.GEngage)]
    [InlineData(false, MercAi.GFinish)]
    public void AStandingSpyIsFoughtBeforeADownedOneIsFinished(bool standing, int expected)
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-640, -640, -100), V(640, 960, 400));
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal), 0);
        bot.Tick();
        // The one on the floor is the nearer.
        SPawnAttaque down = rig.Level.SpawnActor(new SPawnAttaque(), V(0, 300, 90), default)!;
        down.bLyingOnGround = true;
        See(down, 300f);
        if (standing) See(rig.Level.SpawnActor(new SPawnAttaque(), V(200, 700, 90), default)!, 700f);
        var plan = new AiPlan();
        bot.Brain!.Think(world.Now + 1f, ref plan);
        Assert.Equal(expected, bot.Brain.Goal);

        void See(SBasePawn spy, float distance) =>
            bot.Memory.Observe(spy, new AiSighting(true, 1f, distance, 1f, true), world.Now, 2f, bot.Difficulty);
    }

    /// <summary>The keys of the goggles, the torch and the laser do not touch the mask: they go through while he wears it.</summary>
    [Theory]
    [InlineData(AiCommand.SwitchHeadset, 2)]
    [InlineData(AiCommand.GadTorcheSwitch, 0)]
    [InlineData(AiCommand.GadLaserSwitch, 0)]
    public void AMaskedMercKeepsHisGogglesAndTorchKeys(AiCommand key, int arg)
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-640, -640, -100), V(640, 640, 400));
        CombatEquipment.Install(rig.Level);
        SGadGasMask mask = rig.Level.SpawnActor(new SGadGasMask(), rig.Pawn.Location, default)!;
        mask.GiveTo(rig.Pawn);
        rig.Pawn.SelectedGadget = mask;
        rig.Pawn.bGasMask = true;
        rig.Level.SpawnActor(new SSmokeEmitter { RadiusEffect = 300 }, rig.Pawn.Location, default);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Expert), 0);
        bot.Tick();
        rig.Pawn.bGasMask = true;
        for (int i = 0; i < Sim.Hz; i++)
        {
            world.BeginTick();
            var plan = new AiPlan();
            plan.Keys.Press(AiCommand.SelectGadget, 1);
            plan.Keys.Press(key, arg);
            bot.GasProtection.Apply(bot, world.Now, ref plan);
            Assert.True(plan.Keys.Command1 == key && plan.Keys.Arg1 == arg || plan.Keys.Command2 == key && plan.Keys.Arg2 == arg,
                $"the {key} key was dropped");
            Assert.False(plan.Keys.Command1 == AiCommand.SelectGadget && plan.Keys.Arg1 == 1, "a gadget was selected over the mask");
            rig.World.Step();
        }
    }

    /// <summary>A fight begun in motion tracking goes on in the normal view.</summary>
    [Fact]
    public void MotionTrackingGoesOffInAFight()
    {
        using BotScene s = BotScene.Start();
        Assert.True(s.Pair(500f, 900f, 2));
        s.Spy.Pawn!.Health = 5000;
        s.Seen();
        s.Release(s.Merc);
        Assert.True(s.Until(() => s.MercBrain.Goal == MercAi.GEngage, 3f), "no fight");
        s.Merc.Controller.eventSwitchHeadset(1);
        bool on = false;
        Assert.True(s.Until(() =>
        {
            // The spy stays in plain sight and on his feet, whatever the goggles make of him.
            s.Spy.Pawn!.Health = 5000;
            s.Seen();
            Assert.Equal(MercAi.GEngage, s.MercBrain.Goal);
            AiVisionMode mode = AiSight.ModeOf(s.Merc.Controller);
            on |= mode == AiVisionMode.Motion;
            return on && mode == AiVisionMode.Normal;
        }, 3f), on ? "still in motion tracking after 3 s of fighting" : "motion tracking never came on");
    }

    /// <summary>A spy who fell behind his back, where he did not see it and nothing told him, is no downed spy to him.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFallBehindHisBackIsNotKnown(bool behind)
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-640, -640, -100), V(640, 960, 400));
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal), 0);
        bot.Tick();
        SPawnAttaque spy = rig.Level.SpawnActor(new SPawnAttaque(), V(0, 300, 90), default)!;
        bot.Memory.Observe(spy, new AiSighting(true, 1f, 300f, 1f, true), world.Now, 2f, bot.Difficulty);
        bot.Memory.Observe(spy, default, world.Now, 0.1f, bot.Difficulty);
        spy.Location = V(0, behind ? -300 : 330, 60);
        spy.bLyingOnGround = true;
        var plan = new AiPlan();
        bot.Brain!.Think(world.Now + 0.5f, ref plan);
        if (behind)
        {
            Assert.NotEqual(MercAi.GFinish, bot.Brain.Goal);
            Assert.True(bot.Memory.Find(spy)!.Position.Y > 0f, "his place behind the merc was read");
        }
        else
        {
            Assert.Equal(MercAi.GFinish, bot.Brain.Goal);
        }
    }

    /// <summary>A mate stands in the line of fire close by: he steps to where the line is clear and fires.</summary>
    [Fact]
    public void AMercWithAMateInHisLineStepsAside()
    {
        var stuck = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            using BotScene s = BotScene.Start(mercs: 2, difficulty: AiDifficulty.For(AiSkill.Hard) with { MeleeUse = 0f, GadgetUse = 0f });
            Assert.True(s.Pair(380f, 520f, i));
            SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!;
            FVector to = spy.Location - merc.Location;
            FVector half = merc.Location + (to * 0.5f) - new FVector(0f, 0f, merc.CollisionHeight);
            if (!s.Put(s.Mercs[1], half, 0)) continue;
            spy.Health = 5000;
            s.Seen();
            s.Release(s.Merc);
            if (!s.Until(() => s.MercBrain.Bursts > 0, 4f))
                stuck.Add($"scene {i}: no shot in 4 s, moved {(merc.Location - (spy.Location - to)).Size():F0} uu, goal {MercAi.GoalName(s.MercBrain.Goal)}");
        }

        Assert.True(stuck.Count == 0, string.Join('\n', stuck));
    }

    /// <summary>His own mine goes off within earshot: something walked into it. He goes and looks there.</summary>
    [Fact]
    public void AMercLooksWhereAMineWentOff()
    {
        using BotScene s = BotScene.Start();
        Assert.True(s.Pair(700f, 1000f, 3));
        FVector at = s.Spy.Pawn!.Location;
        s.Spy.Pawn.SetLocation(at + new FVector(0f, 0f, 4000f));
        var mine = s.World.Level.SpawnActor(new SMineProx { PcOwner = s.Merc.Controller }, at, default, s.Merc.Pawn, s.Merc.Pawn)!;
        s.Release(s.Merc);
        s.Step(0.5f);
        mine.Explosion();
        float nearest = float.MaxValue;
        bool looked = false;
        s.Step(6f, () =>
        {
            looked |= s.MercBrain.Goal == MercAi.GInvestigate;
            nearest = MathF.Min(nearest, NavFollower.Horizontal(s.Merc.Pawn!.Location - at));
        });
        Assert.True(looked, "he took no notice of it");
        Assert.True(nearest < 300f, $"he came no nearer than {nearest:F0} uu");
    }

    /// <summary>The spy breaks a hack off and starts again: the merc takes a vantage again instead of running onto the spot.</summary>
    [Fact]
    public void ASecondHackIsAnsweredFromAVantageToo()
    {
        PawnRig rig = Rig(Floor(), null, V(0, -700, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-800, -900, -100), V(800, 950, 400));
        SComputerObjectiveTrigger terminal = rig.Level.SpawnActor(new SComputerObjectiveTrigger
        {
            bStatic = false, bNoDelete = false, bCollideActors = false, bBlockPlayers = false, UseRelativeLocation = default, bActive = true,
        }, V(0, 0, 80), default)!;
        var bot = new AiController(world, rig.Controller, DeafAndBlind, 0);
        bot.Tick();
        var brain = (MercAi)bot.Brain!;
        Run(12f, true);
        Run(1.5f, false);
        rig.Place(V(0, -700, 89.5f), new FRotator(0, 16384, 0), new FRotator(0, 16384, 0), crouched: false);
        Run(1f, true);
        Assert.Equal(MercAi.GRespond, brain.Goal);
        Assert.True(NavFollower.Horizontal(brain.Follower.Goal - terminal.Location) > 150f,
            $"he runs onto the use spot at once: {brain.Follower.Goal}");

        void Run(float seconds, bool alarm)
        {
            for (int i = 0; i < seconds * Sim.Hz; i++)
            {
                terminal.bTriggering = alarm;
                world.BeginTick();
                bot.Tick();
                rig.World.Step();
            }
        }
    }

    /// <summary>The hack stops while he is still far off: he goes on, searches round the terminal and only then goes back to his post.</summary>
    [Fact]
    public void AMercOnHisWayToAHackCarriesOnWhenItStops()
    {
        PawnRig rig = Rig(Floor(), null, V(0, -2100, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-500, -2300, -100), V(500, 700, 400));
        SComputerObjectiveTrigger terminal = rig.Level.SpawnActor(new SComputerObjectiveTrigger
        {
            bStatic = false, bNoDelete = false, bCollideActors = false, bBlockPlayers = false, UseRelativeLocation = default, bActive = true,
        }, V(0, 0, 80), default)!;
        var bot = new AiController(world, rig.Controller, DeafAndBlind, 0);
        var brain = (MercAi?)null;
        float nearest = float.MaxValue;
        Run(1.5f, true);
        Assert.True(nearest > 1200f, "he was there before the hack stopped");
        Run(4f, false);
        Assert.Equal(MercAi.GRespond, brain!.Goal);
        for (int i = 0; i < 40 && brain.LeftHacksSearched == 0; i++) Run(1f, false);
        Assert.Equal(1, brain.LeftHacksSearched);
        Assert.True(nearest < 450f, $"he came no nearer than {nearest}");
        Run(1f, false);
        Assert.NotEqual(MercAi.GRespond, brain.Goal);

        void Run(float seconds, bool alarm)
        {
            for (int i = 0; i < seconds * Sim.Hz; i++)
            {
                terminal.bTriggering = alarm;
                world.BeginTick();
                bot.Tick();
                rig.World.Step();
                brain = (MercAi?)bot.Brain;
                nearest = MathF.Min(nearest, NavFollower.Horizontal(rig.Pawn.Location - terminal.Location));
            }
        }
    }

    /// <summary>The camera network takes his eyes off the room: not on open floor, but with a mate near or with walls round him.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TheCamerasAreNotOpenedOnOpenFloor(bool mate, bool niche)
    {
        var level = Floor();
        if (niche)
        {
            // Three walls, open to his side.
            level.AddBox(V(-160, 740, 0), V(160, 760, 300));
            level.AddBox(V(-180, 440, 0), V(-160, 760, 300));
            level.AddBox(V(160, 440, 0), V(180, 760, 300));
        }

        PawnRig rig = Rig(level, null, V(0, 0, 0), PawnTeam.Merc);
        if (mate) rig.AddMate(PawnTeam.Merc, V(300, 0, 0), 0);
        AiWorld world = World(rig, V(-800, -800, -100), V(800, 1000, 400));
        var bot = new AiController(world, rig.Controller, DeafAndBlind, 0);
        world.BeginTick();
        bot.Tick();
        var brain = (MercAi)bot.Brain!;
        bool here = false;
        for (int i = 0; i < 2 * Sim.Hz && !here && brain.CameraSpot is null; i++)
        {
            world.BeginTick();
            here = brain.CameraPlace(world.Now);
            rig.World.Step();
        }

        Assert.Equal(mate, here);
        Assert.Equal(niche, brain.CameraSpot is not null);
        if (brain.CameraSpot is not { } spot) return;
        Assert.InRange(spot.X, -160f, 160f);
        Assert.InRange(spot.Y, 440f, 740f);
        rig.Place(spot + V(0, 0, 89.5f), default, default, crouched: false);
        Assert.True(brain.CameraPlace(world.Now));
    }

    /// <summary>No floor out of the smoke within reach: he does not search the floors for one again at every tick.</summary>
    [Fact]
    public void WithNoWayOutOfTheSmokeHeSearchesNowAndThenOnly()
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-500, -500, -100), V(500, 500, 400));
        rig.Level.SpawnActor(new SSmokeEmitter { RadiusEffect = 3000 }, rig.Pawn.Location, default);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Expert), 0);
        for (int i = 0; i < 3 * Sim.Hz; i++)
        {
            world.BeginTick();
            bot.Tick();
            rig.World.Step();
        }

        Assert.InRange(((MercAi)bot.Brain!).FloorSearches, 1, 8);
    }

    /// <summary>The same for a frag with no floor clear of it in reach.</summary>
    [Fact]
    public void WithNoFloorClearOfAFragHeSearchesNowAndThenOnly()
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-250, -250, -100), V(250, 250, 400));
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Expert), 0);
        bot.Tick();
        SProjFrag frag = rig.Level.SpawnActor(new SProjFrag(), V(60, 0, 20), default, rig.Pawn, rig.Pawn)!;
        int ticks = 0;
        for (int i = 0; i < Sim.Hz && !frag.bDeleteMe && !frag.bExploding; i++, ticks++)
        {
            frag.Velocity = default;
            world.BeginTick();
            bot.Tick();
            rig.World.Step();
        }

        Assert.True(ticks > Sim.Hz / 2, "the frag went off at once");
        Assert.InRange(((MercAi)bot.Brain!).FloorSearches, 1, 8);
    }
}
