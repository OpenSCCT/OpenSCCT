using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Provenance;
using K = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.SBase;

/// <summary>
/// SBase.SProjFlare: the merc's flare (spec/equipment/flare.md). It catches at the first wall it hits. The server
/// leaves a replicated SFlareEmitter there and every machine adds the burn mark.
/// </summary>
public partial class SProjFlare
{
    /// <summary>The launch sound and the flight trail (SFlareCourseEmitter), not on a dedicated server.</summary>
    [Uc("SBase.SProjFlare.PostBeginPlay", Sha1 = "5df98f1268f6036edefdb9daeb8533250a1d14ed")]
    [PortOf("uc:SBase.SProjFlare:PostBeginPlay", Spec = "spec/equipment/flare.md#rules")]
    protected override void PostBeginPlay()
    {
        base.PostBeginPlay();
        PlayLaunchSound(1f, K.FlareLaunchSoundRadius);
        if (Level.NetMode != ENetMode.NM_DedicatedServer)
        {
            CourseEmitter = Spawn<SFlareCourseEmitter>(this);
        }
    }

    /// <summary>
    /// HitWall (native, decoded game 0x10ae8be0): no bounce. On the server the wall takes damage and makes a noise. The
    /// flare then follows the wall and explodes at Location + ExploWallOut x HitNormal.
    /// </summary>
    [UcNative("ASProjFlare::HitWall", Exe = 0x10ae8be0)]
    [PortOf("nat:SBase.SProjGrenade.HitWall", Spec = "spec/equipment/flare.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "0x10ae8be0: bits 0x350 |= 2; Role == 4 -> Wall.TakeDamage (name 0x9e3) when Wall, Wall.MakeNoise(1.0) (0x3ca); Wall -> +0x358 BaseToFollow; Explode (0x3cb) at Location + ExploWallOut * HitNormal")]
    [Provenance(ProvenanceKind.Estimated, "The native calls MakeNoise on the wall without a null test; a wall-less hit makes no noise here")]
    protected override void HitWall(FVector HitNormal, Actor? Wall)
    {
        bAlreadyRebounded = true;
        if (Role == ENetRole.ROLE_Authority && Wall is not null)
        {
            Wall.eventTakeDamage(SvmMath.Trunc(Damage), Instigator, Location, Velocity.SafeNormal() * MomentumTransfer, MyDamageType);
            Wall.MakeNoise(K.FlareHitNoise);
        }

        if (Wall is not null)
        {
            BaseToFollow = Wall;
        }

        Explode(Location + (HitNormal * ExploWallOut), HitNormal);
    }

    /// <summary>
    /// ProcessTouch (native, decoded game 0x10ae8d90) for actors that block or are projectile targets (NativeTouch,
    /// game 0x10a31e80). The flare rebounds by ActorReboundFactor and loses its horizontal speed, so it drops off the
    /// actor. Its owner does not count before a rebound.
    /// </summary>
    [UcNative("ASProjFlare::ProcessTouch", Exe = 0x10ae8d90)]
    [PortOf("nat:Engine.Projectile.NativeTouch", Spec = "spec/equipment/flare.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "0x10ae8d90: skip when !(bits 0x350 & 2) && Owner != None && Owner == Other; V = (V - 2 (V.N) N) * ActorReboundFactor; V.X = V.Y = 0; ProjectileSpeed = |V|")]
    [Provenance(ProvenanceKind.Decoded, "execNativeTouch 0x10a31e80: ProcessTouch only when Other bits +0x2f0 & 0x20000 (bProjTarget) or & 0x4000 and 0x8000 (bBlockActors, bBlockPlayers)")]
    [Provenance(ProvenanceKind.Estimated, "The touch normal is not passed to Touch here: up off the top of the actor, else horizontal")]
    protected override void Touch(Actor Other)
    {
        if (!(Other.bProjTarget || (Other.bBlockActors && Other.bBlockPlayers)))
        {
            return;
        }

        if (!bAlreadyRebounded && Owner is not null && ReferenceEquals(Owner, Other))
        {
            return;
        }

        bool onTop = Location.Z >= Other.Location.Z + Other.CollisionHeight;
        FVector normal = onTop ? new FVector(0f, 0f, 1f) : new FVector(Location.X - Other.Location.X, Location.Y - Other.Location.Y, 0f).SafeNormal();
        FVector v = Velocity.MirrorByVector(normal) * ActorReboundFactor;
        Velocity = new FVector(0f, 0f, v.Z);
        ProjectileSpeed = Velocity.Size();
        SendDeflection(Other);
    }

    /// <summary>
    /// The flare catches: the server spawns the SFlareEmitter 15 uu out of the surface, riding BaseToFollow. Every
    /// machine leaves the burn mark.
    /// </summary>
    [Uc("SBase.SProjFlare.Explode", Sha1 = "1560c2ee89a7f533f51e55fd8cb032842f03a3a6")]
    [PortOf("uc:SBase.SProjFlare:Explode", Spec = "spec/equipment/flare.md#rules")]
    public override void Explode(FVector HitLocation, FVector HitNormal)
    {
        FVector at = HitLocation + (HitNormal.SafeNormal() * K.FlareStandOff);
        if (Role == ENetRole.ROLE_Authority)
        {
            SFlareEmitter? flare = Spawn<SFlareEmitter>(null, default, at, HitLocation.Rotation());
            flare?.SetBase(BaseToFollow);
            PlaySound(SoundExplode, ESoundSlot.SLOT_Misc, 1f, false, K.FlareExplodeSoundRadius, null, true);
        }

        if (!IsStandIn)
        {
            Spawn<SFlareBurnProjector>(null, default, at, (-HitNormal).Rotation());
            CourseEmitter?.Destroy();
        }

        EndCopy();
    }

    private protected override void Hide()
    {
        CourseEmitter?.Destroy();
        base.Hide();
    }

    private protected override void Show()
    {
        if (CourseEmitter is null or { bDeleteMe: true })
        {
            CourseEmitter = Spawn<SFlareCourseEmitter>(this);
        }

        base.Show();
    }

    protected override void Destroyed()
    {
        CourseEmitter?.Destroy();
        base.Destroyed();
    }
}
