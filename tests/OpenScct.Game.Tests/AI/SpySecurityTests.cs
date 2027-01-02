using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

public sealed class SpySecurityTests
{
    [Theory]
    [InlineData(false, 40f)]
    [InlineData(false, 160f)]
    [InlineData(true, 220f)]
    public void SpyActuallyDisablesSecurityWithItsShocker(bool camera, float height)
    {
        var rig = Rig(Floor(), null, V(0, -160, 0));
        var world = World(rig, V(-320, -320, -100), V(320, 320, 400));
        var pistol = rig.Level.SpawnActor(new SStickyShocker(), rig.Pawn.Location, default)!;
        pistol.Instigator = rig.Pawn;
        pistol.SetOwner(rig.Pawn);
        pistol.GiveTo(rig.Pawn);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal) with { GadgetUse = 0 }, 0);
        bot.Tick();
        SBasicGamePlayObject device;
        if (camera)
        {
            var cam = rig.Level.SpawnActor(new SCamera { bStatic = false, bNoDelete = false, bAutoWallSupport = false }, V(0, 80, height), new FRotator(-4000, -16384, 0))!;
            cam.GotoState(new Name("s_Patrol"));
            cam.VisibilityConeAngle = 90;
            cam.VisibilityMaxDistance = 800;
            device = cam;
        }
        else
        {
            var laser = rig.Level.SpawnActor(new SLaserTrigger { bStatic = false, bNoDelete = false, SpawnPerCent = 100 }, V(-100, 0, height), default)!;
            laser.GotoState(new Name("s_Active"));
            laser.LaserEndLocation = V(200, 0, height);
            device = laser;
        }
        var security = new SpySecurity();
        for (int i = 0; i < 6 * Sim.Hz && SpySecurity.Active(device); i++)
        {
            security.Observe(bot, world.Now);
            // After acquisition the route is allowed to change; aiming must remain latched.
            var plan = new AiPlan { Yaw = security.Engaging ? 32768 : 16384, Keys = new AiInput { BT_Up = 1 } };
            security.Steer(bot, world.Now, ref plan);
            if (plan.Yaw is { } yaw) plan.Keys.View = plan.Keys.Aim = new FRotator(plan.Pitch ?? 0, yaw, 0);
            plan.Keys.ApplyTo(rig.Controller);
            rig.World.Step();
        }
        Assert.False(SpySecurity.Active(device), $"device {device.GetStateName()} pawn {rig.Controller.GetStateName()} weapon {rig.Pawn.WeaponLoaded} shots {pistol.MuzzleCount} energy {((SPawnAttaque)rig.Pawn).EnergyLevel} aim {rig.Controller.Rotation}");
        Assert.True(pistol.MuzzleCount > 0);
    }

    /// <summary>
    /// A door frame covers the middle of the emitter. What sticks out of it on the side of the beam is shot at instead.
    /// </summary>
    [Fact]
    public void SpyShootsTheVisiblePartOfAnEmitterInADoorFrame()
    {
        var level = Floor();
        level.AddBox(V(-300, -40, 0), V(-85, -20, 300));
        var rig = Rig(level, null, V(0, -160, 0));
        var world = World(rig, V(-320, -320, -100), V(320, 320, 400));
        var pistol = rig.Level.SpawnActor(new SStickyShocker(), rig.Pawn.Location, default)!;
        pistol.Instigator = rig.Pawn;
        pistol.SetOwner(rig.Pawn);
        pistol.GiveTo(rig.Pawn);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal) with { GadgetUse = 0 }, 0);
        bot.Tick();
        var laser = rig.Level.SpawnActor(new SLaserTrigger { bStatic = false, bNoDelete = false, SpawnPerCent = 100 }, V(-100, 0, 100), default)!;
        laser.GotoState(new Name("s_Active"));
        laser.LaserEndLocation = V(200, 0, 100);
        Assert.False(world.LineOpen(AiSight.Eye(rig.Pawn), laser.Location));
        var security = new SpySecurity();
        for (int i = 0; i < 6 * Sim.Hz && SpySecurity.Active(laser); i++)
        {
            security.Observe(bot, world.Now);
            var plan = new AiPlan { Yaw = 16384, Keys = new AiInput { BT_Up = 1 } };
            security.Steer(bot, world.Now, ref plan);
            if (plan.Yaw is { } yaw) plan.Keys.View = plan.Keys.Aim = new FRotator(plan.Pitch ?? 0, yaw, 0);
            plan.Keys.ApplyTo(rig.Controller);
            rig.World.Step();
        }

        Assert.False(SpySecurity.Active(laser), $"device {laser.GetStateName()} shots {pistol.MuzzleCount} at {rig.Pawn.Location}");
    }

    /// <summary>A beam that locks a terminal is part of the map. One that only rings is found by looking.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SpyKnowsTheBeamsThatLockTerminals(bool locks)
    {
        var rig = Rig(Floor(), null, V(0, 160, 0));
        var world = World(rig, V(-320, -320, -100), V(320, 320, 400));
        var laser = rig.Level.SpawnActor(new SLaserTrigger { bStatic = false, bNoDelete = false, SpawnPerCent = 100 }, V(-100, 0, 40), default)!;
        laser.Event = new Name("vault");
        var alarm = rig.Level.SpawnActor(new SAlarm { bStatic = false, bNoDelete = false }, V(0, 0, 200), default)!;
        alarm.Tag = laser.Event;
        if (locks) alarm.ObjectiveTriggersToLock.Add(null);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Hard), 0);
        bot.Tick();
        // It is behind him.
        var security = new SpySecurity();
        security.Observe(bot, world.Now);
        Assert.Equal(locks, security.Known.Contains(laser));
    }

    /// <summary>A motion sensor in plain sight matters only when its alarm locks something.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SpyMindsOnlyTheSensorsThatLockTerminals(bool locks)
    {
        var rig = Rig(Floor(), null, V(0, -160, 0));
        var world = World(rig, V(-320, -320, -100), V(320, 320, 400));
        var sensor = rig.Level.SpawnActor(new SVolumetricSensor { bStatic = false, bNoDelete = false }, V(0, 100, 100), default)!;
        sensor.Event = new Name("hall");
        var alarm = rig.Level.SpawnActor(new SAlarm { bStatic = false, bNoDelete = false }, V(0, 0, 200), default)!;
        alarm.Tag = sensor.Event;
        if (locks) alarm.ObjectiveTriggersToLock.Add(null);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Hard), 0);
        bot.Tick();
        var security = new SpySecurity();
        security.Observe(bot, world.Now);
        Assert.Equal(locks, security.Known.Contains(sensor));
    }

    /// <summary>A spy who is told where the mercs are is told of their mines as well. Any other has to see them.</summary>
    [Theory]
    [InlineData(1f, true)]
    [InlineData(0.5f, true)]
    [InlineData(0f, false)]
    public void OnlyASpyWhoIsToldOfTheMercsKnowsAMineBehindHim(float intel, bool known)
    {
        var rig = Rig(Floor(), null, V(0, 160, 0));
        var world = World(rig, V(-320, -320, -100), V(320, 320, 400));
        var mine = rig.Level.SpawnActor(new SMineProx(), V(-100, 0, 40), default)!;
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Expert) with { MercIntel = intel }, 0);
        bot.Tick();
        var security = new SpySecurity();
        security.Observe(bot, world.Now);
        Assert.Equal(known, security.Known.Contains(mine));
    }

    [Fact]
    public void BeamCoverageIncludesBodyButNotSafeSpaceAboveItAndStopsWhenDisabled()
    {
        var rig = Rig(Floor(), null, V(0, -200, 0));
        var laser = rig.Level.SpawnActor(new SLaserTrigger { bStatic = false, bNoDelete = false, SpawnPerCent = 100 }, V(-200, 0, 40), default)!;
        laser.GotoState(new Name("s_Active"));
        laser.LaserEndLocation = V(200, 0, 40);
        Assert.True(SpySecurity.Covers(laser, V(0, 20, 80), 35, 85));
        Assert.False(SpySecurity.Covers(laser, V(0, 20, 200), 35, 85));
        Assert.False(SpySecurity.Covers(laser, V(0, 100, 80), 35, 85));
        laser.GotoState(new Name("s_LockedByChaff"));
        Assert.False(SpySecurity.Covers(laser, V(0, 20, 80), 35, 85));
    }

    [Fact]
    public void VisibleLaserStopsApproachAndRequestsNormalWeaponDraw()
    {
        var rig = Rig(Floor(), null, V(0, -160, 0));
        var world = World(rig, V(-320, -320, -100), V(320, 320, 300));
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal) with { GadgetUse = 0 }, 0);
        bot.Tick();
        var laser = rig.Level.SpawnActor(new SLaserTrigger { bStatic = false, bNoDelete = false, SpawnPerCent = 100 }, V(-100, 0, 40), default)!;
        laser.GotoState(new Name("s_Active"));
        laser.LaserEndLocation = V(200, 0, 40);
        var security = new SpySecurity();
        security.Observe(bot, world.Now);
        var plan = new AiPlan { Yaw = 16384, Keys = new AiInput { BT_Up = 1 } };
        Assert.True(security.Steer(bot, world.Now, ref plan));
        Assert.False(plan.Keys.Moving);
        Assert.Equal(1, plan.Keys.bFireMode);
        float activePenalty = security.Penalty(bot, V(0, 0, 0));
        Assert.True(activePenalty > 0);
        // A failed shot sequence must give navigation another turn instead of freezing forever.
        plan = new AiPlan { Yaw = 16384, Keys = new AiInput { BT_Up = 1 } };
        Assert.True(security.Steer(bot, world.Now + 7f, ref plan));
        Assert.False(security.Steer(bot, world.Now + 7.1f, ref plan));
        // Prefer a detour after the disable fails, but an alarm beam can still be crossed if it guards the only route.
        float fallbackPenalty = security.Penalty(bot, V(0, 0, 0));
        Assert.True(float.IsFinite(fallbackPenalty) && fallbackPenalty > activePenalty);
        laser.GotoState(new Name("s_Inactive"));
        Assert.False(security.Steer(bot, world.Now, ref plan));
        Assert.Equal(0, security.Penalty(bot, V(0, 0, 0)));
    }

    [Fact]
    public void CameraConeAndDisabledStateAreRespected()
    {
        var rig = Rig(Floor(), null, V(0, -160, 0));
        var camera = rig.Level.SpawnActor(new SCamera { bStatic = false, bNoDelete = false, bAutoWallSupport = false }, V(0, 0, 200), default)!;
        camera.GotoState(new Name("s_Patrol"));
        camera.Rotation = default;
        camera.VisibilityConeAngle = 60;
        camera.VisibilityMaxDistance = 800;
        Assert.True(SpySecurity.Covers(camera, V(300, 0, 120), 35, 85));
        Assert.False(SpySecurity.Covers(camera, V(-300, 0, 120), 35, 85));
        camera.GotoState(new Name("s_LockedByChaff"));
        Assert.False(SpySecurity.Covers(camera, V(300, 0, 120), 35, 85));
    }
}
