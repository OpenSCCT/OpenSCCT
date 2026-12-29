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

/// <summary>Bots beside a person: they see what he goes for, share the objectives out with him, take his marks and talk to him.</summary>
public sealed class HumanTeammateTests(ITestOutputHelper output)
{
    private static readonly AiDifficulty Calm = AiDifficulty.For(AiSkill.Hard) with { DecisionNoise = 0f };

    private static SComputerObjectiveTrigger Terminal(PawnRig rig, FVector point, string name = "Unnamed trigger") =>
        rig.Level.SpawnActor(new SComputerObjectiveTrigger
        {
            bStatic = false, bNoDelete = false, bCollideActors = false, bBlockPlayers = false,
            UseRelativeLocation = default, bActive = true, TriggerName = name,
        }, point, default)!;

    private static void GiveTeam(PawnRig rig, SPlayerController pc, int team)
    {
        pc.PlayerReplicationInfo ??= rig.Level.SpawnActor(new PlayerReplicationInfo(), default, default)!;
        pc.PlayerReplicationInfo.Team = rig.Level.SpawnActor(new TeamInfo { TeamIndex = team }, default, default);
    }

    private static void Walk(SBasePawn pawn, FVector to, float speed)
    {
        FVector way = to - pawn.Location;
        way.Z = 0f;
        if (way.Size() > 5f) pawn.SetLocation(pawn.Location + way.SafeNormal() * (speed * Sim.DeltaTime));
    }

    [Fact]
    public void ASpyBotTakesTheOtherTerminalWhenAPersonGoesForTheNearOne()
    {
        PawnRig rig = Rig(Floor(), null, V(-100, 0, 0));
        RigMate person = rig.AddMate(PawnTeam.Spy, V(-400, -300, 0), 16384);
        AiWorld world = World(rig, V(-1500, -500, -100), V(1500, 1500, 400));
        SComputerObjectiveTrigger near = Terminal(rig, V(-700, 1000, 80)), far = Terminal(rig, V(1000, 1000, 80));
        var bot = new AiController(world, rig.Controller, Calm, 0);
        bot.Tick();
        Assert.Null(world.HumanIntent(0));
        FVector start = rig.Pawn.Location;
        // Nobody can tell yet: he stands there.
        for (int i = 0; i < Sim.Hz; i++) { bot.World.BeginTick(); rig.World.Step(); }
        Assert.Null(world.HumanIntent(0));
        for (int i = 0; i < 2.5f * Sim.Hz; i++)
        {
            Walk(person.Pawn, near.Location, 250f);
            world.BeginTick();
            rig.World.Step();
        }

        // Nobody steered the bot meanwhile and he ran on. Back to his start: beside a terminal he would keep it.
        Assert.True(rig.Pawn.SetLocation(start));
        Assert.Same(near, world.HumanIntent(0));
        Assert.True(world.IsHumanTarget(near, 0));
        Assert.False(world.IsHumanTarget(near, 1));
        Assert.True(world.Teams[0].IsClaimedByOther(near, bot));
        Assert.False(world.Teams[0].IsClaimedByOther(far, bot));
        string status = string.Empty;
        for (int i = 0; i < 3 * Sim.Hz; i++)
        {
            Walk(person.Pawn, near.Location, 250f);
            bot.Tick();
            rig.World.Step();
            status = bot.Status;
        }

        Assert.True(world.Teams[0].IsClaimedByOther(far, person), status);

        // He turns away: a few seconds later the terminal is anyone's again.
        for (int i = 0; i < 8 * Sim.Hz; i++)
        {
            Walk(person.Pawn, V(-400, -2400, 0), 300f);
            world.BeginTick();
            rig.World.Step();
        }

        Assert.False(world.IsHumanTarget(near, 0));
    }

