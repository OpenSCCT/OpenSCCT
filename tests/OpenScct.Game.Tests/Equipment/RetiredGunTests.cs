using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.Combat;
using OpenScct.Game.Tests.Game;
using Xunit;

namespace OpenScct.Game.Tests.Equipment;

/// <summary>The merc has the three original guns. The added ones of earlier releases can only be asked for, never received.</summary>
public sealed class RetiredGunTests
{
    public static TheoryData<string> Retired => new(RetiredGuns.All.Select(g => g.ClassPath));

    private static (SPlayerController Owner, SBasePawn Pawn) Merc(string? teamGun = null)
    {
        var scene = new CombatScene(ENetMode.NM_ListenServer);
        var (owner, pawn) = scene.Player(false, FVector.Zero);
        owner.GameReplicationInfo = new GameReplicationInfo();
        var team = new STeamDefenseur();
        if (teamGun is not null) team.ClassWeapon = [new ClassRef(teamGun)];
        pawn.PlayerReplicationInfo!.Team = team;
        // The bypass for practice and unlocked equipment does not bring a gun back.
        pawn.PlayerReplicationInfo.SvmSidearmsUnrestricted = true;
        Loadouts.OpenGrant(pawn, EGameMode.GM_Multi);
        return (owner, pawn);
    }

    [Theory]
    [MemberData(nameof(Retired))]
    public void AnOlderClientsRequestGivesTheOriginalRifle(string gun)
    {
        var (owner, pawn) = Merc();
        // As 0.8.172 sends it: the class and the wanted attachments.
        owner.ReceiveCombatCall(new CombatCall(new Name("ServerSpawnWeapon"))
            { Target = pawn, Name1 = new Name(gun), Int1 = 10 }, FromOwner: true);
        Check(pawn, MercPrimarySelection.Rifle, 25, 100);
        Assert.Equal(0, pawn.PrimaryAttachmentMask);
    }

    [Theory]
    [InlineData(MercPrimarySelection.Rifle, 25, 100)]
    [InlineData(MercPrimarySelection.Uzi, 60, 300)]
    [InlineData(MercPrimarySelection.Shotgun, 6, 44)]
    public void EachOriginalGunIsGrantedWithItsOwnMagazineAndReserve(string gun, int magazine, int reserve)
    {
        var (_, pawn) = Merc();
        Loadouts.ServerSpawnWeapon(pawn, new ClassRef(gun));
        Check(pawn, gun, magazine, reserve);
        // A map that gives its mercs one gun gives that one for any request.
        (_, pawn) = Merc(gun);
        Loadouts.ServerSpawnWeapon(pawn, new ClassRef("Svm.M4A1S"));
        Check(pawn, gun, magazine, reserve);
    }

    /// <summary>Alternate Mode's gun switches: the server gives the rifle for a gun that is off, or the first allowed one when the rifle is off too.</summary>
    [Theory]
    [InlineData(MercPrimarySelection.Shotgun, 0b100, MercPrimarySelection.Rifle, 25, 100)]
    [InlineData(MercPrimarySelection.Shotgun, 0b101, MercPrimarySelection.Uzi, 60, 300)]
    [InlineData(MercPrimarySelection.Rifle, 0b011, MercPrimarySelection.Shotgun, 6, 44)]
    [InlineData(MercPrimarySelection.Uzi, 0b101, MercPrimarySelection.Uzi, 60, 300)]
    [InlineData(MercPrimarySelection.Uzi, 0b111, MercPrimarySelection.Rifle, 25, 100)] // All off: the rifle stays.
    [InlineData("Svm.M4A1S", 0b001, MercPrimarySelection.Uzi, 60, 300)]
    public void AGunTheHostSwitchedOffIsReplacedByTheServer(string asked, int off, string given, int magazine, int reserve)
    {
        var (owner, pawn) = Merc();
        var team = (STeamDefenseur)pawn.PlayerReplicationInfo!.Team!;
        team.WeaponsOff = (byte)off;
        // As a client that ignores the rule sends it.
        owner.ReceiveCombatCall(new CombatCall(new Name("ServerSpawnWeapon")) { Target = pawn, Name1 = new Name(asked) }, FromOwner: true);
        Check(pawn, given, magazine, reserve);
        Assert.Equal(given, MercPrimarySelection.Resolve(new ClassRef(asked), team).Path);
    }

    [Fact]
    public void TheGunSwitchesAreTheTeamsGuns() =>
        Assert.Equal(new STeamDefenseur().ClassWeapon.Select(g => g.Path), MercPrimarySelection.Guns);

    private static void Check(SBasePawn pawn, string gun, int magazine, int reserve)
    {
        var issued = Assert.IsAssignableFrom<SWeaponDefense>(pawn.MyWeapon);
        Assert.Equal(gun, issued.GetUcClass().Path);
        Assert.Equal((magazine, magazine, magazine + reserve, magazine + reserve), (issued.ClipAmmo, issued.ClipMaxAmmo, issued.Ammo, issued.MaxAmmo));
        // 0.8.172 clients take the laser from this bit.
        Assert.Equal(1, issued.AttachmentMask);
        Assert.False(pawn.GearGrantWeapon);
    }

