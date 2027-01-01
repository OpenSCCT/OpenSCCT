using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;
using K = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.SBase;

/// <summary>
/// SBase.SProjFrag: the merc's frag grenade (spec/equipment/frag-grenade.md), which explodes once, 2 s after the throw.
/// Players take damage through their controller's PawnTakeDamage. Their own TakeDamage is empty.
/// </summary>
public partial class SProjFrag
{
    /// <summary>Kill credit survives the thrower's pawn being removed before the fuse expires.</summary>
    public PlayerReplicationInfo? ThrowerStatsOwner { get; private set; }

    /// <summary>
    /// As in Reloaded (spec/native/reloaded-hooks.md, "Grenades"), the frag collides with actors only from its second
    /// tick on, so it cannot go off against a player standing against the thrower. The script and the retail game leave
    /// the collision on.
    /// </summary>
    public SProjFrag()
    {
        bCollideActors = TimerCounter != 0f;
    }

    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x1001a940 -> 0x1001a8e0 in SProjFrag's Tick slot (game 0x10bfac14): bCollideActors = TimerCounter != 0, then the original Tick")]
    protected override void NativeTick(float DeltaSeconds)
    {
        bCollideActors = TimerCounter != 0f;
        base.NativeTick(DeltaSeconds);
    }

    /// <summary>The launch sound; the trail emitter is a view effect.</summary>
    [Uc("SBase.SProjFrag.PostBeginPlay", Sha1 = "91b7047a3fea44a33f4f28b61ee84ed41f95e96d")]
    [PortOf("uc:SBase.SProjFrag:PostBeginPlay", Spec = "spec/equipment/frag-grenade.md#rules")]
    protected override void PostBeginPlay()
    {
        base.PostBeginPlay();
        ThrowerStatsOwner = Instigator?.PlayerReplicationInfo ?? (Owner as Pawn)?.PlayerReplicationInfo;
        PlaySound(SoundLaunch, ESoundSlot.SLOT_None, null, false, K.GrenadeSoundRadius);
    }

    /// <summary>Explode (native 0x10ab4780, spec/native/natives2-damage.md rule 4), once.</summary>
    [UcNative("ASProjFrag::Explode", Exe = 0x10ab4780)]
    [PortOf("nat:Engine.Projectile.Explode", Spec = "spec/equipment/frag-grenade.md#rules")]
    [PortOf("eng:ASProjFrag::Explode", Spec = "spec/native/natives2-damage.md#rules")]
    public override void Explode(FVector HitLocation, FVector HitNormal)
    {
        if (bExploding)
        {
            return;
        }

        FragLaunchEmitter?.Destroy();
        FragLaunchEmitter = null;
        NotifyNoise(K.FragNoise);
        PlaySound(SoundExplode, ESoundSlot.SLOT_None, 1f, false, K.FragSoundRadius);
        XLevel.Spawn<SGrenadeExplosion>(HitLocation, HitLocation.Rotation(), null, Instigator);
        Pawn? instigator = Owner as SBasePawn;
        bExploding = true;
        GadgetBlast.Run(new GadgetBlast.Blast(this, Location, Location, Range, true, Damage, Range, fDistForBlast,
            SDamageType.SDamage_Explosion, SDamageType.SDTBase, SDamageType.SDamage_Explosion, PercentDamageRefillable, ShakeRange,
            instigator, false));
        Destroy();
    }

    /// <summary>The damage at distance <paramref name="d"/>: Damage falling linearly to 0 at Range.</summary>
    [Provenance(ProvenanceKind.Decoded, "natives2-damage.md rule 4: int((1 - dist / Range) Damage), Damage when Range is 0")]
    public int DamageAt(float d) => Range == 0 ? Damage : d >= Range ? 0 : SvmMath.Trunc(Damage * (1f - d / Range));
}