    [Fact]
    public void AMercBotCoversAPersonWhoAnswersTheAlarm()
    {
        PawnRig rig = Rig(Floor(), null, V(0, -600, 0), PawnTeam.Merc);
        RigMate person = rig.AddMate(PawnTeam.Merc, V(0, 800, 0), -16384);
        AiWorld world = World(rig, V(-800, -900, -100), V(800, 950, 400));
        SComputerObjectiveTrigger terminal = Terminal(rig, V(0, 0, 80));
        var bot = new AiController(world, rig.Controller, Calm, 0);
        bot.Tick();
        terminal.bTriggering = true;
        world.BeginTick();
        // The person has not moved: the bot goes in itself.
        Assert.Equal((true, false), Role());
        for (int i = 0; i < Sim.Hz; i++)
        {
            terminal.bTriggering = true;
            Walk(person.Pawn, terminal.Location, 250f);
            world.BeginTick();
            rig.World.Step();
        }

        Assert.True(world.IsHumanTarget(terminal, 1));
        Assert.Equal((true, true), Role());
        person.Pawn.Health = 0;
        for (int i = 0; i < Sim.Hz; i++)
        {
            terminal.bTriggering = true;
            world.BeginTick();
            rig.World.Step();
        }

        Assert.Equal((true, false), Role());

        (bool, bool) Role()
        {
            var r = world.RespondTo(bot, terminal, world.Now);
            return (r.Assigned, r.Cover);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMarkOnAnEnemyThePersonSeesReachesTheBots(bool facing)
    {
        PawnRig rig = Rig(Floor(), null, V(0, -1200, 0), PawnTeam.Merc, yaw: -16384);
        RigMate person = rig.AddMate(PawnTeam.Merc, V(0, 0, 0), facing ? 16384 : -16384);
        RigMate enemy = rig.AddMate(PawnTeam.Spy, V(0, 600, 0), 0);
        AiWorld world = World(rig, V(-800, -1500, -100), V(800, 950, 400));
        var bot = new AiController(world, rig.Controller, Calm, 0);
        person.Controller.SetViewRotation(new FRotator(0, facing ? 16384 : -16384, 0));
        bot.Tick();
        Assert.Equal(facing, world.HumanReport(person.Controller, 1, AiSight.Eye(person.Pawn), enemy.Pawn.Location));
        // Once told he turns round and may see the enemy himself, so any tick with the report counts.
        bool told = false;
        for (int i = 0; i < 1.2f * Sim.Hz; i++)
        {
            bot.Tick();
            rig.World.Step();
            told |= bot.Memory.Contacts.Any(c => ReferenceEquals(c.Pawn, enemy.Pawn) && c.Source == AiContactSource.Told);
        }

        Assert.Equal(facing, told);
        // A mark elsewhere says nothing about him.
        Assert.False(world.HumanReport(person.Controller, 1, AiSight.Eye(person.Pawn), V(0, 100, 0)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABotTellsPeopleWhatItSeesOnceAndNamesThePlace(bool listener)
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0), PawnTeam.Merc);
        RigMate second = rig.AddMate(PawnTeam.Merc, V(150, 0, 0), 16384);
        RigMate person = rig.AddMate(PawnTeam.Merc, V(0, -1800, 0), -16384);
        rig.AddMate(PawnTeam.Spy, V(0, 700, 0), 0);
        AiWorld world = World(rig, V(-800, -900, -100), V(800, 950, 400));
        Terminal(rig, V(450, 900, 80), "Vault chamber");
        GiveTeam(rig, rig.Controller, 1);
        GiveTeam(rig, second.Controller, 1);
        if (listener) GiveTeam(rig, person.Controller, 1);
        var bots = new[] { new AiController(world, rig.Controller, Calm with { TurnRateDegrees = 0f }, 0), new AiController(world, second.Controller, Calm, 1) };
        var lines = new List<(float At, string Text)>();
        world.Said += (_, line) => lines.Add((world.Now, line));
        for (int i = 0; i < 9 * Sim.Hz; i++)
        {
            foreach (AiController bot in bots) bot.Tick();
            // They only watch.
            foreach (AiController bot in bots) AiInput.Idle.ApplyTo(bot.Controller);
            rig.World.Step();
        }

        output.WriteLine(string.Join(" / ", lines));
        if (!listener)
        {
            Assert.Empty(lines);
            return;
        }

        Assert.Equal("Spy near Vault chamber.", Assert.Single(lines).Text);
    }

    [Fact]
    public void PlacesAreNamedAsAPlayerKnowsThem()
    {
        PawnRig rig = Rig(Floor(), null, V(0, 0, 0));
        AiWorld world = World(rig, V(-300, -300, -100), V(300, 300, 300));
        Assert.Null(world.PlaceName(default));
        Terminal(rig, V(0, 0, 80), "Gold reserve");
        Terminal(rig, V(2500, 0, 80));
        for (int i = 0; i <= Sim.Hz; i++) rig.World.Step();
        Assert.Equal("at Gold reserve", world.PlaceName(V(100, 0, 80)));
        Assert.Equal("near Gold reserve", world.PlaceName(V(900, 0, 80)));
        Assert.Equal("above Gold reserve", world.PlaceName(V(100, 0, 480)));
        Assert.Equal("below Gold reserve", world.PlaceName(V(100, 0, -320)));
        Assert.Equal("about 40 m from Gold reserve", world.PlaceName(V(-4000, 0, 80)));
        Assert.Equal("about 20 m from Gold reserve", world.PlaceName(V(0, 2000, 80)));
        Assert.Equal("near a terminal", world.PlaceName(V(2500, 400, 80)));
        Assert.True(AiWorld.Named("Vault chamber") && AiWorld.Named("Storage") && AiWorld.Named("Sector 1"));
        Assert.False(AiWorld.Named("Lobby2ndGauche") || AiWorld.Named("ZONE_OBJECTIF") || AiWorld.Named("Unnamed trigger") || AiWorld.Named("Disk"));
    }
}
