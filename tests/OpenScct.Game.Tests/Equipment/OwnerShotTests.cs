using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Game.Tests.Combat;
using Xunit;

namespace OpenScct.Game.Tests.Equipment;

/// <summary>A modified client's shots: rate, burst count, spread, muzzle and sounds are the server's to decide.</summary>
public sealed class OwnerShotTests
{
    /// <summary>Keeps every bullet's start and end.</summary>
    private sealed class RecordingHitZones : IHitZones
    {
        public readonly List<(FVector Start, FVector End)> Shots = new();

        public BoneTraceResult TraceBone(Actor Source, FVector TraceEnd, FVector TraceStart, bool bTraceActors)
        {
            Shots.Add((TraceStart, TraceEnd));
            return default;
        }
    }

    private static (CombatScene Scene, SPlayerController PC, SBasePawn Pawn, T Gun, RecordingHitZones Hits) Rig<T>(bool spy, T gun)
        where T : SWeapon
    {
        var scene = new CombatScene(ENetMode.NM_ListenServer);
        var hits = new RecordingHitZones();
        scene.Level.SetService<IHitZones>(hits);
        scene.Level.SetService<ICombatNet>(new RecordingCombatNet());
        (SPlayerController pc, SBasePawn pawn) = scene.Player(spy, new FVector(0f, 0f, 100f));
        T given = scene.Give(gun, pawn);
        given.Controller = pc;
        given.GiveTo(pawn);
        if (spy) pawn.WeaponLoaded = 2;
        pc.Player = new SimNetConnection();
        return (scene, pc, pawn, given, hits);
    }

    private static void Rifle(SPlayerController pc, SWeapon gun, int shot, float stamp, int inARow = 1) =>
        pc.ReceiveCombatCall(new CombatCall(new Name("ServerFireWeapon")) { Target = gun, Int1 = inARow, Int2 = shot, Float1 = stamp }, true);

    private static void Pistol(SPlayerController pc, SWeapon gun, int shot, FVector at, FRotator aim = default) =>
        pc.ReceiveCombatCall(new CombatCall(new Name("ServerFireWeaponWithLocation")) { Target = gun, Int1 = shot, Vector1 = at, Rotation = aim }, true);

    [Fact]
    public void AnIdleSpellCannotBeSpentAsAMagazineInOneTick()
    {
        var (scene, pc, _, gun, _) = Rig(false, new SWeaponDefense());
        int clip = gun.ClipAmmo;
        Rifle(pc, gun, 1, 10f);
        scene.Run(6f);
        for (int i = 0; i < 24; i++)
            Rifle(pc, gun, 2 + i, 10.2f + i * gun.RateOfFire);
        Assert.InRange(clip - gun.ClipAmmo, 2, 8);
    }

    [Fact]
    public void SteadyFireInJitteredBatchesIsNeverRefused()
    {
        var (scene, pc, _, gun, _) = Rig(false, new SWeaponDefense());
        gun.ClipAmmo = gun.Ammo = 200;
        int shot = 0;
        for (int round = 0; round < 20; round++)
        {
            // Three shots leave 0.2 s apart and arrive together, up to 0.4 s late.
            scene.Run(3f * gun.RateOfFire);
            for (int i = 0; i < 3; i++, shot++)
                Rifle(pc, gun, shot + 1, 10f + shot * gun.RateOfFire);
        }

        Assert.Equal(200 - shot, gun.ClipAmmo);
    }

    [Fact]
    public void TheServerCountsTheBurst()
    {
        var (scene, pc, _, gun, _) = Rig(false, new SWeaponDefense());
        for (int i = 0; i < 6; i++)
        {
            Rifle(pc, gun, i + 1, 10f + i * gun.RateOfFire, inARow: -500);
            Assert.InRange(gun.BulletInARow, i, i + 1);
            scene.Run(gun.RateOfFire);
        }

        // A pause closes the spread again, so an honest first shot stays a first shot.
        scene.Run(2f);
        Rifle(pc, gun, 7, 14f, inARow: 1);
        Assert.Equal(1, gun.BulletInARow);
    }

    [Fact]
    public void AnHonestBurstCountStands()
    {
        var (scene, pc, _, gun, _) = Rig(false, new SWeaponDefense());
        for (int i = 0; i < 8; i++)
        {
            Rifle(pc, gun, i + 1, 10f + i * gun.RateOfFire, inARow: i + 1);
            Assert.Equal(i + 1, gun.BulletInARow);
            scene.Run(gun.RateOfFire);
        }
    }

    [Theory]
    [InlineData(65536)]
    [InlineData(-65536)]
    [InlineData(65536 * 700)]
    public void AYawTurnedAWholeCircleGivesTheSameSpread(int turn) =>
        Assert.Equal(ShotSpread.Unit(5, 1234, ShotSpread.Merc, 0), ShotSpread.Unit(5, 1234 + turn, ShotSpread.Merc, 0));

    [Fact]
    public void AnUndefinedRateOfFireModeIsIgnored()
    {
        var (_, pc, _, gun, _) = Rig(false, new SWeaponDefense());
        SRateOfFireMode before = gun.ROFMode;
        pc.ReceiveCombatCall(new CombatCall(new Name("ServerSetROF")) { Target = gun, Int1 = 77 }, true);
        Assert.Equal(before, gun.ROFMode);
    }

    [Fact]
    public void ThePistolFiresNoFasterThanItsBatteryAndAPlayersFinger()
    {
        var (scene, pc, pawn, gun, hits) = Rig(true, new SStickyShocker());
        for (int i = 0; i < 40; i++)
            Pistol(pc, gun, i + 1, pawn.Location);
        Assert.InRange(hits.Shots.Count, 6, 9);

        hits.Shots.Clear();
        for (int i = 0; i < 100; i++)
        {
            scene.Run(0.1f);
            Pistol(pc, gun, 41 + i, pawn.Location);
        }

        // 10 s of refill is worth 4 shots, 6 at the rate of the server's copy.
        Assert.InRange(hits.Shots.Count, 4, 7);
    }

