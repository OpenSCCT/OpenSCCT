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
            Pawn pawn = Thrower.Controller!.Pawn!;
            Own.ThrowGren(quick ? 20 : 400, pawn.Location + new FVector(0f, 0f, 40f), new FRotator(quick ? -16384 : 4096, 0, 0), quick);
        }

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
        Assert.Contains(shown.SoundLaunch.Path!, run.OtherEars.Sounds);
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
