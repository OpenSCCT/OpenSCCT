using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;

namespace OpenScct.Game.Svm;

// The network shape of the added merc guns of releases up to 0.8.172. No server or offline game spawns these classes.
// They stay registered so the protocol hash is unchanged, older servers that still hand them out can be joined, and
// older replays play. They have no model, sound or recoil of their own: each looks and sounds like an original gun.
// The only numbers kept are the ones the owner's machine needs to stay in step with such a server: the time between
// shots, the magazine and reserve, and the reload time (spec/additions/retired-weapons.md).

/// <summary>An added rifle or submachine gun received from an older server or replay.</summary>
public abstract class RetiredRifle : SWeaponDefense
{
    /// <summary>Replicated by older servers: the holder aims down the sights. Nothing reads it now.</summary>
    public bool AimRequested;

    private float _reloadSeconds;

    protected override void SetDefaults()
    {
        base.SetDefaults();
        bCanSnipe = false;
    }

    /// <summary>The server's numbers for this gun.</summary>
    protected void Follow(float interval, int magazine, int reserve, float reloadSeconds)
    {
        RateOfFire = interval;
        ClipAmmo = ClipMaxAmmo = magazine;
        Ammo = MaxAmmo = magazine + reserve;
        _reloadSeconds = reloadSeconds;
    }

    protected override float AuthoritativeReloadSeconds() => _reloadSeconds;

    /// <summary>The reload clip lasts as long as the server's reload.</summary>
    protected override float ReloadClipSeconds => AuthoritativeReloadSeconds();

    internal static UcClassInfo Gun<T>(string path) where T : RetiredRifle, new() =>
        new(path, typeof(T), SWeaponDefense.UcMeta.Class, (UcClassFlags)0x36u, null, 0, static () => new T(), [], [], [], null);

    internal static UcClassInfo DummyOf<T>(string path) where T : SWeaponDefenseDummy, new() =>
        new(path, typeof(T), SWeaponDefenseDummy.UcMeta.Class, (UcClassFlags)0x36u, null, 0, static () => new T(), [], [], [], null);
}

public sealed class M4A1S : RetiredRifle
{
    public static readonly UcClassInfo ClassInfo = Gun<M4A1S>("Svm.M4A1S");
    public override UcClassInfo GetUcClass() => ClassInfo;
    protected override void SetDefaults() { base.SetDefaults(); Follow(.09f, 20, 80, (103f / 30f) * .7f / 1.15f); }
    /// <summary>An empty magazine took longer.</summary>
    protected override float AuthoritativeReloadSeconds() =>
        ClipAmmo == 0 ? (125f / 30f) * .7f / 1.15f : base.AuthoritativeReloadSeconds();
}

public sealed class AK47 : RetiredRifle
{
    public static readonly UcClassInfo ClassInfo = Gun<AK47>("Svm.AK47");
    public override UcClassInfo GetUcClass() => ClassInfo;
    protected override void SetDefaults() { base.SetDefaults(); Follow(.1f, 20, 90, 2.8f); }
}

public sealed class Galil : RetiredRifle
{
    public static readonly UcClassInfo ClassInfo = Gun<Galil>("Svm.Galil");
    public override UcClassInfo GetUcClass() => ClassInfo;
    protected override void SetDefaults() { base.SetDefaults(); Follow(.09f, 20, 105, 3f); }
}

public sealed class Famas : RetiredRifle
{
    public static readonly UcClassInfo ClassInfo = Gun<Famas>("Svm.Famas");
    public override UcClassInfo GetUcClass() => ClassInfo;
    protected override void SetDefaults()
    {
        base.SetDefaults();
        Follow(.09f, 20, 100, 2.65f);
        ROFMode = SRateOfFireMode.ROF_Burst;
    }
}

public sealed class CompactSMG : RetiredRifle
{
    private static readonly SWeaponDefense_Uzi Uzi = new();
    public static readonly UcClassInfo ClassInfo = Gun<CompactSMG>("Svm.CompactSMG");
    public override UcClassInfo GetUcClass() => ClassInfo;
    protected override void SetDefaults()
    {
        base.SetDefaults();
        Follow(.077f, 20, 100, 2.05f);
        Mesh = Uzi.Mesh;
        Skins = [.. Uzi.Skins];
        AFirstShooSt = Uzi.AFirstShooSt;
        AFirstReloSt = Uzi.AFirstReloSt;
        FireSingleShotSound = Uzi.FireSingleShotSound;
        ReloadSound = Uzi.ReloadSound;
    }
}