    [Fact]
    public void AFullBatteryOfFastHonestClicksAllCount()
    {
        var (scene, pc, pawn, gun, hits) = Rig(true, new SStickyShocker());
        for (int i = 0; i < 6; i++)
        {
            Pistol(pc, gun, i + 1, pawn.Location);
            scene.Run(0.12f);
        }

        Assert.Equal(6, hits.Shots.Count);
    }

    [Fact]
    public void AHolsteredPistolDoesNotFire()
    {
        var (scene, pc, pawn, gun, hits) = Rig(true, new SStickyShocker());
        scene.Run(0.2f);
        pawn.WeaponLoaded = 0;
        pawn.bWeaponTransit = false;
        Pistol(pc, gun, 1, pawn.Location);
        Assert.Single(hits.Shots); // The shot crossed the holstering.
        scene.Run(1.5f);
        pc.GotoState(new Name("s_ZipLine"));
        Pistol(pc, gun, 2, pawn.Location);
        Assert.Single(hits.Shots);
        Assert.Equal(1, gun.ShotCounter); // A refused shot takes no number.

        // Once he may hold it again, the server takes the pistol out with the shot and catches up with his count.
        pc.GotoState(new Name("s_PlayerWalking"));
        Pistol(pc, gun, 3, pawn.Location);
        Assert.Equal(2, hits.Shots.Count);
        Assert.NotEqual(0, pawn.WeaponLoaded);
        Assert.Equal(3, gun.ShotCounter);
    }

    [Fact]
    public void AShotStartsAtTheHandWhateverTheClientClaims()
    {
        var (_, pc, pawn, gun, hits) = Rig(true, new SStickyShocker());
        FVector hand = CombatServices.Ports(gun).BoneCoords(gun, SWeaponDefense.FxBone).Origin;
        FVector claimed = hand + new FVector(20f, 0f, 0f);
        Pistol(pc, gun, 1, claimed);
        Pistol(pc, gun, 2, hand + new FVector(0f, 200f, 0f));
        FVector lead = SWeaponAttaque.GetAxesAndLocation(default, default, out _, out _, out _);
        Assert.True(FVector.Dist(hits.Shots[0].Start, claimed + lead) < 0.1f);
        Assert.True(FVector.Dist(hits.Shots[1].Start, hand + lead) < 0.1f);
        _ = pawn;
    }

    [Fact]
    public void AShotCannotStartBehindAWallFromTheHand()
    {
        var (scene, pc, _, gun, hits) = Rig(true, new SStickyShocker());
        FVector hand = CombatServices.Ports(gun).BoneCoords(gun, SWeaponDefense.FxBone).Origin;
        GadgetKit.Walls(scene, GadgetKit.WallAt(hand.X + 10f));
        FVector lead = SWeaponAttaque.GetAxesAndLocation(default, default, out _, out _, out _);
        Pistol(pc, gun, 1, hand + new FVector(40f, 0f, 0f));
        Assert.True(FVector.Dist(hits.Shots.Single().Start, hand + lead) < 0.1f);
    }

    [Fact]
    public void AfterASkippedNumberTheNextShotsHaveNoChosenSpread()
    {
        // The same numbers give the same rays. After a skip the random stream takes over, though every shot counts.
        List<FVector> Ends(params int[] numbers)
        {
            var (scene, pc, _, gun, hits) = Rig(false, new SWeaponDefense());
            gun.MinDispersion = gun.MaxDispersion = 400f;
            foreach (int n in numbers)
            {
                pc.ReceiveCombatCall(new CombatCall(new Name("ServerFireWeapon")) { Target = gun, Int2 = n, Float1 = scene.World.Level.WorldTimeSeconds }, true);
                scene.Run(gun.RateOfFire + 0.02f);
            }

            Assert.Equal(numbers.Length, hits.Shots.Count);
            Assert.Equal(numbers[^1], gun.ShotCounter);
            return hits.Shots.ConvertAll(s => s.End);
        }

        List<FVector> honest = Ends(1, 2, 3, 4);
        List<FVector> skipped = Ends(1, 3, 4);
        Assert.Equal(honest[0], skipped[0]);
        Assert.NotEqual(honest[2], skipped[1]);
        Assert.NotEqual(honest[3], skipped[2]);
    }

    [Fact]
    public void AnOwnerMayOnlyAskForHisWeaponsOwnSoundsAtTheirOwnRange()
    {
        var (scene, pc, _, gun, _) = Rig(false, new SWeaponDefense());
        void Sound(AssetRef sound, int radius) => pc.ReceiveCombatCall(new CombatCall(new Name("ServerSound"))
            { Target = gun, Bool1 = true, Name1 = new Name(sound.Path), Int1 = 3, Int2 = radius }, true);
        IEnumerable<SimEvent> Played() => scene.World.Events.Current.ToArray().Where(e => e.Kind == SimEventKind.PlaySound);
        Sound(new AssetRef("Sound_Persos.onomatopees.RA_onoPaf"), 100000);
        Assert.Empty(Played());
        Sound(gun.ReloadSound, 100000);
        SimEvent played = Assert.Single(Played());
        Assert.Equal(new Name(gun.ReloadSound.Path), played.What);
        for (int i = 0; i < 200; i++) Sound(gun.ReloadSound, 60);
        Assert.InRange(Played().Count(), 2, 20);
    }
}
