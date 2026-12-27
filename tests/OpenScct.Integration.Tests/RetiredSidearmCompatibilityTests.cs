using System.Linq;
using OpenScct.Bots;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using OpenScct.Server.Online;
using Xunit;

namespace OpenScct.Integration.Tests;

/// <summary>Playing with releases up to 0.8.172, whose servers could hand out carried pistols (spec/additions/merc-sidearms.md).</summary>
public sealed class RetiredSidearmCompatibilityTests
{
    private sealed class IdleBrain : BotBrain
    {
        public override BotInput Think(BotContext context) => BotInput.Idle;
    }

    /// <summary>0.8.172 and this release join each other only while this value is the same. A deliberate change of the
    /// network layout updates it, and says which releases can no longer join.</summary>
    [Fact]
    public void TheNetworkLayoutIsStillThatOfRelease08172() =>
        Assert.Equal(0xE6C45B859F3BD207UL, NetClasses.Create().ComputeProtocolHash());

    [Fact]
    public void HostedRulesAlwaysSayThatThereAreNoPistols()
    {
        // An older client reads a missing option as "on", so the rule is always written.
        Assert.Contains("?SvmSidearms=0", new LobbySetup().ToGameOptions(2));
        Assert.Contains("?SvmSidearms=0", new LobbySetup { Rifles = true }.ToGameOptions(2));
        LobbySetup old = LobbySetup.FromOptions("?MapName=ClubE?SvmRifles=0?SvmSidearms=1");
        Assert.False(old.ExtraWeapons);
        Assert.Contains("?SvmSidearms=0", old.ToGameOptions(2));
    }

    [Fact]
    public void AnOlderClientsPistolRequestIsRefusedAndItsMercKeepsHisGunAndGadgets()
    {
        using var rig = new Rig();
        var (pawn, owner, _) = rig.Merc();
        var authority = (SPlayerController)pawn.Controller!;
        authority.GameReplicationInfo!.RiflesEnabled = true;
        pawn.PlayerReplicationInfo!.SvmSidearmsUnrestricted = true;
        PawnInventory.DeleteAllInventory(pawn);
        Loadouts.OpenGrant(pawn, EGameMode.GM_Multi);
        Loadouts.ServerSpawnWeapon(owner, new ClassRef(MercPrimarySelection.Uzi));
        foreach (var pistol in RetiredSidearms.All) Loadouts.ServerSpawnInventory(owner, new ClassRef(pistol.CarryId), WeaponAttachments.RedDot);
        rig.Tick(120);
        foreach (var view in new[] { pawn, owner })
        {
            Assert.Null(view.SidearmWeapon);
            Assert.Equal(0, view.ActiveWeaponSlot);
            Assert.IsType<OpenScct.Game.Svm.CompactSMG>(view.MyWeapon);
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
