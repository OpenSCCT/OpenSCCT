using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.Movement;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.AI;
using Xunit;
using K = OpenScct.Game.Objectives.K;

namespace OpenScct.Game.Tests.Objectives;

/// <summary>docs/REMOTE-HACKING.md: Double Agent's hack from a distance, on the machine that decides it.</summary>
public sealed class RemoteHackTests
{
    private sealed record Scene(PawnRig Rig, SComputerObjectiveTrigger Terminal, SObjective Objective)
    {
        public SPlayerController Pc => Rig.Controller;

        public SPawnAttaque Spy => (SPawnAttaque)Rig.Pawn;

        /// <summary>Runs until <paramref name="done"/>, at most <paramref name="seconds"/>. The time it took, or -1.</summary>
        public float Until(System.Func<bool> done, float seconds, PlayerInputFrame input = default)
        {
            for (int i = 0; i < seconds * Sim.Hz; i++)
            {
                if (done()) return i * Sim.DeltaTime;
                Rig.Step(input);
            }

            return done() ? seconds : -1f;
        }

        public void Aim() => Pc.SetViewRotation((RemoteHacking.PointOf(Terminal) - Spy.Location - new FVector(0f, 0f, Spy.BaseEyeHeight)).Rotation());
    }

    /// <summary>A spy at the origin who faces a terminal <paramref name="distance"/> uu ahead, with a wall at y 200 to 220 beside the way.</summary>
    private static Scene Make(float distance, bool on = true, int seconds = SComputerObjectiveTrigger.RemoteSeconds)
    {
        var level = AiTestKit.Floor();
        level.AddBox(new FVector(-100, 200, 0), new FVector(1500, 220, 400));
        PawnRig rig = AiTestKit.Rig(level, null, default, yaw: 0);
        rig.Level.Info.GRI ??= new GameReplicationInfo();
        rig.Controller.GameReplicationInfo ??= rig.Level.Info.GRI;
        GameReplicationInfo gri = rig.Controller.GameReplicationInfo;
        if (gri.Teams[0] is not STeamAttaquant) gri.Teams[0] = new STeamAttaquant();
        ((STeamAttaquant)gri.Teams[0]!).RemoteHacking = on;
        var terminal = rig.Level.SpawnActor(new SComputerObjectiveTrigger { bStatic = false, bNoDelete = false, DominationCaptureTime = seconds, TriggerName = "T" },
            new FVector(distance, 0f, rig.Pawn.Location.Z), new FRotator(0, 32768, 0))!;
        var objective = new SObjective { bStatic = false, bNoDelete = false, ObjectiveName = "O" };
        objective.Triggers.Add(terminal);
        rig.Level.SpawnActor(objective, default, default);
        terminal.Objective ??= objective;
        objective.Reset();
        terminal.bActive = true;
        var scene = new Scene(rig, terminal, objective);
        scene.Aim();
        return scene;
    }

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(400f, 1f)]
    [InlineData(401f, 0.5f)]
    [InlineData(700f, 0.5f)]
    [InlineData(701f, 0.25f)]
    [InlineData(1200f, 0.25f)]
    [InlineData(1201f, 0f)]
    public void The_zones_are_Double_Agents(float distance, float speed) => Assert.Equal(speed, RemoteHacking.SpeedAt(distance));

    [Fact]
    public void With_the_rule_off_nothing_changes()
    {
        Scene s = Make(300f, on: false);
        Assert.Null(RemoteHacking.FindTarget(s.Pc));
        Assert.False(s.Pc.TryRemoteHack());
        Assert.False(s.Pc.AskRemoteHack(s.Terminal));
        s.Until(() => false, 1f, new PlayerInputFrame { bUsing = 1 });
        Assert.Null(s.Spy.RemoteHackTarget);
        Assert.Equal(0f, s.Spy.RemoteHackBlend);
        Assert.False(s.Terminal.bTriggering);
    }

    [Theory]
    [InlineData(300f, 10, 25f)] // a map's short time by hand is not a short time from afar
    [InlineData(300f, 40, 40f)]
    [InlineData(600f, 10, 50f)]
    [InlineData(1100f, 25, 100f)]
    public void Use_hacks_from_afar_and_nearer_is_faster(float distance, int byHand, float seconds)
    {
        Scene s = Make(distance, seconds: byHand);
        Assert.Same(s.Terminal, RemoteHacking.FindTarget(s.Pc));
        s.Rig.Step(new PlayerInputFrame { bUsing = 1 });
        Assert.Same(s.Terminal, s.Spy.RemoteHackTarget);
        Assert.False(s.Terminal.bTriggering); // the unit goes up first
        float took = s.Until(() => s.Objective.ObjectiveTaken, 120f);
        Assert.InRange(took, seconds + RemoteHacking.RaiseSeconds - 0.1f, seconds + RemoteHacking.RaiseSeconds + 0.2f);
        Assert.Null(s.Spy.RemoteHackTarget);
        Assert.False(s.Terminal.bTriggering);
        Assert.True(s.Until(() => s.Spy.RemoteHackBlend == 0f, 2f) >= 0f);
    }

    [Fact]
    public void Out_of_range_out_of_aim_or_behind_a_wall_is_refused()
    {
        Scene s = Make(1250f);
        Assert.False(s.Pc.AskRemoteHack(s.Terminal));
        s = Make(500f);
        s.Pc.SetViewRotation(new FRotator(0, 32768, 0));
        Assert.Null(RemoteHacking.FindTarget(s.Pc));
        Assert.False(s.Pc.AskRemoteHack(s.Terminal));
        // The other side of the wall.
        s.Terminal.SetLocation(new FVector(400f, 500f, s.Spy.Location.Z));
        s.Aim();
        Assert.Null(RemoteHacking.FindTarget(s.Pc));
        Assert.False(s.Pc.AskRemoteHack(s.Terminal));
        s.Terminal.SetLocation(new FVector(400f, 0f, s.Spy.Location.Z));
        s.Aim();
        s.Terminal.bLocked = true;
        Assert.False(s.Pc.AskRemoteHack(s.Terminal));
        s.Terminal.bLocked = false;
        Assert.True(s.Pc.AskRemoteHack(s.Terminal));
    }

    public enum Break { Use, Jump, Weapon, Hit, Death, Range, Wall, RuleOff, Locked }

    [Theory]
    [InlineData(Break.Use, 0.1f)]
    [InlineData(Break.Jump, 0.6f)]
    [InlineData(Break.Weapon, 0.1f)]
    [InlineData(Break.Hit, 0.1f)]
    [InlineData(Break.Death, 0.1f)]
    [InlineData(Break.Range, 0.1f)]
    [InlineData(Break.Wall, 1.2f)] // a second out of sight is forgiven
    [InlineData(Break.RuleOff, 0.1f)]
    [InlineData(Break.Locked, 0.1f)]
    public void Each_interruption_stops_it_and_the_progress_stays(Break how, float within)
    {
        Scene s = Make(300f);
        Assert.True(s.Pc.TryRemoteHack());
        Assert.True(s.Until(() => s.Terminal.bTriggering, 2f) >= 0f);
        s.Until(() => false, 8.75f);
        Assert.InRange(s.Terminal.GetHackPercent(), 33, 37);
        PlayerInputFrame input = default;
        switch (how)
        {
            case Break.Use: input = new PlayerInputFrame { bUsing = 1 }; break;
            case Break.Jump: input = new PlayerInputFrame { Jump = true }; break;
            case Break.Weapon: s.Spy.WeaponLoaded = 2; break;
            case Break.Hit: s.Spy.Health -= 10; break;
            case Break.Death: s.Spy.Health = 0; break;
            case Break.Range: s.Terminal.SetLocation(new FVector(1300f, 0f, s.Spy.Location.Z)); break;
            case Break.Wall: s.Terminal.SetLocation(new FVector(250f, 500f, s.Spy.Location.Z)); break;
            case Break.RuleOff: s.Pc.HostRules!.RemoteHacking = false; break;
            case Break.Locked: s.Terminal.Lock(); break;
        }

        float took = s.Until(() => s.Spy.RemoteHackTarget is null, 3f, input);
        Assert.InRange(took, 0f, within);
        if (how == Break.Wall) Assert.True(took > 0.8f);
        s.Rig.Step(default);
        Assert.False(s.Terminal.bTriggering);
        Assert.False(s.Terminal.RemotelyHacked);
        Assert.InRange(s.Terminal.GetHackPercent(), 33, 48);
        Assert.False(s.Objective.ObjectiveTaken);
    }

    [Fact]
    public void The_spy_walks_and_crouches_while_hacking_and_goes_no_faster_than_the_unit_allows()
    {
        Scene s = Make(600f);
        Assert.True(s.Pc.TryRemoteHack());
        s.Until(() => s.Terminal.bTriggering, 2f);
        float y = s.Spy.Location.Y, fastest = 0f;
        for (int i = 0; i < Sim.Hz; i++)
        {
            s.Aim();
            s.Rig.Step(new PlayerInputFrame { BT_Left = 1, FastSpeed = true });
            fastest = System.MathF.Max(fastest, s.Spy.Velocity.Size2D());
        }

        Assert.True(y - s.Spy.Location.Y > 60f, $"moved {y - s.Spy.Location.Y}");
        Assert.InRange(fastest, 100f, RemoteHacking.MaxSpeed + 3f);
        // The body keeps to the target.
        int off = FRotator.NormalizeAxis((s.Terminal.Location - s.Spy.Location).Rotation().Yaw - s.Spy.Rotation.Yaw);
        Assert.InRange(System.Math.Abs(off), 0, 1200);
        for (int i = 0; i < 4; i++) s.Rig.Step(new PlayerInputFrame { bCrouch = 1 });
        s.Until(() => false, 1f);
        Assert.True(s.Spy.bIsCrouched);
        Assert.Same(s.Terminal, s.Spy.RemoteHackTarget);
        Assert.True(s.Terminal.bTriggering);
    }

    [Fact]
    public void A_hack_goes_on_where_it_stopped()
    {
        Scene s = Make(300f);
        for (int round = 0; round < 3; round++)
        {
            Assert.True(s.Pc.AskRemoteHack(s.Terminal));
            s.Until(() => s.Terminal.bTriggering, 2f);
            s.Until(() => false, 6.25f);
            Assert.True(s.Pc.AskRemoteHack(null));
            Assert.InRange(s.Terminal.GetHackPercent(), 25 * (round + 1) - 3, 25 * (round + 1) + 3);
        }

        Assert.True(s.Pc.AskRemoteHack(s.Terminal));
        Assert.InRange(s.Until(() => s.Objective.ObjectiveTaken, 10f), 6.3f, 7.2f);
    }

    [Fact]
    public void A_panel_takes_twice_its_time_from_afar_and_fires_once()
    {
        Scene s = Make(300f);
        s.Terminal.SetLocation(new FVector(-900f, -900f, 0f));
        var panel = rig(s).SpawnActor(new SInterrupteur { bStatic = false, bNoDelete = false, iHackingTime = 2, UsableBy = Usable.U_SPAWNOFFENSE, Event = "blast", fInteractionRadius = 60f, fInteractionHeight = 100f },
            new FVector(300f, 0f, s.Spy.Location.Z), new FRotator(0, 32768, 0))!;
        Assert.NotNull(panel.TriggerInteraction);
        EventCounter target = rig(s).Spawn<EventCounter>(tag: "blast")!;
        var use = panel.TriggerInteraction!;
        Assert.True(s.Pc.TryRemoteHack(), $"can {RemoteHacking.CanHack(panel, s.Pc)} usable {use.bUsable} in use {use.bInUse} by {use.UsableBy} state {use.GetStateName()} wait {panel.iAttenteAvantActivation} sees {RemoteHacking.Sees(s.Spy, s.Pc.Rotation, panel)} hands {use.CanUse(s.Pc)}");
        Assert.Same(panel, s.Spy.RemoteHackTarget);
        Assert.InRange(s.Until(() => s.Spy.RemoteHackTarget is null, 8f), 4.5f, 4.9f);
        Assert.Equal(1, target.Triggers);

        static Level rig(Scene x) => x.Rig.Level;
    }

    [Fact]
    public void The_computer_has_no_Use_while_the_rule_is_on()
    {
        Scene s = Make(60f);
        var entry = s.Terminal.ComputerInteraction;
        Assert.NotNull(entry);
        entry.Touching.Add(s.Spy);
        Assert.False(entry.CanUse(s.Pc));
    }

    [Fact]
    public void A_spy_bot_hacks_from_a_distance()
    {
        Scene s = Make(900f, seconds: 5);
        AiWorld world = AiTestKit.World(s.Rig, new FVector(-600, -600, -100), new FVector(1500, 190, 300));
        s.Pc.Player = new AiViewport();
        s.Rig.Level.Info.LocalPlayerController = null;
        var bot = new AiController(world, s.Pc, AiDifficulty.For(AiSkill.Normal) with { DecisionNoise = 0f, GadgetUse = 0f }, 0);
        float from = 0f;
        for (int i = 0; i < 90 * Sim.Hz && !s.Objective.ObjectiveTaken; i++)
        {
            bot.Tick();
            s.Rig.World.Step();
            if (s.Terminal.bTriggering) from = (s.Spy.Location - s.Terminal.Location).Size();
        }

        Assert.True(s.Objective.ObjectiveTaken, $"{bot.Status} at {s.Spy.Location} in {s.Pc.GetStateName()}");
        Assert.InRange(from, 120f, 700f);
    }
}
