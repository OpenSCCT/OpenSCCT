using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Equipment;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Merc bots as a team and as people: heading a spy off, walking away and coming back, a flank, a fresh clip, a camera.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class MercTacticsTests
{
    /// <summary>Holds the spy high above the map, alive and out of everybody's sight. Called every tick: he would fall.</summary>
    private static void Away(BotScene s)
    {
        SBasePawn spy = s.Spy.Pawn!;
        spy.SetLocation(new FVector(spy.Location.X, spy.Location.Y, 14000f));
        spy.Velocity = default;
    }

    /// <summary>A spy holds a mate in front of him: the merc goes round to a clear line and shoots, and the mate is not hit.</summary>
    [Fact]
    public void AMateHeldAsAShieldIsRescuedFromTheFlank()
    {
        int rescued = 0, staged = 0;
        var lines = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            using BotScene s = BotScene.Start(mercs: 2, difficulty: AiDifficulty.For(AiSkill.Hard) with { MeleeUse = 0f, GadgetUse = 0f });
            Assert.True(s.Pair(450f, 800f, i));
            SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!, mate = s.Mercs[1].Pawn!;
            FVector toward = (merc.Location - spy.Location).SafeNormal();
            FVector floor = spy.Location + (toward * 75f) - new FVector(0f, 0f, spy.CollisionHeight);
            if (!s.Put(s.Mercs[1], floor, NavFollower.YawTo(spy.Location, merc.Location))) continue;
            staged++;
            mate.m_AttackedBy = spy;
            spy.m_AttackTarget = mate;
            spy.Health = 5000;
            int health = mate.Health;
            s.Seen();
            s.Release(s.Merc);
            bool fired = s.Until(() => s.MercBrain.Bursts > 0, 6f);
            s.Step(0.6f);
            lines.Add($"scene {i}: fired {fired}, mate {health} -> {mate.Health}");
            Assert.True(mate.Health == health, string.Join('\n', lines));
            if (fired) rescued++;
        }

        Assert.True(staged >= 3 && rescued >= staged - 1, string.Join('\n', lines));
    }

    /// <summary>Side-steps keep off an edge: a merc on a narrow walkway does not step down from it, and his legs differ in length.</summary>
    [Fact]
    public void SideStepsStayOnTheFloorAndChangeTheirRhythm()
    {
        var b = new CollisionDataBuilder();
        b.AddBox(V(-150f, -900f, -64f), V(150f, 900f, 0f));
        b.AddBox(V(-3000f, -3000f, -664f), V(3000f, 3000f, -600f));
        PawnRig rig = Rig(b, null, V(0, -700, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-900, -900, -700), V(900, 900, 400));
        CombatEquipment.Install(rig.Level);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Hard) with { MeleeUse = 0f, GadgetUse = 0f }, 0);
        SPawnAttaque spy = rig.Level.SpawnActor(new SPawnAttaque(), V(0, 250, 90), default)!;
        var legs = new List<int>();
        int side = 0, length = 0;
        for (int i = 0; i < 20 * Sim.Hz; i++)
        {
            world.BeginTick();
            spy.Health = 5000;
            bot.Tick();
            bot.Memory.Observe(spy, new AiSighting(true, 1f, 1f, 1f, true), world.Now, 1f, bot.Difficulty);
            rig.World.Step();
            Assert.True(rig.Pawn.Location.Z > 40f, $"he stepped off the walkway after {i / (float)Sim.Hz:F1} s");
            int now = rig.Controller.BT_Left != 0 ? -1 : rig.Controller.BT_Right != 0 ? 1 : 0;
            if (now == side)
            {
                length++;
                continue;
            }

            if (side != 0) legs.Add(length);
            side = now;
            length = 0;
        }

        Assert.True(legs.Count > 6, $"{legs.Count} side-steps, goal {bot.Brain!.Goal}");
        Assert.True(legs.Distinct().Count() > legs.Count / 3, "every leg as long as the last: " + string.Join(' ', legs));
    }

    /// <summary>A part empty clip is changed in a quiet moment, and not with a spy believed about.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQuietMomentIsUsedForAFreshClip(bool spyAbout)
    {
        using BotScene s = BotScene.Start();
        Assert.True(s.Pair(900f, 1600f, 4, facing: false));
        SPawnAttaque spy = (SPawnAttaque)s.Spy.Pawn!;
        Away(s);
        var gun = (SWeaponDefense)s.Merc.Pawn!.MyWeapon!;
        gun.ClipAmmo = gun.ClipMaxAmmo / 4;
        int before = gun.ClipAmmo;
        s.Release(s.Merc);
        s.Until(() =>
        {
            Away(s);
            if (spyAbout) s.Merc.Memory.Report(spy, s.Merc.Pawn!.Location + new FVector(1500f, 0f, 0f), s.Now, 0.4f, AiContactSource.Told);
            return s.MercBrain.EarlyReloads > 0;
        }, 25f);
        Assert.Equal(!spyAbout, s.MercBrain.EarlyReloads > 0);
        if (!spyAbout) Assert.True(s.Until(() => { Away(s); return gun.ClipAmmo > before; }, 5f), "the clip was not changed");
    }

    /// <summary>A sticky camera on a wall in front of him is shot off it.</summary>
    [Fact]
    public void AStickyCameraInViewIsShot()
    {
        int shot = 0;
        for (int i = 0; i < 5; i++)
        {
            using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert), seed: (ulong)(30 + i));
            Assert.True(s.Pair(600f, 900f, i));
            FVector at = s.Spy.Pawn!.Location + new FVector(0f, 0f, 30f);
            Away(s);
            SStickyCam cam = s.World.Level.SpawnActor(new SStickyCam(), at, default)!;
            s.Release(s.Merc);
            if (s.Until(() => { Away(s); return cam.bDeleteMe; }, 8f)) shot++;
        }

        Assert.True(shot >= 3, $"{shot} of 5 cameras shot");
    }

    /// <summary>With a mate on the spy's heels the other merc stands beyond a way out, not behind the mate.</summary>
    [Fact]
    public void WithAMateOnTheSpyTheOtherMercHeadsHimOff()
    {
        // A room with two doors, north and south, in a long hall. The spy runs north, the mate comes from the south.
        CollisionDataBuilder b = Floor();
        b.AddBox(V(-900f, 480f, 0f), V(-90f, 520f, 400f));
        b.AddBox(V(90f, 480f, 0f), V(900f, 520f, 400f));
        PawnRig rig = Rig(b, null, V(700, 0, 0), PawnTeam.Merc);
        RigMate mate = rig.AddMate(PawnTeam.Merc, V(0, -300, 0), 16384);
        AiWorld world = World(rig, V(-900, -900, -100), V(900, 1700, 400));
        AiDifficulty team = AiDifficulty.For(AiSkill.Expert) with { Teamwork = 1.3f, SightRange = 1f, HearingScale = 0f };
        var bot = new AiController(world, rig.Controller, team, 0);
        var chaser = new AiController(world, mate.Controller, team, 1);
        var spy = new SPawnAttaque { Location = V(0, 100, 89) };
        FVector gone = V(0, 100, 89);
        bool headed = false;
        for (int i = 0; i < 5 * Sim.Hz && !headed; i++)
        {
            world.BeginTick();
            if (i % 30 == 0)
            {
                bot.Memory.Report(spy, gone, world.Now, 0.8f, AiContactSource.Told);
                chaser.Memory.Report(spy, gone, world.Now, 0.8f, AiContactSource.Told);
            }

            if (bot.Memory.Find(spy) is { } c) c.Velocity = V(0f, 300f, 0f);
            bot.Tick();
            chaser.Tick();
            rig.World.Step();
            headed = bot.Brain!.Goal == MercAi.GCutOff;
        }

        var brain = (MercAi)bot.Brain!;
        Assert.True(headed, $"goals {MercAi.GoalName(brain.Goal)}, {MercAi.GoalName(chaser.Brain!.Goal)}");
        Assert.NotEqual(MercAi.GCutOff, chaser.Brain!.Goal);
        Assert.True(brain.ExitPost.Y > 500f, $"he waits at {brain.ExitPost}, not beyond the door the spy runs for");
    }

    /// <summary>After a search with dark corners left he goes away at a run now and then, and comes back to watch them.</summary>
    [Fact]
    public void AfterAnEmptySearchHeMayFeintAndComeBack()
    {
        int feints = 0, back = 0;
        for (int i = 0; i < 12; i++)
        {
            using BotScene s = BotScene.Start(difficulty: AiDifficulty.For(AiSkill.Expert) with { GadgetUse = 0f, SightRange = 300f }, seed: (ulong)(50 + i));
            Assert.True(s.Pair(300f, 700f, i));
            SBasePawn spy = s.Spy.Pawn!;
            FVector at = spy.Location;
            Away(s);
            s.Merc.Memory.Report(spy, at, s.Now + 0.01f, 0.8f, AiContactSource.Heard);
            s.Release(s.Merc);
            if (!s.Until(() => { Away(s); return s.MercBrain.Goal == MercAi.GFeint; }, 45f)) continue;
            feints++;
            float far = 0f;
            s.Until(() =>
            {
                Away(s);
                float d = (s.Merc.Pawn!.Location - s.MercBrain.Search.Origin).Size();
                far = MathF.Max(far, d);
                return s.MercBrain.Goal != MercAi.GFeint;
            }, 40f);
            if (far > 500f && (s.Merc.Pawn!.Location - s.MercBrain.Search.Origin).Size() < 950f) back++;
        }

        Assert.True(feints > 0, "no feint in 12 searches");
        Assert.True(feints < 12, "a feint after every search is no surprise");
        Assert.True(back > 0, $"{feints} feints, none came back");
    }

    /// <summary>A mate deals with a charge: the other merc covers it from a distance.</summary>
    [Fact]
    public void AChargeAMateDealsWithIsWatchedFromOffIt()
    {
        PawnRig rig = Rig(Floor(), null, V(0, -500, 0), PawnTeam.Merc);
        RigMate mate = rig.AddMate(PawnTeam.Merc, V(0, 900, 0), -16384);
        AiWorld world = World(rig, V(-900, -900, -100), V(900, 1100, 400));
        var bomb = rig.Level.SpawnActor(new SBombTargetObjectiveTrigger { bStatic = false, bNoDelete = false }, V(0, 500, 90), default)!;
        bomb.bActive = true;
        bomb.CaptureTime = 60;
        var near = new AiController(world, mate.Controller, AiDifficulty.For(AiSkill.Hard) with { Teamwork = 1f }, 1);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Hard) with { Teamwork = 1f }, 0);
        near.Tick();
        near.Held = true;
        bot.Tick();
        rig.Pawn.MyWeapon = null; // Without a line for a bullet it is the nearer merc's.
        for (int i = 0; i < 6 * Sim.Hz; i++)
        {
            bomb.bTriggering = true;
            world.BeginTick();
            near.Tick();
            bot.Tick();
            rig.World.Step();
        }

        Assert.Equal(MercAi.GBombWatch, bot.Brain!.Goal);
        float away = NavFollower.Horizontal(rig.Pawn.Location - bomb.Location);
        Assert.True(away is > 250f and < 800f, $"{away:F0} uu off, at {rig.Pawn.Location}, walking to {bot.Brain.Follower.Goal} {bot.Brain.Follower.Arrived}, {bot.Brain.Status} {rig.Controller.GetStateName()}");
        Assert.True(rig.Pawn.Location.Y < 500f, "he stands on the side the mate comes from");
    }

    /// <summary>One merc who lives long: his posts are not the same spots lap after lap.</summary>
    [Fact]
    public void APatrolIsNotTheSameLoopEveryTime()
    {
        using BotScene s = BotScene.Start();
        Away(s);
        s.Release(s.Merc);
        var stops = new List<FVector>();
        int reached = 0;
        s.Step(420f, () =>
        {
            Away(s);
            if (s.MercBrain.PostsReached == reached || s.MercBrain.PostFloor is not { } post) return;
            reached = s.MercBrain.PostsReached;
            stops.Add(post);
        });
        Assert.True(stops.Count >= 6, $"{stops.Count} stops, {s.MercBrain.Status}, {s.Merc.Controller.GetStateName()}, at {s.Now:F0} s, spy {s.Spy.Pawn?.Health}");
        int apart = stops.Where((p, i) => stops.Take(i).All(q => (p - q).Size() > 60f)).Count();
        Assert.True(apart >= 5, $"{apart} different places in {stops.Count} stops");
    }

    /// <summary>His last life: he gives ground sooner, and a bot too green to look at the scoreboard does not.</summary>
    [Theory]
    [InlineData(AiSkill.Hard, 1, true)]
    [InlineData(AiSkill.Hard, 3, false)]
    [InlineData(AiSkill.Easy, 1, false)]
    public void OnHisLastLifeAMercKeepsHisDistance(AiSkill skill, int lives, bool careful)
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-900, -900, -100), V(900, 900, 400));
        CombatEquipment.Install(rig.Level);
        rig.Controller.PlayerReplicationInfo ??= rig.Level.SpawnActor(new PlayerReplicationInfo(), default, default, rig.Controller)!;
        rig.Controller.PlayerReplicationInfo.NumLives = lives;
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(skill) with { MeleeUse = 0f, GadgetUse = 0f }, 0);
        SPawnAttaque spy = rig.Level.SpawnActor(new SPawnAttaque(), V(0, 370, 90), default)!;
        spy.Velocity = V(0f, -200f, 0f);
        bool back = false;
        for (int i = 0; i < Sim.Hz; i++)
        {
            world.BeginTick();
            bot.Tick();
            bot.Memory.Observe(spy, new AiSighting(true, 1f, 1f, 1f, true), world.Now, 1f, bot.Difficulty);
            back |= rig.Controller.BT_Down != 0;
            rig.World.Step();
            spy.Location = V(0, rig.Pawn.Location.Y + 370, 90);
            spy.Velocity = V(0f, -200f, 0f);
        }

        Assert.Equal(careful, back);
    }
}
