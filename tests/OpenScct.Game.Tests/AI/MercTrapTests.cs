using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using Xunit;
using static OpenScct.Game.Tests.AI.AiTestKit;

namespace OpenScct.Game.Tests.AI;

public sealed class MercTrapTests
{
    [Theory]
    [InlineData(false, 0f)]
    [InlineData(true, 0f)]
    [InlineData(false, -200f)]
    [InlineData(true, -200f)]
    [InlineData(true, -200f, false)]
    [InlineData(false, -200f, false)]
    public void GuardUsesCarriedTrapAtAWallBesideAnObjective(bool tracker, float startX, bool oppositeWall = true)
    {
        var geometry = Floor();
        geometry.AddBox(V(45, -1000, 0), V(85, 1000, 300));
        if (oppositeWall) geometry.AddBox(V(-500, -1000, 0), V(-460, 1000, 300));
        var rig = Rig(geometry, null, V(startX, 0, 0), PawnTeam.Merc, yaw: 0);
        OpenScct.Game.Equipment.PawnGadgets.RegisterNotifies(rig.Level);
        var world = World(rig, V(-400, -640, -100), V(0, 640, 400));
        rig.Level.SpawnActor(new SComputerObjectiveTrigger { bStatic = false, bNoDelete = false,
            bCollideActors = false, bBlockPlayers = false }, V(-150, 150, 90), default);
        SGadMultiMinesLauncher launcher = tracker ? new SGadMultiPresDetectorLauncher() : new SGadMultiMinesLauncher();
        rig.Level.SpawnActor(launcher, rig.Pawn.Location, default);
        launcher.GiveTo(rig.Pawn);
        launcher.Charge = 3;
        // Start with another selected gadget, as in the real loadout.
        var frag = rig.Level.SpawnActor(new SGadFragGrenade(), rig.Pawn.Location, default)!;
        frag.GiveTo(rig.Pawn);
        rig.Pawn.SelectedGadget = frag;
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal), 0);
        bot.Tick();
        Assert.Equal(3, launcher.Charge); // Starting the clip must not bypass the placement notify.
        for (int i = 0; i < 4 * Sim.Hz; i++)
        {
            bot.Tick();
            rig.World.Step();
        }
        Assert.True(launcher.Charge == 2, $"state {rig.Controller.GetStateName()} anim {rig.Pawn.PawnAnim[SBasePawn.INTERACTCHANNEL].Sequence} charge {launcher.Charge}");
        // Across the lane a beam, in the open what works all round.
        (int proximity, int laser, int poison, int beam, int detector) = ((MercAi)bot.Brain!).TrapKinds;
        Assert.Equal(!tracker && !oppositeWall ? 1 : 0, proximity);
        Assert.Equal(!tracker && oppositeWall ? 1 : 0, laser + poison);
        Assert.Equal((tracker && oppositeWall ? 1 : 0, tracker && !oppositeWall ? 1 : 0), (beam, detector));
        Assert.Equal(1, tracker ? rig.Controller.NbTrapMineInMapIOwn : rig.Controller.NbBasicMineInMapIOwn);
    }

    /// <summary>With a spy believed close by no gadget goes on a wall. With a vague hunch, or him far off, it does.</summary>
    [Theory]
    [InlineData(500f, 0.5f, false, 3)]
    [InlineData(500f, 0.5f, true, 3)]
    [InlineData(500f, 0.1f, false, 2)]
    public void AMercPlantsNothingWithASpyAbout(float away, float confidence, bool tracker, int left)
    {
        var geometry = Floor();
        geometry.AddBox(V(45, -1000, 0), V(85, 1000, 300));
        var rig = Rig(geometry, null, V(0, 0, 0), PawnTeam.Merc, yaw: 0);
        OpenScct.Game.Equipment.PawnGadgets.RegisterNotifies(rig.Level);
        var world = World(rig, V(-400, -640, -100), V(0, 640, 400));
        rig.Level.SpawnActor(new SComputerObjectiveTrigger { bStatic = false, bNoDelete = false,
            bCollideActors = false, bBlockPlayers = false }, V(-150, 150, 90), default);
        SGadMultiMinesLauncher launcher = tracker ? new SGadMultiPresDetectorLauncher() : new SGadMultiMinesLauncher();
        rig.Level.SpawnActor(launcher, rig.Pawn.Location, default);
        launcher.GiveTo(rig.Pawn);
        launcher.Charge = 3;
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal), 0);
        bot.Tick();
        var spy = rig.Level.SpawnActor(new SPawnAttaque(), V(-away, 0, -3000), default)!;
        for (int i = 0; i < 4 * Sim.Hz; i++)
        {
            bot.Memory.Clear();
            bot.Memory.Report(spy, V(-away, 0, 90), world.Now, confidence, AiContactSource.Heard);
            Assert.Equal(left == 3, ((MercAi)bot.Brain!).SpyAbout(world.Now));
            bot.Tick();
            rig.World.Step();
        }

        Assert.Equal(left, launcher.Charge);
        bot.Memory.Clear();
        bot.Memory.Report(spy, V(-3000, 0, 90), world.Now, 0.5f, AiContactSource.Heard);
        Assert.False(((MercAi)bot.Brain!).SpyAbout(world.Now));
    }

    /// <summary>One who is told to leave mines alone places none.</summary>
    [Fact]
    public void AMercWithoutLikingForMinesPlacesNone()
    {
        var geometry = Floor();
        geometry.AddBox(V(45, -1000, 0), V(85, 1000, 300));
        var rig = Rig(geometry, null, V(0, 0, 0), PawnTeam.Merc, yaw: 0);
        OpenScct.Game.Equipment.PawnGadgets.RegisterNotifies(rig.Level);
        var world = World(rig, V(-400, -640, -100), V(0, 640, 400));
        rig.Level.SpawnActor(new SComputerObjectiveTrigger { bStatic = false, bNoDelete = false,
            bCollideActors = false, bBlockPlayers = false }, V(-150, 150, 90), default);
        var launcher = new SGadMultiMinesLauncher();
        rig.Level.SpawnActor(launcher, rig.Pawn.Location, default);
        launcher.GiveTo(rig.Pawn);
        launcher.Charge = 3;
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal).With(AiTraits.None.With(AiTrait.Traps, 0)), 0);
        for (int i = 0; i < 4 * Sim.Hz; i++)
        {
            bot.Tick();
            rig.World.Step();
        }

        Assert.Equal(3, launcher.Charge);
    }

    /// <summary>The game's maps have places where spies come down among the mercs, and a merc can stand at each.</summary>
    [Theory]
    [InlineData("FAC05")]
    [InlineData("BNK11")]
    public void MapsHaveWaysIn(string map)
    {
        using BotScene s = BotScene.Start(map: map);
        Assert.NotEmpty(s.World.WaysIn);
        Assert.All(s.World.WaysIn, way => Assert.True(s.World.MercNav.NearestNode(way, 0f) >= 0));
        Assert.True(s.World.WayInNear(s.World.WaysIn[0], 1f));
    }

    /// <summary>Mines stacked up where others had placed theirs. Those in the lane to the objective count, whoever they belong to.</summary>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(2, 3)]
    public void AnObjectiveWithItsMinesGetsNoMore(int placed, int left)
    {
        var geometry = Floor();
        geometry.AddBox(V(45, -1000, 0), V(85, 1000, 300));
        var rig = Rig(geometry, null, V(0, 0, 0), PawnTeam.Merc, yaw: 0);
        OpenScct.Game.Equipment.PawnGadgets.RegisterNotifies(rig.Level);
        var world = World(rig, V(-400, -640, -100), V(0, 640, 400));
        rig.Level.SpawnActor(new SComputerObjectiveTrigger { bStatic = false, bNoDelete = false,
            bCollideActors = false, bBlockPlayers = false }, V(-150, 150, 90), default);
        for (int i = 0; i < placed; i++) rig.Level.SpawnActor(new SMineProx(), V(-300 + (i * 300), 900, 90), default);
        var launcher = new SGadMultiMinesLauncher();
        rig.Level.SpawnActor(launcher, rig.Pawn.Location, default);
        launcher.GiveTo(rig.Pawn);
        launcher.Charge = 3;
        var bot = new AiController(world, rig.Controller, AiDifficulty.For(AiSkill.Normal), 0);
        for (int i = 0; i < 4 * Sim.Hz; i++)
        {
            bot.Tick();
            rig.World.Step();
        }

        Assert.Equal(left, launcher.Charge);
    }
}
