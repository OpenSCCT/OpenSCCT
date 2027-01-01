using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.Devices;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;
using K = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.SBase;

/// <summary>SBase.SGadGrenLauncher: the smoke, chaff and frag grenades (spec/equipment/grenade-throw.md).</summary>
public partial class SGadGrenLauncher
{
    private static readonly Name CNAME_s_FullReloading = new("s_FullReloading");
    private static readonly Name CNAME_s_Reloading = new("s_Reloading");
    private static readonly Name CNAME_s_FireGrenade = new("s_FireGrenade");
    private static readonly Name CNAME_s_ElbowShocking = new("s_ElbowShocking");
    private static readonly Name CNAME_ThrowGren = new("ThrowGren");
    private static readonly Name CNAME_ThrowRefused = new("ThrowRefused");

    private SProjGrenade? _standIn;

    private SProjGrenade? _projectileDefaults;

    /// <summary>The class defaults of ProjectileClass (its ProjectileSpeed sets the throw force).</summary>
    public SProjGrenade? ProjectileDefaults =>
        _projectileDefaults ??= PawnInventory.IndexOf(this).Find(ProjectileClass)?.Create() as SProjGrenade;

    /// <summary>The aimed throw (rule 3). The force grows with the charge <paramref name="Value"/>.</summary>
    [Uc("SBase.SGadGrenLauncher.Use", Sha1 = "b66192a150a031e7ad2bc1790385c0b053623384")]
    [PortOf("uc:SBase.SGadGrenLauncher:Use", Spec = "spec/equipment/grenade-throw.md#rules")]
    public override void Use(float Value)
    {
        SBasePawn? pawn = OwnerPawn;
        if (pawn?.MyWeapon is { } weapon && (weapon.IsInState(CNAME_s_FullReloading) || weapon.IsInState(CNAME_s_Reloading) ||
            weapon.IsInState(CNAME_s_FireGrenade) || weapon.IsInState(CNAME_s_ElbowShocking)))
        {
            return;
        }

        float speed = ProjectileDefaults?.ProjectileSpeed ?? 0f;
        if (!TryUseGren(WeaponRules.ThrowForce(Value, speed))) return;
        if (pawn?.Controller is SPlayerController pc)
        {
            pc.Vibration_Gadget(K.GadgetRumble);
        }

        if (pawn?.MyWeapon is SWeaponDefense rifle)
        {
            rifle.GotoState(CNAME_s_FireGrenade);
        }
    }

    /// <summary>UseGren (native 1312, game 0x10aa03e0): launches from the weapon's FX bone along the aim.</summary>
    [UcNative("ASGadGrenLauncher::execUseGren", Exe = 0x10aa03e0)]
    [Uc("SBase.SGadGrenLauncher.UseGren", Sha1 = "d3377d08be628f09813bfb5c77d1e045ac92db93")]
    [PortOf("nat:SBase.SGadGrenLauncher.UseGren", Spec = "spec/equipment/grenade-throw.md#rules")]
    public void UseGren(int Force) => TryUseGren(Force);

    private bool TryUseGren(int Force)
    {
        // Decoded at game 0x10aa03e0. The throw starts at the weapon's FX bone: 40 uu along the aim for a merc
        // (MyDesiredRotation), 10 uu along the bone for a spy.
        if (OwnerPawn is not { WeaponLoaded: not 0 } pawn || pawn.MyWeapon is not { } weapon)
        {
            return false;
        }

        // Then this gadget's own refire time and the charge. The clock starts here.
        if (Level.TimeSeconds - LastUsed < RefireRate)
        {
            return false;
        }

        if (Charge < 1 && Charge != K.UnlimitedCharge && !GadgetWorld.CurLevelIsTutorial(this))
        {
            pawn.PlaySound(SND_EmptyCharge, ESoundSlot.SLOT_Misc, null, false, K.EmptyChargeRadius);
            return false;
        }

        LastUsed = Level.TimeSeconds;

        // A player merc's FX bone at the release, 80 uu behind the aimed rifle's (measured, grenade-throw.md rule 4a).
        FCoords fx = pawn.SPawnType == PawnType.SPAWNDEFENSE && pawn.Controller is SPlayerController thrower
            ? CombatNatives.MercThrowFxCoords(pawn, thrower.MyDesiredRotation)
            : CombatServices.Ports(this).BoneCoords(weapon, SWeaponDefense.FxBone);
        FRotator rotation;
        FVector origin;
        if (pawn.SPawnType == PawnType.SPAWNDEFENSE)
        {
            rotation = pawn.Controller is SPlayerController pc ? pc.MyDesiredRotation : pawn.Rotation;
            origin = fx.Origin + (rotation.Vector() * K.MercThrowForward);
        }
        else
        {
            rotation = fx.XAxis.Rotation();
            origin = fx.Origin + (rotation.Vector() * K.SpyThrowForward);
        }

        ThrowGren(Force, origin, rotation, false);
        return true;
    }