public sealed class BoltRifle : RetiredRifle
{
    public static readonly UcClassInfo ClassInfo = Gun<BoltRifle>("Svm.BoltRifle");
    public override UcClassInfo GetUcClass() => ClassInfo;
    protected override void SetDefaults()
    {
        base.SetDefaults();
        Follow(1.05f, 5, 40, 3.1f);
        ROFMode = PreviousROFMode = SRateOfFireMode.ROF_Single;
    }
    public override void SwitchROF() { }
}

public sealed class DesignatedMarksman : RetiredRifle
{
    public static readonly UcClassInfo ClassInfo = Gun<DesignatedMarksman>("Svm.DesignatedMarksman");
    public override UcClassInfo GetUcClass() => ClassInfo;
    protected override void SetDefaults()
    {
        base.SetDefaults();
        Follow(.27f, 20, 60, 2.7f);
        ROFMode = PreviousROFMode = SRateOfFireMode.ROF_Single;
    }
    public override void SwitchROF() { }
}

/// <summary>The added shotgun. It reloads as the original shotgun does.</summary>
public sealed class PumpShotgun : SWeaponDefense_Shotgun
{
    public static readonly UcClassInfo ClassInfo = new("Svm.PumpShotgun", typeof(PumpShotgun), UcMeta.Class,
        (UcClassFlags)0x36u, null, 0, static () => new PumpShotgun(), [], [], [], null);
    public override UcClassInfo GetUcClass() => ClassInfo;
    protected override void SetDefaults()
    {
        base.SetDefaults();
        RateOfFire = .85f;
        ClipAmmo = ClipMaxAmmo = 6;
        Ammo = MaxAmmo = 50;
        ROFMode = PreviousROFMode = SRateOfFireMode.ROF_Single;
    }
}

public sealed class M4A1SDummy : SWeaponDefenseDummy
{
    public static readonly UcClassInfo ClassInfo = RetiredRifle.DummyOf<M4A1SDummy>("Svm.M4A1SDummy");
    public override UcClassInfo GetUcClass() => ClassInfo;
}

public sealed class AK47Dummy : SWeaponDefenseDummy
{
    public static readonly UcClassInfo ClassInfo = RetiredRifle.DummyOf<AK47Dummy>("Svm.AK47Dummy");
    public override UcClassInfo GetUcClass() => ClassInfo;
}

public sealed class GalilDummy : SWeaponDefenseDummy
{
    public static readonly UcClassInfo ClassInfo = RetiredRifle.DummyOf<GalilDummy>("Svm.GalilDummy");
    public override UcClassInfo GetUcClass() => ClassInfo;
}

public sealed class FamasDummy : SWeaponDefenseDummy
{
    public static readonly UcClassInfo ClassInfo = RetiredRifle.DummyOf<FamasDummy>("Svm.FamasDummy");
    public override UcClassInfo GetUcClass() => ClassInfo;
}

public sealed class BoltRifleDummy : SWeaponDefenseDummy
{
    public static readonly UcClassInfo ClassInfo = RetiredRifle.DummyOf<BoltRifleDummy>("Svm.BoltRifleDummy");
    public override UcClassInfo GetUcClass() => ClassInfo;
}

public sealed class DesignatedMarksmanDummy : SWeaponDefenseDummy
{
    public static readonly UcClassInfo ClassInfo = RetiredRifle.DummyOf<DesignatedMarksmanDummy>("Svm.DesignatedMarksmanDummy");
    public override UcClassInfo GetUcClass() => ClassInfo;
}

public sealed class CompactSMGDummy : SWeaponDefenseDummy
{
    private static readonly SWeaponDefenseDummy_Uzi Uzi = new();
    public static readonly UcClassInfo ClassInfo = RetiredRifle.DummyOf<CompactSMGDummy>("Svm.CompactSMGDummy");
    public override UcClassInfo GetUcClass() => ClassInfo;
    protected override void SetDefaults() { base.SetDefaults(); Mesh = Uzi.Mesh; }
}

public sealed class PumpShotgunDummy : SWeaponDefenseDummy_Shotgun
{
    public static readonly UcClassInfo ClassInfo = new("Svm.PumpShotgunDummy", typeof(PumpShotgunDummy), UcMeta.Class,
        (UcClassFlags)0x36u, null, 0, static () => new PumpShotgunDummy(), [], [], [], null);
    public override UcClassInfo GetUcClass() => ClassInfo;
}