    [Theory]
    [InlineData(null, MercPrimarySelection.Rifle)]
    [InlineData("svm.compactsmg", MercPrimarySelection.Rifle)]
    [InlineData(" Svm.PumpShotgun ", MercPrimarySelection.Rifle)]
    [InlineData(MercPrimarySelection.Uzi, MercPrimarySelection.Uzi)]
    [InlineData("MyMod.Crossbow", "MyMod.Crossbow")]
    public void ASavedRetiredGunIsReadAsTheOriginalRifle(string? saved, string expected) =>
        Assert.Equal(expected, MercPrimarySelection.SavedPreference(saved));

    /// <summary>What the owner's machine must agree on with a 0.8.172 server that hands one out.</summary>
    [Theory]
    [InlineData("Svm.M4A1S", .09f, 20, 100)]
    [InlineData("Svm.AK47", .1f, 20, 110)]
    [InlineData("Svm.Galil", .09f, 20, 125)]
    [InlineData("Svm.Famas", .09f, 20, 120)]
    [InlineData("Svm.CompactSMG", .077f, 20, 120)]
    [InlineData("Svm.PumpShotgun", .85f, 6, 50)]
    [InlineData("Svm.BoltRifle", 1.05f, 5, 45)]
    [InlineData("Svm.DesignatedMarksman", .27f, 20, 80)]
    public void ARetiredGunFromAnOlderServerKeepsThatServersNumbersAndLooksLikeAnOriginalGun(string path, float interval, int magazine, int ammo)
    {
        var gun = Assert.IsAssignableFrom<SWeaponDefense>(OpenScct.Game.Devices.DeviceClasses.Index.Find(path)!.Create());
        Assert.Equal((interval, magazine, magazine, ammo, ammo), (gun.RateOfFire, gun.ClipAmmo, gun.ClipMaxAmmo, gun.Ammo, gun.MaxAmmo));
        SWeaponDefense[] originals = [new SWeaponDefense(), new SWeaponDefense_Uzi(), new SWeaponDefense_Shotgun()];
        Assert.Contains(originals, o => o.Mesh == gun.Mesh && o.FireSingleShotSound == gun.FireSingleShotSound);
        Assert.False(gun.bCanSnipe);
    }

    [Fact]
    public void WeaponProgressFollowsThePlayerAndWeaponAcrossRoundSnapshots()
    {
        var scene = new CombatScene(ENetMode.NM_ListenServer);
        var (first, _) = scene.Player(false, FVector.Zero);
        var (other, _) = scene.Player(false, new FVector(200, 0, 0));
        const string m4 = "Svm.M4A1S";
        string pistol = RetiredSidearms.All[4].CarryId;
        for (int kill = 0; kill < 20; kill++) WeaponCareer.RecordKill(first, m4);
        WeaponCareer.RecordKill(first, pistol);
        WeaponCareer.RecordKill(other, MercPrimarySelection.Uzi);

        var saved = first.WeaponProgress.Snapshot();
        first.WeaponProgress = new WeaponCareer(saved);
        saved[WeaponCareerCounters.IndexOf(m4)] = 0;
        Assert.Equal(20, WeaponCareer.GetKills(first, m4));
        Assert.Equal(1, WeaponCareer.GetKills(first, pistol));
        Assert.Equal(0, WeaponCareer.GetKills(first, MercPrimarySelection.Uzi));
        Assert.Equal(0, WeaponCareer.GetKills(other, m4));
        Assert.Equal(1, WeaponCareer.GetKills(other, MercPrimarySelection.Uzi));
    }

    [Theory]
    [InlineData(SDamageType.SDTBase, CombatDeathCause.Smg, 0, 1)]
    [InlineData(SDamageType.SDamage_Explosion, CombatDeathCause.FragGrenade, 0, 0)]
    [InlineData(SDamageType.SDTBase, CombatDeathCause.Smg, 1, 0)]
    public void OnlyEnemyBulletKillsCreditTheGunThatActuallyHit(SDamageType damage, CombatDeathCause cause, int victimTeam, int expected)
    {
        var (world, players) = DeathLivesRespawnTests.Match(MatchLifecycleTests.SteeEStory,
            "?Name=Merc?Team=1", $"?Name=Other?Team={victimTeam}", "?Name=Spy?Team=0");
        var killer = players[0];
        var victim = players[1];
        var actor = Assert.IsAssignableFrom<SBasePawn>(killer.Pawn);
        var body = Assert.IsAssignableFrom<SBasePawn>(victim.Pawn);
        body.LastBulletWeapon = world.Level.SpawnActor(new SWeaponDefense_Uzi(), actor.Location, default, actor, actor);
        using var shot = CombatDeathContext.Push(new(cause));
        world.Game.Killed(killer, victim, body, damage);
        Assert.Equal(expected, WeaponCareer.GetKills(killer, MercPrimarySelection.Uzi));
        Assert.Equal(0, WeaponCareer.GetKills(killer, MercPrimarySelection.Rifle));
    }
}