    /// <summary>
    /// QuickUse (native 1313, game 0x10aa0660): the spy's quick launch at the feet, from 10 uu under B R Hand, or 5 uu
    /// above the weapon's FX bone when a 15 uu box does not fit. Nothing is thrown without a weapon. The force is -200
    /// while the throw clip runs, else 20. No merc grenade has CanQuickLaunch.
    /// </summary>
    [UcNative("ASGadGrenLauncher::execQuickUse", Exe = 0x10aa0660)]
    [Uc("SBase.SGadGrenLauncher.QuickUse", Sha1 = "067d5096f219c64b53bb1c7d5e3754285b565a47")]
    [PortOf("nat:SBase.SGadGrenLauncher.QuickUse", Spec = "spec/equipment/grenade-throw.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "execQuickUse game 0x10aa0660; the B R Hand placement is estimated (K.QuickThrowHand*), the simulation has no skeleton")]
    public override void QuickUse()
    {
        if (!CanQuickLaunch || Level.TimeSeconds - LastUsed < RefireRate)
        {
            return;
        }

        if (Charge < 1 && Charge != K.UnlimitedCharge && !GadgetWorld.CurLevelIsTutorial(this))
        {
            return;
        }

        LastUsed = Level.TimeSeconds;
        if (OwnerPawn is not { } pawn)
        {
            return;
        }

        if (pawn.SPawnType != PawnType.SPAWNOFFENSE)
        {
            if (pawn.MyWeapon is not { } rifle)
            {
                return;
            }

            FRotator desired = pawn.Controller is SPlayerController pc ? pc.MyDesiredRotation : pawn.Rotation;
            FVector fxOrigin = CombatServices.Ports(this).BoneCoords(rifle, SWeaponDefense.FxBone).Origin;
            ThrowGren(K.QuickThrowForceMerc, fxOrigin + new FVector(0f, 0f, K.QuickThrowFxRaise),
                new FRotator(K.QuickThrowPitch, desired.Yaw, desired.Roll), true);
            return;
        }

        FCoords yawFrame = FCoords.FromRotator(new FRotator(0, pawn.Rotation.Yaw, 0));
        FVector hand = pawn.Location + (yawFrame.XAxis * K.QuickThrowHandForward) + (yawFrame.YAxis * K.QuickThrowHandRight) +
            (yawFrame.ZAxis * K.QuickThrowHandUp);
        FVector origin = new(hand.X, hand.Y, hand.Z - K.QuickThrowHandDrop);
        if (QuickThrowBlocked(pawn, origin))
        {
            if (pawn.MyWeapon is not { } weapon)
            {
                return;
            }

            origin = CombatServices.Ports(this).BoneCoords(weapon, SWeaponDefense.FxBone).Origin + new FVector(0f, 0f, K.QuickThrowFxRaise);
        }

        int force = pawn.bQuickGadgetHasBegun ? K.QuickThrowForce : K.QuickThrowForceNoClip;
        ThrowGren(force, origin, new FRotator(K.QuickThrowPitch, pawn.Rotation.Yaw, 0), true);
    }

    /// <summary>True when a 15 uu box swept from the pawn to the start point hits something.</summary>
    [Provenance(ProvenanceKind.Decoded, "execQuickUse game 0x10aa07ae: SingleLineCheck(pawn, start, Location, 0x86, 15) and Time < 1")]
    private static bool QuickThrowBlocked(SBasePawn pawn, FVector start)
    {
        if (GadgetWorld.Collision(pawn) is not { } world)
        {
            return false;
        }

        var extent = new FVector(K.QuickThrowClearExtent, K.QuickThrowClearExtent, K.QuickThrowClearExtent);
        return world.LineCheck(out OpenScct.Physics.Collision.FCheckResult hit, pawn, start, pawn.Location, extent, (OpenScct.Physics.Collision.ETraceFlags)K.QuickThrowClearFlags) &&
            hit.bHit && hit.Time < 1f;
    }

    /// <summary>
    /// ThrowGren (native 1314, reliable owner to server). A local throw is rounded the way a remote one arrives (whole
    /// units, rotation cut to its high byte), as Reloaded does.
    /// </summary>
    [UcNative("ASGadGrenLauncher::execThrowGren")]
    [Uc("SBase.SGadGrenLauncher.ThrowGren", Sha1 = "6f9846bba34405fe33069725f223579c183677d3")]
    [PortOf("nat:SBase.SGadGrenLauncher.ThrowGren", Spec = "spec/equipment/grenade-throw.md#rules")]
    [PortOf("rl:SBase.SGadGrenLauncher.ThrowGren", Spec = "spec/native/net-reloaded.md#rules")]
    public void ThrowGren(int Force, FVector Origin, FRotator Rotation, bool bQuickLaunch)
    {
        if (Role < ENetRole.ROLE_Authority && OwnerPawn?.Controller is PlayerController pc)
        {
            CombatServices.Net(this).ServerCall(pc, new CombatCall(CNAME_ThrowGren)
            {
                Target = this,
                Int1 = Force,
                Vector1 = Origin,
                Rotation = Rotation,
                Bool1 = bQuickLaunch,
            });
            _standIn = SpawnGrenade(Force, Origin, Rotation, bQuickLaunch);
            _standIn?.BecomeStandIn();
            return;
        }

        if (SpawnGrenade(Force, Origin, Rotation, bQuickLaunch) is { LaunchEffect.IsNone: false } grenade)
        {
            DeviceClasses.Spawn(this, grenade.LaunchEffect, OwnerPawn, default, grenade.Location, grenade.Rotation);
        }

        DecCharge();
        LastUsed = Level.TimeSeconds;
    }

    private SProjGrenade? SpawnGrenade(int Force, FVector Origin, FRotator Rotation, bool bQuickLaunch)
    {
        var origin = new FVector(SvmMath.Round(Origin.X), SvmMath.Round(Origin.Y), SvmMath.Round(Origin.Z));
        var rotation = new FRotator(Rotation.Pitch & 0xFF00, Rotation.Yaw & 0xFF00, Rotation.Roll & 0xFF00);
        if (DeviceClasses.Spawn(this, ProjectileClass, OwnerPawn, default, origin, rotation) is not SProjGrenade grenade)
        {
            return null;
        }

        grenade.Instigator = OwnerPawn;
        grenade.QuickLaunch = bQuickLaunch;
        grenade.Launch(Force, bQuickLaunch);
        return grenade;
    }

    /// <summary>Client: the server refused the last throw.</summary>
    internal void ThrowRefused()
    {
        _standIn?.Destroy();
        _standIn = null;
    }

    private void TellThrowRefused()
    {
        if (OwnerPawn?.Controller is PlayerController { IsRemotePlayer: true } thrower)
        {
            CombatServices.Net(this).ClientCall(thrower, new CombatCall(CNAME_ThrowRefused) { Target = this });
        }
    }

    /// <summary>
    /// Checks a throw sent by the owner's machine (spec/equipment/grenade-throw.md, "Server checks"). A start the
    /// thrower cannot reach is replaced with the server's own.
    /// </summary>
    public void ServerThrowGren(int Force, FVector Origin, FRotator Rotation, bool bQuickLaunch)
    {
        // The owner's charge can lag behind a queued click. Spend only charges the server still has, or rapid throws
        // spawn extra grenades and drive Charge negative.
        if (OwnerPawn is not { } pawn || (bQuickLaunch && !CanQuickLaunch))
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.GadgetState);
            TellThrowRefused();
            return;
        }

        if (!TakeOwnerUse(needsCharge: Charge != K.UnlimitedCharge))
        {
            TellThrowRefused();
            return;
        }

        int least = bQuickLaunch ? K.QuickThrowForce : 0;
        int most = bQuickLaunch ? K.QuickThrowForceNoClip : ProjectileDefaults is { } thrown ? WeaponRules.ThrowForce(1f, thrown.ProjectileSpeed) : int.MaxValue;
        int force = System.Math.Clamp(Force, least, System.Math.Max(least, most));
        if (force != Force)
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.GadgetState);
        }

        // A player pressed against a wall holds the grenade a little inside it, so start on the player's side.
        float far = OwnerCallGuard.Reach(pawn, Origin);
        FVector step = (OwnerCallGuard.Eye(pawn) - Origin) * 0.25f;
        for (int i = 0; i < 3 && far <= K.OwnerThrowReach && !OwnerCallGuard.Sees(pawn, Origin); i++)
        {
            Origin += step;
        }

        if (far > K.OwnerThrowReach || !OwnerCallGuard.Sees(pawn, Origin))
        {
            OwnerCallGuard.Refuse(this, OwnerCheck.GadgetMuzzle);
            Origin = OwnerCallGuard.Eye(pawn);
        }
        else
        {
            XLevel.GetService<IOwnerCallWatch>()?.Measured(OwnerCheck.GadgetMuzzle, far);
        }

        ThrowGren(force, Origin, Rotation, bQuickLaunch);
    }
}
