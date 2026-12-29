using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScct.TestBots;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>Playing with releases up to 0.8.172, whose servers could hand out added guns and carried pistols (spec/additions/retired-weapons.md).</summary>
public sealed class RetiredWeaponCompatibilityTests
{
    private sealed class IdleBrain : BotBrain
    {
        public override BotInput Think(BotContext context) => BotInput.Idle;
    }

    /// <summary>Two builds join each other only while this value is the same. A deliberate change of the network
    /// layout updates it, and says which releases can no longer join. svm-net/0.8 (a shorter packet header, encrypted connections) shuts out
    /// every release up to 0.8.173. The knock-out, grab and Shocker rules of 0.8.178 shut out every release up to 0.8.177.
    /// The cloak and merc gun rules after 0.8.179 shut out every release up to 0.8.179.
    /// Remote hacking and the door panels of 0.8.182 shut out every release up to 0.8.181.</summary>
    [Fact]
    public void TheNetworkLayoutChangesOnlyOnPurpose() =>
        Assert.Equal(15248235311341646466UL, NetClasses.Create().ComputeProtocolHash());

    [Fact]
    public void HostedRulesAlwaysSayThatThereAreNoAddedGunsAndNoPistols()
    {
        // An older client reads a missing option as "on", so the rule is always written.
        // A release that had the rules on is read as off.
        foreach (LobbySetup setup in new[] { new LobbySetup(), LobbySetup.FromOptions("?MapName=ClubE?SvmRifles=1?SvmSidearms=1") })
        foreach (string text in new[] { setup.ToGameOptions(2), setup.ToOptions() })
        {
            Assert.Contains("?SvmSidearms=0", text);
            Assert.Contains("?SvmRifles=0", text);
            Assert.DoesNotContain("=1?SvmRifles", text);
        }
        // Unset rows of the lobby still compare equal with what an older host sent.
        Assert.Equal(new LobbySetup { Map = "ClubE" }, LobbySetup.FromOptions("?MapName=ClubE?SvmRifles=1?SvmSidearms=1"));
    }

    [Fact]
    public void AnOlderClientsRequestsGiveTheRifleAndNoPistol()
    {
        using var rig = new Rig();
        var (pawn, owner, _) = rig.Merc();
        pawn.PlayerReplicationInfo!.SvmSidearmsUnrestricted = true;
        PawnInventory.DeleteAllInventory(pawn);
        Loadouts.OpenGrant(pawn, EGameMode.GM_Multi);
        Loadouts.ServerSpawnWeapon(owner, new ClassRef("Svm.CompactSMG"));
        foreach (var pistol in RetiredSidearms.All) Loadouts.ServerSpawnInventory(owner, new ClassRef(pistol.CarryId));
        rig.Tick(120);
        foreach (var view in new[] { pawn, owner })
        {
            Assert.Null(view.SidearmWeapon);
            Assert.Equal(0, view.ActiveWeaponSlot);
            Assert.IsType<SWeaponDefense>(view.MyWeapon);
        }
        Assert.Equal(EClientState.Joined, rig.Match.Bots[1].Session.State);
    }

    /// <summary>The authority plays a 0.8.172 server here: it spawns the pistol's actors and puts it in the merc's hand.</summary>
    [Fact]
    public void AnOlderServersPistolReachesOwnerObserverAndLateJoinerAndCanLeaveAgain()
    {
        using var rig = new Rig();
        var (pawn, owner, observer) = rig.Merc();
        var primary = Assert.IsAssignableFrom<SWeaponDefense>(pawn.PrimaryWeapon);
        var dummy = pawn.XLevel.SpawnActor(new MercSidearmDummy { Kind = 2 }, pawn.Location, pawn.Rotation, pawn, pawn)!;
        dummy.SetBase(pawn);
        var pistol = pawn.XLevel.SpawnActor(new MercSidearm { Kind = 2, Dummy = dummy }, pawn.Location, pawn.Rotation, pawn, pawn)!;
        foreach (var gun in new SWeapon[] { pistol, primary })
        {
            gun.bOnlyOwnerSee = false;
            gun.SetBase(pawn);
        }
        pawn.SidearmWeapon = pistol;
        pawn.MyWeapon = pistol;
        pawn.WeaponDummy = dummy;
        pawn.ActiveWeaponSlot = 1;
        rig.Tick(180);
        SPAWNDEFENSE late = rig.JoinLate(pawn);

        foreach (var view in new[] { owner, observer, late })
        {
            Assert.Equal(2, view.SidearmWeapon!.Kind);
            Assert.IsType<MercSidearmDummy>(view.SidearmWeapon.Dummy);
            Assert.Equal(1, view.ActiveWeaponSlot);
            // What is drawn for it: his primary gun, which these servers send to everybody.
            Assert.IsType(primary.Dummy!.GetType(), Assert.IsAssignableFrom<SWeaponDefense>(view.PrimaryWeapon).Dummy);
        }
        // The owner's fire and reload keys on a gun he should not have do no harm.
        rig.Match.Bots[1].Controller!.eventFire(1f);
        (owner.MyWeapon as SWeaponDefense)?.eventReload();
        dummy.MuzzleCount++;
        rig.Tick(120);

        dummy.Destroy();
        pistol.Destroy();
        pawn.SidearmWeapon = null;
        pawn.ActiveWeaponSlot = 0;
        pawn.MyWeapon = primary;
        pawn.WeaponDummy = primary.Dummy;
        rig.Tick(180);
        foreach (var view in new[] { owner, observer, late })
        {
            Assert.Null(view.SidearmWeapon);
            Assert.Equal(0, view.ActiveWeaponSlot);
            Assert.NotNull(view.WeaponDummy);
        }
        Assert.All(rig.Match.Bots, b => Assert.Equal(EClientState.Joined, b.Session.State));
    }

