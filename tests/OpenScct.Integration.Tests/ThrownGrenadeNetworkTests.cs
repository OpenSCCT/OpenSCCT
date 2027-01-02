using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>A thrower sees and hears their grenade at once, and the server's grenade takes over unseen.</summary>
public sealed class ThrownGrenadeNetworkTests
{
    private const int RoundTripTicks = 12;

    private sealed class IdleBrain : BotBrain
    {
        public override BotInput Think(BotContext context) => BotInput.Idle;
    }

    private sealed class Heard : ISimEventSink
    {
        public readonly List<string> Sounds = [];

        public void Listen(ClientSession session)
        {
            session.World.EventSink = this;
            session.BeforeWorldTick += s => OnSimEvents(0, s.World.Events.Late);
        }

        public void OnSimEvents(long tick, ReadOnlySpan<SimEvent> events)
        {
            foreach (SimEvent e in events)
            {
                if (e.Kind == SimEventKind.PlaySound) Sounds.Add(e.What.ToString());
            }
        }
    }

    /// <summary>A spy and a merc on a 200 ms link, one of them with <c>gadget</c>.</summary>
    private sealed class Throw : IDisposable
    {
        private readonly VirtualClock _clock = new();
        private readonly BotMatch _match;
        private long _frame;

        public Throw(string gadget, BotTeam team)
        {
            var network = new SimLinkNetwork(_clock, 618, new SimLinkProfile("200", 200, 20, 0f));
            _match = new BotMatch(new BotMatchSettings
            {
                Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
                Bots = [new BotSpec("Spy", BotTeam.Spy, () => new IdleBrain()), new BotSpec("Merc", BotTeam.Merc, () => new IdleBrain())],
            }, network.Bind, "server", 0);
            Tick(900);
            Thrower = _match.Bots[team == BotTeam.Spy ? 0 : 1];
            Other = _match.Bots[team == BotTeam.Spy ? 1 : 0];
            var server = (SBasePawn)_match.ServerController(Thrower)!.Pawn!;
            PawnInventory.DeleteAllInventory(server);
            Loadouts.OpenGrant(server, EGameMode.GM_Multi);
            Loadouts.ServerSpawnInventory((SBasePawn)Thrower.Controller!.Pawn!, new ClassRef(gadget));
            Tick(120);
            Own = Launcher((SBasePawn)Thrower.Controller.Pawn!);
            Server = Launcher(server);
            Ears.Listen(Thrower.Session);
            OtherEars.Listen(Other.Session);
        }

        public BotClient Thrower { get; }

        public BotClient Other { get; }

        public SGadGrenLauncher Own { get; }

        public SGadGrenLauncher Server { get; }

        public Heard Ears { get; } = new();

        public Heard OtherEars { get; } = new();

        public void Go(bool quick = false)
        {
            if (quick) Go(20, new FRotator(-16384, 0, 0), quick: true);
            else Go(400, new FRotator(4096, 0, 0));
        }

        public void Go(int force, FRotator aim, bool quick = false) =>
            Own.ThrowGren(force, Thrower.Controller!.Pawn!.Location + new FVector(0f, 0f, 40f), aim, quick);

        public SBasePawn ServerPawn(BotClient client) => (SBasePawn)_match.ServerController(client)!.Pawn!;

        /// <summary>The grenades the thrower's machine draws.</summary>
        public List<SProjGrenade> Seen() => Grenades(Thrower.Session.World.Level).FindAll(g => !g.bHidden);

        public List<SProjGrenade> OnClient => Grenades(Thrower.Session.World.Level);

        public List<SProjGrenade> OnServer => Grenades(_match.Server.World.Level);

        private static List<SProjGrenade> Grenades(Level level)
        {
            var found = new List<SProjGrenade>();
            foreach (SProjGrenade grenade in level.AllActors<SProjGrenade>()) found.Add(grenade);
            return found;
        }

        public void Tick(int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                _clock.AdvanceTo(VirtualClock.TickToMicroseconds(++_frame, Sim.Hz));
                _match.Step(_clock.NowMicroseconds);
            }
        }

        public void Dispose() => _match.Dispose();

