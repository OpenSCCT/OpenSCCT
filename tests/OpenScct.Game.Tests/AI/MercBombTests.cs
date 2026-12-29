using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

public sealed class MercBombTests
{
    [Fact]
    public void MercRemovesAnArmedBombThroughTheUseMenu()
    {
        var rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        var world = World(rig, V(-640, -640, -100), V(640, 960, 400));
        rig.Controller.IManager = rig.Level.SpawnActor(new SInteractionManager(), default, default, rig.Controller);
        var bomb = rig.Level.SpawnActor(new SBombTargetObjectiveTrigger { bStatic = false, bNoDelete = false }, V(0, 80, 90), default)!;
        bomb.bActive = true;
        bomb.CaptureTime = 60;
        bomb.InteractionObj!.bUsable = true;
        bomb.eventTriggering(true);
        bomb.TimerCounter = 5f; // He has taken the alarm in.
        bomb.InteractionObj.DoTouch(rig.Pawn);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal), 0);
        for (int i = 0; i < 5 * Sim.Hz && bomb.bTriggering; i++)
        {
            bot.Tick();
            rig.World.Step();
        }
        Assert.False(bomb.bTriggering, $"state {rig.Controller.GetStateName()}, goal {bot.Brain?.Goal}, at {rig.Pawn.Location}");
    }

    [Theory]
    // Beyond AiK.BombThreatRange the charge comes first; a spy on his feet with a clear shot inside it is fought.
    [InlineData(900f, MercAi.GDefuse)]
    [InlineData(600f, MercAi.GEngage)]
    [InlineData(150f, MercAi.GEngage)]
    public void ArmedBombOverridesChasingButAllowsImmediateSelfDefense(float spyDistance, int expected)
    {
        var rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        var world = World(rig, V(-640, -640, -100), V(640, 960, 400));
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal), 0);
        bot.Tick();
        var bomb = rig.Level.SpawnActor(new SBombTargetObjectiveTrigger { bStatic = false, bNoDelete = false }, V(0, 800, 100), default)!;
        bomb.bActive = true;
        bomb.bTriggering = true;
        var spy = rig.Level.SpawnActor(new SPawnAttaque(), V(0, spyDistance, 90), default)!;
        bot.Memory.Observe(spy, new AiSighting(true, 1f, spyDistance, 1f, true), world.Now, 2f, bot.Difficulty);
        var plan = new AiPlan();
        bot.Brain!.Think(world.Now + 1f, ref plan);
        Assert.Equal(expected, bot.Brain.Goal);
    }

    /// <summary>He does not know of a new charge the moment it is set: a better merc takes less time over the alarm.</summary>
    [Theory]
    [InlineData(AiSkill.Easy, 2.5f, false)]
    [InlineData(AiSkill.Expert, 0.2f, false)]
    [InlineData(AiSkill.Expert, 4f, true)]
    [InlineData(AiSkill.Easy, 9f, true)]
    public void ANewChargeTakesAMomentToSinkIn(AiSkill skill, float since, bool goes)
    {
        var rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc, yaw: 32768);
        var world = World(rig, V(-640, -640, -100), V(640, 960, 400));
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(skill), 0);
        bot.Tick();
        var bomb = rig.Level.SpawnActor(new SBombTargetObjectiveTrigger { bStatic = false, bNoDelete = false }, V(0, 800, 100), default)!;
        bomb.bActive = true;
        bomb.CaptureTime = 60;
        bomb.eventTriggering(true);
        bomb.TimerCounter = since;
        var plan = new AiPlan();
        bot.Brain!.Think(world.Now + 1f, ref plan);
        Assert.Equal(goes, bot.Brain.Goal == MercAi.GDefuse);
    }

    /// <summary>Shots at one charge say nothing about the next one at the same site: he shoots that too.</summary>
    [Fact]
    public void ANewChargeAtTheSameSiteIsShotAtAgain()
    {
        var rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        var world = World(rig, V(-640, -640, -100), V(640, 960, 400));
        rig.Controller.IManager = rig.Level.SpawnActor(new SInteractionManager(), default, default, rig.Controller);
        OpenScct.Game.Equipment.CombatEquipment.Install(rig.Level);
        rig.Level.SpawnActor(new SWeaponDefense(), rig.Pawn.Location, default)!.GiveTo(rig.Pawn);
        var bomb = rig.Level.SpawnActor(new SBombTargetObjectiveTrigger { bStatic = false, bNoDelete = false }, V(0, 700, 90), default)!;
        bomb.bActive = true;
        bomb.CaptureTime = 60;
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal), 0);
        bot.Tick();
        var brain = (MercAi)bot.Brain!;
        for (int shot = 0; shot < AiK.BombShotTries; shot++) brain.NoteBombShot(bomb);
        bomb.bTriggering = true;
        Assert.False(brain.CanShootBomb(bomb));
        bomb.bTriggering = false;
        Run(0.6f);
        bomb.bTriggering = true;
        Assert.True(brain.CanShootBomb(bomb));

        void Run(float seconds)
        {
            for (int i = 0; i < seconds * Sim.Hz; i++)
            {
                world.BeginTick();
                bot.Tick();
                rig.World.Step();
            }
        }
    }

    /// <summary>He shoots a charge in his line of fire instead of walking up to it, and one with an empty rifle he runs into.</summary>
    [Theory]
    [InlineData(700f, 30)]
    [InlineData(300f, 0)]
    public void AMercShootsAChargeAndChargesItWithoutARound(float distance, int rounds)
    {
        var rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        var world = World(rig, V(-640, -640, -100), V(640, 960, 400));
        rig.Controller.IManager = rig.Level.SpawnActor(new SInteractionManager(), default, default, rig.Controller);
        OpenScct.Game.Equipment.CombatEquipment.Install(rig.Level);
        var rifle = rig.Level.SpawnActor(new SWeaponDefense(), rig.Pawn.Location, default)!;
        rifle.GiveTo(rig.Pawn);
        var bomb = rig.Level.SpawnActor(new SBombTargetObjectiveTrigger { bStatic = false, bNoDelete = false, bBlockPlayers = true }, V(0, distance, 90), default)!;
        bomb.bActive = true;
        bomb.CaptureTime = 60;
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal), 0);
        bot.Tick();
        rifle.ClipAmmo = rifle.Ammo = rounds;
        rig.Controller.fLastChargingTime = -100f;
        bomb.eventTriggering(true);
        bomb.TimerCounter = 5f; // He has taken the alarm in.
        for (int i = 0; i < 6 * Sim.Hz && bomb.bTriggering; i++)
        {
            world.BeginTick();
            bot.Tick();
            rig.World.Step();
        }

        Assert.False(bomb.bTriggering, $"state {rig.Controller.GetStateName()}, goal {bot.Brain?.Goal}, at {rig.Pawn.Location}, clip {rifle.ClipAmmo}");
        float left = (bomb.Location - rig.Pawn.Location).Size();
        if (rounds > 0) Assert.True(left > 400f, $"walked to {left}");
        else Assert.Contains("Charging", rig.Controller.GetStateName().ToString(), System.StringComparison.Ordinal);
    }
}
