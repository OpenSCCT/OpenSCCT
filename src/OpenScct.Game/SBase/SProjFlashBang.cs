using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Provenance;
using K = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.SBase;

/// <summary>
/// SBase.SProjFlashBang: the spy's flash-bang (spec/equipment/flash-bang.md). It goes off on the fuse, on touching a
/// pawn other than its thrower, or at the first hit when quick-launched. Mercs in Range who face it with a clear line
/// are flashed.
/// </summary>
public partial class SProjFlashBang
{
    /// <summary>The launch sound, unless quick-launched. The trail (SSmokeLaunchEmitter) is a view effect.</summary>
    [Uc("SBase.SProjFlashBang.PostBeginPlay", Sha1 = "53403a48337c491ec68a8e19cf204ee5481d528a")]
    [PortOf("uc:SBase.SProjFlashBang:PostBeginPlay", Spec = "spec/equipment/flash-bang.md#rules")]
    protected override void PostBeginPlay()
    {
        base.PostBeginPlay();
        if (QuickLaunch)
        {
            return;
        }

        PlaySound(SoundLaunch, ESoundSlot.SLOT_None, 1f, false, K.GrenadeSoundRadius);
    }

    /// <summary>
    /// HitWall (native, decoded game 0x10ab8760): an aimed grenade bounces. A quick-launched one goes off at its first
    /// hit, floors included.
    /// </summary>
    [UcNative("ASProjFlashBang::HitWall", Exe = 0x10ab8760)]
    [PortOf("nat:SBase.SProjGrenade.HitWall", Spec = "spec/equipment/grenade-throw.md#rules")]
    protected override void HitWall(FVector HitNormal, Actor? Wall)
    {
        if (!QuickLaunchPop())
        {
            base.HitWall(HitNormal, Wall);
        }
    }

    /// <summary>
    /// ProcessTouch (native, decoded game 0x10ab87b0): a pawn other than the thrower sets it off on the server, 100 uu
    /// back along its flight.
    /// </summary>
    [UcNative("ASProjFlashBang::ProcessTouch", Exe = 0x10ab87b0)]
    [PortOf("nat:Engine.Projectile.NativeTouch", Spec = "spec/equipment/flash-bang.md#rules")]
    protected override void Touch(Actor Other) =>
        PawnTouchPop(Other, Location - (Velocity.SafeNormal() * K.FlashTouchPullBack));

    /// <summary>
    /// Explode (native, decoded game 0x10ab83d0): flashes each merc player in Range who sees it (zero-damage SDTFlash),
    /// plays the bang for everyone and leaves the SFlashBang flare. As in the native, the flare is turned to the
    /// rotator of the HitLocation vector.
    /// </summary>
    [UcNative("ASProjFlashBang::Explode", Exe = 0x10ab83d0)]
    [PortOf("nat:Engine.Projectile.Explode", Spec = "spec/equipment/flash-bang.md#rules")]
    public override void Explode(FVector HitLocation, FVector HitNormal)
    {
        SmokeLaunchEmitter = null;
        float range = Range;
        foreach (SPlayerController pc in XLevel.AllActors<SPlayerController>())
        {
            if (pc.bDeleteMe || pc.SPawnType != PawnType.SPAWNDEFENSE || pc.SBPawn is not { bDeleteMe: false } merc)
            {
                continue;
            }

            if (!((merc.Location - Location).Size() < range))
            {
                continue;
            }

            if (FlashSeenBy(pc, merc))
            {
                pc.PawnTakeDamage(0, Instigator, Location, FVector.Zero, SDamageType.SDTFlash, 0, PercentDamageRefillable);
            }
        }

        PlaySound(SoundExplode, ESoundSlot.SLOT_Misc, K.FlashSoundVolume, false, K.FlashSoundRadius);
        XLevel.SpawnActor(new SFlashBang(), HitLocation, HitLocation.Rotation(), Owner, Instigator);
        Destroy();
    }

    /// <summary>The server's facing and sight test of one merc (Explode, game 0x10ab8512 to 0x10ab8637).</summary>
    private bool FlashSeenBy(SPlayerController PC, SBasePawn Merc)
    {
        FVector eye = Merc.Location + new FVector(0f, 0f, Merc.EyeHeight) + Merc.WalkBob;
        FVector toFlash = (Location - eye).SafeNormal();
        if (!((Merc.Rotation.Vector() | toFlash) > PC.DES_fSeuilFlashBang_Cos))
        {
            return false;
        }

        return !Equipment.GadgetWorld.Line(Merc, Merc.Location, Location, (OpenScct.Physics.Collision.ETraceFlags)K.FlashSightFlags, out _);
    }
}
