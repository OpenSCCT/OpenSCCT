using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

public sealed class WeaponLifetimeNetworkTests
{
    private sealed class IdleBrain : BotBrain
    {
        public override BotInput Think(BotContext context) => BotInput.Idle;
    }

    [Fact]
    public void DefaultMercRifleOwnerAndAuthorityAgreeAfterFireAndReload()
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 615, SimLinkProfile.Get("200"));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            Bots = BotMatchSettings.TwoVersusTwo(_ => new IdleBrain(), _ => new IdleBrain()),
        }, network.Bind, "server", 0);
        long frame = 0;
        void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                match.Step(clock.NowMicroseconds);
            }
        }
        Tick(900);
        var bot = match.Bots[2];
        var owner = Assert.IsAssignableFrom<SBasePawn>(bot.Controller!.Pawn);
        var source = Assert.IsAssignableFrom<SBasePawn>(match.ServerController(bot)!.Pawn);
        var gun = Assert.IsType<SWeaponDefense>(owner.MyWeapon);
        var authority = Assert.IsType<SWeaponDefense>(source.MyWeapon);
        int ammo = gun.Ammo, clip = gun.ClipAmmo;
        Assert.Equal((25, 125), (clip, ammo));
        gun.FireWeapon();
        Tick(120);
        Assert.Equal(clip - 1, gun.ClipAmmo);
        Assert.Equal(ammo - 1, gun.Ammo);
        Assert.Equal(gun.ClipAmmo, authority.ClipAmmo);
        Assert.Equal(gun.Ammo, authority.Ammo);
        Assert.True(gun.eventReload());
        Tick(360);
        Assert.Equal(clip, gun.ClipAmmo);
        Assert.Equal(ammo - 1, gun.Ammo);
        Assert.Equal(gun.ClipAmmo, authority.ClipAmmo);
        Assert.Equal(gun.Ammo, authority.Ammo);
    }

    private sealed class Trigger : BotBrain
    {
        public BotInput Input;
        public override BotInput Think(BotContext context) => Input;
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(200, 40)]
    public void EveryShotAfterAReloadCountsWhileTheMercHoldsFire(int ping, int jitter)
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 616, new SimLinkProfile("reload", ping, jitter, 0f));
        var trigger = new Trigger();
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            Bots = [new BotSpec("Spy", BotTeam.Spy, () => new IdleBrain()), new BotSpec("Merc", BotTeam.Merc, () => trigger)],
        }, network.Bind, "server", 0);
        long frame = 0;
        void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                match.Step(clock.NowMicroseconds);
            }
        }

        Tick(900);
        var bot = match.Bots[1];
        var gun = Assert.IsAssignableFrom<SWeaponDefense>(((SBasePawn)bot.Controller!.Pawn!).MyWeapon);
        var shooter = Assert.IsAssignableFrom<SBasePawn>(match.ServerController(bot)!.Pawn);
        var authority = Assert.IsAssignableFrom<SWeaponDefense>(shooter.MyWeapon);
        var bridge = match.Server.World.Level.GetService<NetCombatBridge>()!;
        var victim = match.ServerController(match.Bots[0])!;
        victim.fSpawnProtectionEnd = 0f;
        var target = Assert.IsAssignableFrom<SBasePawn>(victim.Pawn);
        match.Server.World.Level.SetService<IHitZones>(new AlwaysHits(target));
        int ammo = gun.Ammo;
        int wounded = 0;
        void Play(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                target.Health = 1000;
                Tick(1);
                trigger.Input.FirePressed = false;
                if (target.Health < 1000) wounded++;
            }
        }

        for (int reload = 0; reload < 5; reload++)
        {
            trigger.Input = new BotInput { FireHeld = true, FirePressed = true };
            Play(40);
            trigger.Input = BotInput.Idle;
            Play(20);
            // A reload by key: an empty magazine starts the server's reload a shot's time before the owner's.
            Assert.True(gun.eventReload());
            trigger.Input.FireHeld = true;
            Play(150);
            trigger.Input = BotInput.Idle;
            Play(60);
        }

        Assert.Equal(0, bridge.Guards[NetGuard.CombatShotReload]);
        Assert.Equal(gun.ShotCounter, ammo - authority.Ammo);
        Assert.Equal(gun.ShotCounter, wounded);
        Assert.Equal((gun.ClipAmmo, gun.Ammo), (authority.ClipAmmo, authority.Ammo));
    }

    [Theory]
    [InlineData("s_Interacting")]
    [InlineData("s_DropMine_Grab")]
    [InlineData("s_IdleInHolster")]
    public void ShotsAfterAReloadThatWasCutOffCount(string by)
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 619, new SimLinkProfile("cut off", 200, 20, 0f));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            Bots = [new BotSpec("Merc", BotTeam.Merc, () => new IdleBrain())],
        }, network.Bind, "server", 0);
        long frame = 0;
        void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                match.Step(clock.NowMicroseconds);
            }
        }

        Tick(900);
        var bot = match.Bots[0];
        var gun = Assert.IsAssignableFrom<SWeaponDefense>(((SBasePawn)bot.Controller!.Pawn!).MyWeapon);
        var authority = Assert.IsAssignableFrom<SWeaponDefense>(((SBasePawn)match.ServerController(bot)!.Pawn!).MyWeapon);
        gun.FireWeapon();
        Tick(60);
        Assert.True(gun.eventReload());
        Tick(20);
        gun.GotoState(new Name(by));
        Tick(20);
        gun.GotoState(new Name("s_Selected"));
        int clip = gun.ClipAmmo;
        gun.FireWeapon();
        Tick(200);
        Assert.Equal(0, match.Server.World.Level.GetService<NetCombatBridge>()!.Guards[NetGuard.CombatShotReload]);
        Assert.Equal(clip - 1, gun.ClipAmmo);
        Assert.Equal((gun.ClipAmmo, gun.Ammo), (authority.ClipAmmo, authority.Ammo));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSpysShotIsRepeatedInTheNextPackets(bool lost)
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 617, new SimLinkProfile("lost shot", 200, 0, 0f));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            Bots = [new BotSpec("Spy", BotTeam.Spy, () => new IdleBrain())],
        }, network.Bind, "server", 0);
        long frame = 0;
        void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                match.Step(clock.NowMicroseconds);
            }
        }

        Tick(900);
        var bot = match.Bots[0];
        var spy = Assert.IsAssignableFrom<SBasePawn>(bot.Controller!.Pawn);
        var pistol = Assert.IsAssignableFrom<SWeaponAttaque>(spy.MyWeapon);
        var stats = bot.Session.Driver.ServerConnection!.Stats;
        long before = stats.OutReliableRepeats;
        var bridge = match.Server.World.Level.GetService<NetCombatBridge>()!;
        bridge.Trace = [];
        pistol.ServerFireWeaponWithLocation(spy.Location, 0, 0, 0);
        // The packet with the shot is lost. Waiting for a resend would take a whole round trip more.
        if (lost) network.PauseLink("Spy", "server", clock.NowMicroseconds + 20_000);
        int ticks = 0;
        while (ticks < 60 && !bridge.Trace.Exists(static t => t.StartsWith("recv ServerFireWeaponWithLocation", System.StringComparison.Ordinal)))
        {
            Tick(1);
            ticks++;
        }

        Assert.InRange(ticks, 6, 12);
        Assert.Equal(2, stats.OutReliableRepeats - before);
        Assert.InRange(network.MaximumDatagramBytes, 1, 1200);
    }

    private sealed class AlwaysHits(Actor target) : IHitZones
    {
        public BoneTraceResult TraceBone(Actor shooter, FVector end, FVector start, bool real) =>
            new() { Actor = target, bHit = true, PillTag = 2, HitLocation = target.Location };
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void ShotInFlightCannotFireAfterItsShooterDies(int shooterIndex)
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 614, SimLinkProfile.Get("200"));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            Bots = BotMatchSettings.TwoVersusTwo(_ => new IdleBrain(), _ => new IdleBrain()),
        }, network.Bind, "server", 0);
        long frame = 0;
        void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                match.Step(clock.NowMicroseconds);
            }
        }
        Tick(900);
        var bot = match.Bots[shooterIndex];
        var owner = Assert.IsAssignableFrom<SPlayerController>(bot.Controller);
        var source = match.ServerController(bot)!;
        var body = Assert.IsAssignableFrom<SBasePawn>(source.Pawn);
        var localBody = Assert.IsAssignableFrom<SBasePawn>(owner.Pawn);
        var gun = Assert.IsAssignableFrom<SWeapon>(localBody.MyWeapon);
        var sourceGun = Assert.IsAssignableFrom<SWeapon>(body.MyWeapon);
        var bridge = bot.Session.World.Level.GetService<NetCombatBridge>()!;
        void Shot(int sequence) => bridge.ServerCall(owner, shooterIndex == 0
            ? new CombatCall(new Name("ServerFireWeaponWithLocation")) { Target = gun, Int1 = sequence, Vector1 = localBody.Location }
            : new CombatCall(new Name("ServerFireWeapon")) { Target = gun, Int2 = sequence });
        Shot(1);
        Tick(60);
        Assert.Equal(1, sourceGun.ShotCounter);
        Shot(2);
        source.PawnTakeDamage(1000, null, body.Location, default, SDamageType.SDTBase, 2, 0);
        Assert.True(body.Health <= 0);
        Tick(60);
        Assert.Equal(1, sourceGun.ShotCounter);
        Assert.Equal(EClientState.Joined, bot.Session.State);
    }
}