        private static SGadGrenLauncher Launcher(SBasePawn pawn)
        {
            for (SGadget? g = pawn.MyGadget; g is not null; g = g.MyGadget)
            {
                if (g is SGadGrenLauncher launcher) return launcher;
            }

            throw new InvalidOperationException("no launcher");
        }
    }

    [Theory]
    [InlineData("SBase.SGadFragGrenade", BotTeam.Merc)]
    [InlineData("SBase.SGadSmokeGrenade", BotTeam.Spy)]
    [InlineData("SBase.SGadChaffeGrenade", BotTeam.Spy)]
    public void TheThrowerSeesOneGrenadeFromTheThrowToTheExplosion(string gadget, BotTeam team)
    {
        using var run = new Throw(gadget, team);
        int charge = run.Server.Charge;
        run.Go();
        SProjGrenade shown = Assert.Single(run.Seen());
        FVector from = shown.Location;
        float fastest = shown.Velocity.Size() * 1.5f;
        int ticks = 0;
        while (run.Seen().Count != 0 && ticks++ < 6 * Sim.Hz)
        {
            SProjGrenade now = Assert.Single(run.Seen());
            Assert.Same(shown, now);
            Assert.False(now.bCollideActors);
            Assert.InRange((now.Location - from).Size(), 0f, fastest / Sim.Hz);
            from = now.Location;
            run.Tick();
        }

        Assert.InRange(ticks, shown.TempsExplosion * Sim.Hz, (shown.TempsExplosion * Sim.Hz) + (2 * RoundTripTicks));
        run.Tick(RoundTripTicks);
        Assert.Single(run.Ears.Sounds, shown.SoundLaunch.Path);
        Assert.Single(run.OtherEars.Sounds, shown.SoundLaunch.Path);
        Assert.Equal(charge - 1, run.Server.Charge);
        Assert.Equal(run.Server.Charge, run.Own.Charge);
    }

    [Fact]
    public void AQuickThrowPopsOnTheGroundOnce()
    {
        using var run = new Throw("SBase.SGadSmokeGrenade", BotTeam.Spy);
        run.Go(quick: true);
        Assert.Single(run.Seen());
        int shown = 0;
        for (int i = 0; i < 2 * Sim.Hz; i++)
        {
            run.Tick();
            shown += run.Seen().Count;
        }

        Assert.InRange(shown, 1, Sim.Hz);
        Assert.Empty(run.OnClient);
    }

    /// <summary>Dropped at the thrower's feet, it lands long before the server's explosion arrives.</summary>
    [Theory]
    [InlineData("SBase.SGadSmokeGrenade")]
    [InlineData("SBase.SGadChaffeGrenade")]
    [InlineData("SBase.SGadFlashBang")]
    public void AQuickThrowStaysInSightUntilItGoesOff(string gadget)
    {
        using var run = new Throw(gadget, BotTeam.Spy);
        run.Go(quick: true);
        string bang = Assert.Single(run.Seen()).SoundExplode.Path!;
        int gone = -1, heard = -1;
        for (int tick = 0; tick < 2 * Sim.Hz; tick++)
        {
            run.Tick();
            Assert.InRange(run.Seen().Count, 0, 1);
            if (gone < 0 && run.Seen().Count == 0) gone = tick;
            if (heard < 0 && run.Ears.Sounds.Contains(bang)) heard = tick;
        }

        Assert.True(heard >= 0, "the thrower never heard it go off");
        Assert.InRange(gone, heard - 2, heard + 2);
    }

    [Fact]
    public void LosingTheLauncherDuringTheRoundTripShowsNoSecondGrenade()
    {
        using var run = new Throw("SBase.SGadFragGrenade", BotTeam.Merc);
        run.Go();
        run.Tick(3);
        PawnInventory.DeleteAllInventory((SBasePawn)run.Thrower.Controller!.Pawn!);
        for (int i = 0; i < 2 * RoundTripTicks; i++)
        {
            run.Tick();
            Assert.Single(run.Seen());
        }

        Assert.Equal(2, run.OnClient.Count);
    }

    [Fact]
    public void AFlareBurnsTheWallOnce()
    {
        using var run = new Throw("SBase.SGadFlareLauncher", BotTeam.Merc);
        Level level = run.Thrower.Session.World.Level;
        run.Go();
        Assert.Single(run.Seen());
        Assert.Equal(1, Count<SFlareCourseEmitter>(level));
        for (int i = 0; i < 3 * Sim.Hz; i++)
        {
            run.Tick();
            Assert.InRange(run.Seen().Count, 0, 1);
            Assert.InRange(Count<SFlareCourseEmitter>(level), 0, 1);
        }

        Assert.Single(AbandonedProjectors.Of(level).Live);
        Assert.Equal(1, Count<SFlareEmitter>(level));
        Assert.Empty(run.OnClient);
        Assert.Equal(0, Count<SFlareCourseEmitter>(level));

        static int Count<T>(Level level) where T : Actor
        {
            int count = 0;
            foreach (T _ in level.AllActors<T>()) count++;
            return count;
        }
    }

    [Fact]
    public void AFlareThatHitsAPlayerDropsWhereTheServerSaysSo()
    {
        using var run = new Throw("SBase.SGadFlareLauncher", BotTeam.Merc);
        Assert.True(run.ServerPawn(run.Other).SetLocation(run.ServerPawn(run.Thrower).Location + new FVector(300f, 0f, 0f)));
        run.Tick(60);
        run.Go(600, default);
        SProjGrenade shown = Assert.Single(run.Seen());
        FVector start = shown.Location, server = default;
        while (!shown.bDeleteMe)
        {
            run.Tick();
            if (run.OnServer is [var real]) server = real.Location;
        }

        Assert.InRange(server.X - start.X, 200f, 300f);
        Assert.False(shown.bHidden);
        Assert.InRange(shown.Location.X - server.X, -2f, 2f);
        Assert.Single(AbandonedProjectors.Of(run.Thrower.Session.World.Level).Live);
    }

    [Fact]
    public void ASmallDeflectionSlides()
    {
        using var run = new Throw("SBase.SGadFragGrenade", BotTeam.Merc);
        run.Go();
        SProjGrenade shown = Assert.Single(run.Seen());
        run.Tick(70);
        SProjGrenade server = Assert.Single(run.OnServer);
        FVector rest = server.Location, from = shown.Location, end = rest;
        server.Velocity = new FVector(800f, 0f, 1000f);
        server.eventHitWall(new FVector(-1f, 0f, 0f), run.ServerPawn(run.Other));
        while (!shown.bDeleteMe)
        {
            run.Tick();
            Assert.InRange((shown.Location - from).Size(), 0f, 20f);
            from = shown.Location;
            if (!server.bDeleteMe) end = server.Location;
        }

        Assert.True((end - rest).Size() > 50f);
        Assert.InRange((shown.Location - end).Size(), 0f, 3f);
    }

    [Theory]
    [InlineData("SBase.SGadFragGrenade", BotTeam.Merc)]
    [InlineData("SBase.SGadChaffeGrenade", BotTeam.Spy)]
    public void PlainThrowsKeepTheirPath(string gadget, BotTeam team)
    {
        using var run = new Throw(gadget, team);
        run.Own.Charge = run.Server.Charge = 50;
        for (int i = 0; i < 12; i++)
        {
            run.Go(200 + (i * 70), new FRotator(-4096 + (i % 5 * 3000), i * 5461, 0));
            SProjGrenade shown = Assert.Single(run.Seen());
            while (!shown.bDeleteMe)
            {
                Assert.Equal(EPhysics.PHYS_Falling, shown.Physics);   // A grenade led by the server's has no physics.
                run.Tick();
            }

            run.Tick(60);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARefusedThrowTakesTheGrenadeBack(bool answered)
    {
        using var run = new Throw("SBase.SGadFragGrenade", BotTeam.Merc);
        if (answered)
        {
            run.Server.Charge = 0;
            run.Go();
        }
        else
        {
            run.Go();
            run.Tick();
            run.Server.Destroy();
        }

        Assert.Single(run.Seen());
        run.Tick(answered ? RoundTripTicks + 8 : 100);
        Assert.Empty(run.OnClient);
        Assert.Empty(run.OnServer);
    }
}