    /// <summary>The authority plays a 0.8.172 server again, with "Extra weapons" on.</summary>
    [Theory]
    [InlineData("M4A1S", 20, 100, typeof(SWeaponDefense))]
    [InlineData("AK47", 20, 110, typeof(SWeaponDefense))]
    [InlineData("Galil", 20, 125, typeof(SWeaponDefense))]
    [InlineData("Famas", 20, 120, typeof(SWeaponDefense))]
    [InlineData("CompactSMG", 20, 120, typeof(SWeaponDefense_Uzi))]
    [InlineData("PumpShotgun", 6, 50, typeof(SWeaponDefense_Shotgun))]
    [InlineData("BoltRifle", 5, 45, typeof(SWeaponDefense))]
    [InlineData("DesignatedMarksman", 20, 80, typeof(SWeaponDefense))]
    public void AnOlderServersAddedGunReachesEverybodyAndItsShotsStayInStep(string name, int magazine, int ammo, System.Type looksLike)
    {
        using var rig = new Rig();
        var (pawn, owner, observer) = rig.Merc();
        rig.Match.ServerController(rig.Match.Bots[1])!.GameReplicationInfo!.RiflesEnabled = true;
        PawnInventory.DeleteAllInventory(pawn);
        var dummy = (SWeaponDefenseDummy)OpenScct.Game.Devices.DeviceClasses.Spawn(pawn, new ClassRef($"Svm.{name}Dummy"), pawn, default, pawn.Location, pawn.Rotation)!;
        dummy.Instigator = pawn;
        dummy.SetBase(pawn);
        var gun = (SWeaponDefense)OpenScct.Game.Devices.DeviceClasses.Index.Find("Svm." + name)!.Create()!;
        gun.Dummy = dummy;
        pawn.XLevel.SpawnActor(gun, pawn.Location, pawn.Rotation, pawn, pawn);
        gun.GiveTo(pawn);
        gun.AttachmentMask = 0;
        pawn.WeaponDummy = dummy;
        pawn.PrimaryWeapon = pawn.MyWeapon = gun;
        rig.Tick(180);
        SPAWNDEFENSE late = rig.JoinLate(pawn);

        var original = (SWeaponDefense)System.Activator.CreateInstance(looksLike)!;
        foreach (var view in new[] { owner, observer, late })
            Assert.Equal("Svm." + name + "Dummy", view.WeaponDummy!.GetUcClass().Path);
        var held = Assert.IsAssignableFrom<SWeaponDefense>(owner.MyWeapon);
        Assert.Equal("Svm." + name, held.GetUcClass().Path);
        Assert.Equal(original.Mesh, held.Mesh);
        Assert.Equal((magazine, magazine, ammo), (held.ClipAmmo, held.ClipMaxAmmo, held.Ammo));

        held.FireWeapon();
        rig.Tick(120);
        Assert.Equal((magazine - 1, ammo - 1), (gun.ClipAmmo, gun.Ammo));
        Assert.Equal((magazine - 1, ammo - 1), (held.ClipAmmo, held.Ammo));
        Assert.All(rig.Match.Bots, b => Assert.Equal(EClientState.Joined, b.Session.State));
    }

    private sealed class Rig : System.IDisposable
    {
        private readonly VirtualClock _clock = new();
        private readonly SimLinkNetwork _network;
        private ClientSession? _late;
        private long _frame;
        public BotMatch Match { get; }

        public Rig()
        {
            _network = new SimLinkNetwork(_clock, 8172, SimLinkProfile.Get("100"));
            Match = new BotMatch(new BotMatchSettings
            {
                Map = MapCatalog.TestBox, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes,
                Bots = [new BotSpec("Spy", BotTeam.Spy, () => new IdleBrain()), new BotSpec("Merc", BotTeam.Merc, () => new IdleBrain())],
            }, _network.Bind, "server", 0);
            Tick(600);
        }

        public (SPAWNDEFENSE Server, SPAWNDEFENSE Owner, SPAWNDEFENSE Observer) Merc()
        {
            var pawn = Assert.IsAssignableFrom<SPAWNDEFENSE>(Match.ServerController(Match.Bots[1])!.Pawn);
            return (pawn, Assert.IsAssignableFrom<SPAWNDEFENSE>(Match.Bots[1].Controller!.Pawn), See(Match.Bots[0].Session, pawn));
        }

        public SPAWNDEFENSE JoinLate(SPAWNDEFENSE pawn)
        {
            _late = new ClientSession(_network.Bind("late"), "server", _clock.NowMicroseconds,
                new ClientSettings { PlayerName = "Late", Gameplay = true, Maps = WalkerRig.Maps, Classes = WalkerRig.Classes },
                ownsTransport: true);
            Tick(360);
            Assert.Equal(EClientState.Joined, _late.State);
            return See(_late, pawn);
        }

        private static SPAWNDEFENSE See(ClientSession client, SPAWNDEFENSE pawn) =>
            Assert.IsAssignableFrom<SPAWNDEFENSE>(client.ActorChannels.Single(c => c.NetGuid == pawn.ActorId).Actor);

        public void Tick(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _clock.AdvanceTo(VirtualClock.TickToMicroseconds(++_frame, Sim.Hz));
                Match.Step(_clock.NowMicroseconds);
                _late?.Tick(_clock.NowMicroseconds);
            }
        }

        public void Dispose()
        {
            _late?.Dispose();
            Match.Dispose();
        }
    }
}
