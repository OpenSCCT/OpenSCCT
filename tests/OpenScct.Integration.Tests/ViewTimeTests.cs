using System;
using System.Linq;
using OpenScct.Content.Collision;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Movement;
using OpenScct.Server;
using OpenScctGame.Play.Session;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>Which moment a client's shot is traced at, and the doors it meets there (spec/net/lag-compensation.md).</summary>
public sealed class ViewTimeTests(ITestOutputHelper output)
{
    private const long F = NetTimeline.Fraction;
    private const long Ceiling = 18 * F;

    private static long Micros(long tick) => tick * 1_000_000 / Sim.Hz;

    /// <summary>A link with the given round trip, and a judge that has seen an honest client with four ticks of delay.</summary>
    private static (ViewTimeJudge Judge, NetStats Link, NetGuardStats Guards, Func<long, long, long> Call) Rig(int rttMs)
    {
        var judge = new ViewTimeJudge();
        var link = new NetStats();
        var guards = new NetGuardStats();
        for (int i = 0; i < 20; i++) link.AddRttSample(rttMs * 1000, Micros(i));
        long Call(long now, long ageFixed)
        {
            judge.Hear(Micros(now));
            return now * F - judge.Judge(now * F - ageFixed, now * F, Micros(now), 0, Ceiling, link, guards);
        }

        long honest = (rttMs * Sim.Hz / 1000 + 4) * F;
        for (int i = 0; i < 100; i++) Assert.Equal(honest, Call(1000 + i, honest));
        Assert.Equal("", guards.Describe());
        return (judge, link, guards, Call);
    }

    [Fact]
    public void AClientOnAShortLinkCannotShootAtAnOldPicture()
    {
        var (_, _, guards, call) = Rig(33);
        // Six ticks is the honest age. He asks for 17, which the ceiling alone would allow.
        long used = call(1101, 17 * F);
        Assert.InRange(used, 6 * F, 10 * F);
        Assert.Equal(1, guards[NetGuard.CombatViewTime]);
    }

    [Fact]
    public void TheViewCannotJumpBackAndForthBetweenShots()
    {
        var (_, _, _, call) = Rig(33);
        long first = call(1101, 3 * F);
        long second = call(1102, 12 * F);
        // From one tick to the next the shown moment goes on. It may only slip by the slack.
        Assert.InRange(second - first, 0, 4 * F + 2);
    }

    [Fact]
    public void AskingForMoreAndMoreDelayEndsAtTheLongestDelayOfAnHonestClient()
    {
        var (judge, _, _, call) = Rig(33);
        long used = 0;
        for (int i = 0; i < 500; i++) used = call(1101 + i, 40 * F);
        Assert.InRange(judge.Delay, 0, ViewTimeJudge.MaxDelayTicks * F);
        Assert.InRange(used, 0, (2 + ViewTimeJudge.MaxDelayTicks + ViewTimeJudge.SlackTicks) * F + F);
    }

    [Fact]
    public void OnlyALinkWithJitterMayShowPlayersLater()
    {
        var (judge, link, guards, call) = Rig(150);
        Assert.Equal(Ceiling, LagCompensation.Install(new World(5).Level).CeilingFor(judge.Delay, 9 * F));
        // Round trips that change by 25 ms: the client's buffer grows to its longest, a tick in eight.
        for (int i = 0; i < 100; i++) link.AddRttSample((i & 1) == 0 ? 137_000 : 162_000, Micros(100 + i));
        long longest = 9 * F + PresentationClock.MaxDelayTicks * F;
        for (int i = 0; i < 200; i++)
        {
            long age = Math.Min(longest, (13 + i / 8) * F);
            Assert.Equal(age, call(1101 + i, age));
        }

        Assert.Equal("", guards.Describe());
        Assert.InRange(judge.Delay, 9 * F, (ViewTimeJudge.MaxDelayTicks + ViewTimeJudge.JitterDelayTicks) * F);
        Assert.Equal(Ceiling + 4 * F, LagCompensation.Install(new World(6).Level).CeilingFor(10 * F, 9 * F));
    }

    [Theory]
    [InlineData(50, 12)]
    [InlineData(150, 12)]
    [InlineData(300, 18)]
    public void OnlyALongRoundTripGetsTheHigherCeiling(int rttMs, int networkTicks)
    {
        var (judge, link, _, _) = Rig(rttMs);
        LagCompensation lag = LagCompensation.Install(new World(7).Level);
        long ceiling = lag.CeilingFor(judge.Delay, ViewTimeJudge.RoundTrip(link));
        Assert.Equal((networkTicks + LagCompensation.PresentationTicks) * F, ceiling);

        // The longest delay on top stays under half a second and inside the recorded history.
        long longest = lag.CeilingFor(long.MaxValue, long.MaxValue);
        Assert.InRange(longest, ceiling, 30 * F);
    }

    [Fact]
    public void AResentCallAndACallAfterAStallKeepTheirViewTime()
    {
        var (_, link, guards, call) = Rig(150);
        link.InPacketsLost++;
        Assert.Equal(25 * F, call(1114, 25 * F));
        // The client's machine stood still for half a second with the call in its hands.
        Assert.Equal(43 * F, call(1144, 43 * F));
        Assert.Equal("", guards.Describe());
    }

