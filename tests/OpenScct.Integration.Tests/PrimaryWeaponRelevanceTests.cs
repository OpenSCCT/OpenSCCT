using System.Linq;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using Xunit;

namespace OpenScct.Integration.Tests;

public sealed class PrimaryWeaponRelevanceTests
{
    private sealed class IdleBrain : BotBrain
    {
        public override BotInput Think(BotContext context) => BotInput.Idle;
    }

    [Theory]
    [InlineData(WeaponAttachments.M4, 30, 80)]
    [InlineData("Svm.Galil", 30, 105)]
    [InlineData("SBase.SWeaponDefense_Uzi", 60, 300)]
    [InlineData("Svm.CompactSMG", 30, 100)]
    [InlineData("Svm.PumpShotgun", 6, 44)]
    [InlineData("Svm.BoltRifle", 5, 40)]
    [InlineData("Svm.DesignatedMarksman", 30, 60)]
    public void OwnerObserverAndLateJoinerReceiveTheWeaponMaskAndMagazineCapacity(string gun, int capacity, int reserve)
    {
        int primaryMask = capacity == 30 ? WeaponAttachments.Acog | WeaponAttachments.ExtendedMagazine : WeaponAttachments.Acog;
        int requested = primaryMask;
        if (WeaponAttachments.Supported(gun) == 0) primaryMask = WeaponAttachments.Laser; // an original gun has only its built-in laser
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 1853, SimLinkProfile.Get("100"));
        using var match = new BotMatch(new BotMatchSettings
        {
            Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
            Bots = [new BotSpec("Spy", BotTeam.Spy, () => new IdleBrain()), new BotSpec("Merc", BotTeam.Merc, () => new IdleBrain())],
        }, network.Bind, "server", 0);
        ClientSession? later = null;
        long frame = 0;
        void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceTo(VirtualClock.TickToMicroseconds(++frame, Sim.Hz));
                match.Step(clock.NowMicroseconds);
                later?.Tick(clock.NowMicroseconds);
            }
        }

        Tick(600);
        var bot = match.Bots[1];
        var pc = match.ServerController(bot)!;
        var pawn = Assert.IsAssignableFrom<SPAWNDEFENSE>(pc.Pawn);
        var owner = Assert.IsAssignableFrom<SPAWNDEFENSE>(bot.Controller!.Pawn);
        SPAWNDEFENSE AsSeenBy(ClientSession client) => Assert.IsAssignableFrom<SPAWNDEFENSE>(
            client.ActorChannels.Single(c => c.NetGuid == pawn.ActorId).Actor);
        var observer = AsSeenBy(match.Bots[0].Session);
        pc.GameReplicationInfo!.RiflesEnabled = true;
        pawn.PlayerReplicationInfo!.SvmRank = 99;
        if (gun == "SBase.SWeaponDefense_Uzi")
            Assert.IsAssignableFrom<STeamInfo>(pawn.PlayerReplicationInfo.Team).ClassWeapon = [new ClassRef(gun)];
        for (int i = 0; i < 50; i++) WeaponCareer.RecordKill(pc, gun);
        PawnInventory.DeleteAllInventory(pawn);
        Loadouts.OpenGrant(pawn, EGameMode.GM_Multi);
        Loadouts.ServerSpawnWeapon(owner, new ClassRef(gun), requested);
        Tick(90);
        Assert.Equal(primaryMask, observer.PrimaryAttachmentMask);
        Assert.Null(observer.PrimaryWeapon);
        Assert.Equal(capacity, Assert.IsAssignableFrom<SWeaponDefense>(owner.PrimaryWeapon).ClipAmmo);

        using var arriving = new ClientSession(network.Bind("late"), "server", clock.NowMicroseconds,
            new ClientSettings { PlayerName = "Late", Gameplay = true, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes },
            ownsTransport: true);
        later = arriving;
        Tick(360);
        Assert.Equal(EClientState.Joined, arriving.State);
        // Spectators see the third-person weapon only, and its mask.
        foreach (var view in new[] { observer, AsSeenBy(arriving) })
        {
            Assert.Equal(primaryMask, view.PrimaryAttachmentMask);
            Assert.NotNull(view.WeaponDummy);
        }
        var views = new[] { pawn, owner };
        foreach (var view in views)
        {
            Assert.Equal(primaryMask, view.PrimaryAttachmentMask);
            var rifle = Assert.IsAssignableFrom<SWeaponDefense>(view.PrimaryWeapon);
            Assert.Equal(gun, WeaponAttachments.Key(rifle));
            Assert.Equal(primaryMask, rifle.AttachmentMask);
            Assert.Equal(capacity, rifle.ClipMaxAmmo);
            Assert.Equal(capacity + reserve, rifle.MaxAmmo);
            Assert.Null(view.SidearmWeapon);
            Assert.Same(view.PrimaryWeapon, view.MyWeapon);
        }
        // Kill achievements classify optics from this authority state when a fatal shot lands.
        var drawn = Assert.IsAssignableFrom<SWeaponDefense>(owner.MyWeapon);
        drawn.SetAiming(bot.Controller!, true);
        Tick(30);
        Assert.True(Assert.IsAssignableFrom<SWeaponDefense>(pawn.MyWeapon).AimRequested);
        drawn.FireWeapon();
        Tick(120);
        foreach (var view in views)
        {
            var copy = Assert.IsAssignableFrom<SWeaponDefense>(view.MyWeapon);
            Assert.Equal(capacity - 1, copy.ClipAmmo);
            Assert.Equal(1, copy.CarriedShot);
        }
    }

    [Fact]
    public void SingleRifleObserversDoNotRetryAnInvisibleInventoryReference()
    {
        var clock = new VirtualClock();
        var network = new SimLinkNetwork(clock, 8817, SimLinkProfile.Get("100"));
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

        Tick(600);
        var pawn = Assert.IsAssignableFrom<SPAWNDEFENSE>(match.ServerController(match.Bots[2])!.Pawn);
        var owner = Assert.IsAssignableFrom<SPAWNDEFENSE>(match.Bots[2].Controller!.Pawn);
        var observer = Assert.IsAssignableFrom<SPAWNDEFENSE>(match.Bots[0].Session.ActorChannels
            .Single(c => c.NetGuid == pawn.ActorId).Actor);
        var connection = match.Server.Players.Single(p => p.Name == match.Bots[0].Name).Connection;
        var channel = connection.FindActorChannel(pawn)!;
        Assert.Null(pawn.SidearmWeapon);
        Assert.Same(owner.MyWeapon, owner.PrimaryWeapon);
        Assert.NotNull(owner.PrimaryWeapon);
        Assert.Null(observer.PrimaryWeapon);
        Assert.NotNull(observer.WeaponDummy);
        Assert.False(channel.HasDirtyProperties, "The observer must not keep retrying the hidden first-person rifle.");
        int before = channel.PropertyBunchesSent;
        Tick(120);
        Assert.InRange(channel.PropertyBunchesSent - before, 0, 2);
    }
}
