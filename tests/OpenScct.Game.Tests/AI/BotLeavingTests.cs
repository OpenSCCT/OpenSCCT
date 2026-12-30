using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What a bot gives back when it dies, changes sides or leaves the round, and the one HUD message it reads.</summary>
public sealed class BotLeavingTests
{
    [Fact]
    public void ABotThatLeavesWhileItPlansHandsItsRouteSearchBack()
    {
        PawnRig rig = Rig(Floor(), null, V(-1800, -1800, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-2000, -2000, -100), V(2000, 2000, 300));
        rig.Level.SpawnActor(new SComputerObjectiveTrigger
        {
            bStatic = false, bNoDelete = false, bCollideActors = false, bBlockPlayers = false, UseRelativeLocation = default, bActive = true,
        }, V(1700, 1700, 80), default);
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Hard), 0);
        bool planning = false;
        for (int i = 0; i < 10 * Sim.Hz && !planning; i++)
        {
            // The tick's budget is gone, as with a full server: the search takes its smallest steps.
            world.BeginTick();
            world.ChargeWork(1_000_000);
            bot.Tick();
            rig.World.Step();
            planning = bot.Brain!.Follower.Planning;
        }

        Assert.True(planning, bot.Status);
        Assert.Equal(AiK.PathSearches - 1, FreeSearches(world));
        world.Forget(bot);
        Assert.Equal(AiK.PathSearches, FreeSearches(world));
    }

    private static int FreeSearches(AiWorld world)
    {
        var all = new List<NavGraph.PathSearch>();
        while (all.Count <= AiK.PathSearches && world.RentSearch(spy: false) is { } search) all.Add(search);
        foreach (NavGraph.PathSearch search in all) world.ReturnSearch(spy: false, search);
        return all.Count;
    }

    [Fact]
    public void OnlyTheWarnedMercLearnsWhereASwitchIsHacked()
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        AiWorld world = World(rig, V(-600, -600, -100), V(600, 600, 300));
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Hard), 0);
        bot.Tick();
        SInterrupteur button = rig.Level.SpawnActor(new SInterrupteur { bStatic = false, bNoDelete = false }, V(500, 0, 80), default)!;
        IObjectiveNet net = rig.Level.GetService<IObjectiveNet>()!;
        net.ReceiveLocalizedMessage(rig.Controller, K.MsgHackingInProgress, null);
        Assert.True(bot.HudAlertAt < 0f);
        net.ReceiveLocalizedMessage(rig.Controller, K.MsgWarnHacking, button);
        Assert.Equal(world.Now, bot.HudAlertAt);
        Assert.Equal(button.Location, bot.HudAlertPosition);
        Assert.True(bot.MateAlertAt < 0f);
    }
}