    private static (World World, LagCompensation Lag, Mover Door, SPAWNDEFENSE Shooter, SPawnAttaque Target) Doorway()
    {
        var world = new World(3);
        var data = new CollisionDataBuilder();
        data.AddBox(new FVector(-4000, -4000, -100), new FVector(4000, 4000, 0));
        data.AddBoxHullCollider(ColliderKind.Mover, "Door", CollisionDataBuilder.WorldFlags, new FVector(-10, -100, 0), new FVector(10, 100, 200));
        var door = world.Level.SpawnActor(new Mover { bNoDelete = false }, new FVector(200, 0, 0), default)!;
        door.Physics = EPhysics.PHYS_None;
        door.bCollideActors = door.bBlockActors = door.bBlockPlayers = true;
        CollisionWorld collision = CollisionWorld.Build(data.Build());
        collision.BindLevel(world.Level, name => name == "Door" ? door : null);
        world.Level.SetService<ICollisionWorld>(collision);
        var shooter = world.Level.Spawn<SPAWNDEFENSE>()!;
        var target = world.Level.Spawn<SPawnAttaque>()!;
        shooter.Location = new FVector(0, 0, 100);
        target.Location = new FVector(500, 0, 100);
        LagCompensation lag = LagCompensation.Install(world.Level);
        lag.Enabled = true;
        return (world, lag, door, shooter, target);
    }

    private static Actor Hit(SPAWNDEFENSE shooter) =>
        TraceHitZones.Instance.TraceBone(shooter, new FVector(1000, 0, 120), new FVector(0, 0, 120), true).Actor;

    [Fact]
    public void AShotGoesThroughTheDoorwayThatTheShooterSawOpen()
    {
        var (world, lag, door, shooter, target) = Doorway();
        void Tick(float y)
        {
            world.Step();
            door.Location = new FVector(200, y, 0);
            lag.Record();
        }

        for (int i = 0; i < 40; i++) Tick(300);
        for (int i = 0; i < 6; i++) Tick(300 - (i + 1) * 50);   // Shut at tick 46.
        for (int i = 0; i < 4; i++) Tick(0);
        FVector shut = door.Location;
        Assert.Same(door, Hit(shooter));

        lag.BeginShot(40 * F);
        Assert.Same(target, Hit(shooter));
        Assert.Equal(shut, door.Location);
        lag.EndShot();
        Assert.Same(door, Hit(shooter));

        // The client shows a door without the presentation delay of pawns: with six ticks of it he saw this one shut.
        lag.BeginShot(40 * F, 6 * F);
        Assert.Same(door, Hit(shooter));
        lag.EndShot();
    }

    [Fact]
    public void AShotStopsAtTheDoorThatTheShooterSawShutAndALiftUnderHimStays()
    {
        var (world, lag, door, shooter, target) = Doorway();
        for (int i = 0; i < 40; i++)
        {
            world.Step();
            if (i >= 30) door.Location = new FVector(200, (i - 29) * 40, 0);
            lag.Record();
        }

        Assert.Same(target, Hit(shooter));
        lag.BeginShot(29 * F);
        Assert.Same(door, Hit(shooter));
        shooter.SetBase(door, bNotifyActor: false);
        Assert.Same(target, Hit(shooter));
        lag.EndShot();
    }

    private sealed class DoorAtShot(IHitZones inner, LagCompensation lag, Mover door) : IHitZones
    {
        public FVector? Seen;
        public FVector Live;

        public BoneTraceResult TraceBone(Actor shooter, FVector end, FVector start, bool real)
        {
            Live = door.Location;
            lag.Rewind(shooter);
            Seen = door.Location;
            lag.Restore();
            return inner.TraceBone(shooter, end, start, real);
        }
    }

    [Theory]
    [InlineData("A")]
    [InlineData("C")]
    [InlineData("300")]
    [InlineData("300 steady")]
    public void AMovingMapDoorStandsAtTheShotWhereTheClientShowedIt(string profile)
    {
        Assert.SkipWhen(WalkerRig.Maps.FindFolder("AquaE") is null, "Map is not converted.");
        using var run = new PlacedPlayer("AquaE", PlaySide.Merc,
            profile == "300 steady" ? new SimLinkProfile(profile, 300, 0, 0f) : SimLinkProfile.Get(profile));
        Mover door = run.Session.Host.Map.MapActors.OfType<Mover>().Single(m => m.Tag == "Porte04");
        Mover copy = run.Session.Client.Map!.MapActors.OfType<Mover>().Single(m => m.Tag == "Porte04");
        SPresenceTrigger detector = run.Session.Host.Map.MapActors.OfType<SPresenceTrigger>().First(t => t.Event == "SMPorte04");
        door.bAlwaysRelevant = true;
        FVector closed = door.Location;
        LagCompensation lag = run.Session.Host.LagCompensation;
        var zones = new DoorAtShot(CombatServices.HitZones(run.Server), lag, door);
        run.Session.Host.World.Level.SetService<IHitZones>(zones);
        for (int i = 0; i < 600 && run.Client.MyWeapon is not SWeaponDefense; i++) run.Tick();
        run.Place(detector.Location + new FVector(100, 0, 54), 0);
        for (int i = 0; i < 900 && (copy.Location - closed).Size() < 40; i++) run.Tick();
        FVector shown = copy.Location;
        Assert.InRange((shown - closed).Size(), 40, 200);
        ((SWeaponDefense)run.Client.MyWeapon!).ServerFireWeapon();
        for (int i = 0; i < 60 && zones.Seen is null; i++) run.Tick();
        Assert.NotNull(zones.Seen);
        output.WriteLine($"last rewind {lag.LastRewindMs}, over the ceiling {lag.CeilingShots}, {run.Session.Host.World.Level.GetService<NetCombatBridge>()!.Guards.Describe()}");
        output.WriteLine($"shown {(shown - closed).Size()}, traced {(zones.Seen.Value - closed).Size()}, live {(zones.Live - closed).Size()}");
        Assert.True((zones.Seen.Value - shown).Size() < (zones.Live - shown).Size());
        // When the door's own packets are lost, the client shows it later than the server can know. Nearer than live is all it gets then.
        if (profile != "300") Assert.InRange((zones.Seen.Value - shown).Size(), 0, 12);
    }
}
