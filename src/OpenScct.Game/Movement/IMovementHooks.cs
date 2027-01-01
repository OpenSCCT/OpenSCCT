using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Movement;

/// <summary>A weapon clip the merc's first-person weapon plays with a movement step (equipment spec).</summary>
public enum MovementWeaponClip
{
    Jump,
    Fall,
    Land,
    LandHigh,
}

/// <summary>
/// Calls from movement into camera, weapons, gadgets and combat. <see cref="MovementHooksLocal"/> is the default.
/// </summary>
public interface IMovementHooks
{
    /// <summary>SPlayerCam.SetMode on the controller's camera.</summary>
    void SetCameraMode(SPlayerController PC, ECamMode Mode);

    /// <summary>SPlayerCam.ActivateSmooth on the controller's camera.</summary>
    void CameraSmooth(SPlayerController PC, float Smooth);

    /// <summary>The merc weapon's movement clip (AnimateJump, AnimateFall, AnimateLand, AnimateLandHigh).</summary>
    void PlayWeaponClip(SPlayerController PC, MovementWeaponClip Clip);

    /// <summary>SBasePawn.SetWeaponLoaded (equipment spec). Local behaviour: WeaponLoaded = num.</summary>
    void SetWeaponLoaded(SBasePawn Pawn, int Num);

    /// <summary>SPlayerController.ServerSwitchLaser (merc laser and spy laser, equipment spec).</summary>
    void SwitchLaser(SPlayerController PC, bool On);

    /// <summary>The Use key's searches: grab, reanimate, elbow shot, DoInteraction. True stops the chain.</summary>
    bool UseSearch(SPlayerController PC, int Step, bool bCantRollCuzColl);

    void DiscardPickup(SPlayerController PC);

    /// <summary>SPlayerController.PlayAnimDeath (combat spec).</summary>
    void PlayAnimDeath(SPlayerController PC);

    /// <summary>SBasePawn.FootPrint (view and sound).</summary>
    void FootPrint(SBasePawn Pawn, bool bTrueIfLeftFoot);

    /// <summary>A pending quick gadget is launched (SA_QUICK_THROW and the gadget spec).</summary>
    void LaunchQuickGadget(SPlayerController PC);

    /// <summary>SPlayerController.performDropAttack of a falling player (drop attack spec).</summary>
    void PerformDropAttack(SPlayerController PC, SBasePawn PawnToAttack);

    /// <summary>SPlayerController.TellServerForDropAttack, the client's reliable drop-attack request.</summary>
    void TellServerForDropAttack(SPlayerController PC, SBasePawn PawnToAttack);

    /// <summary>SPlayerCam.AttachCamToBone on the controller's camera (the merc's head camera on a ladder).</summary>
    void AttachCameraToBone(SPlayerController PC, bool YesNo, Name BoneName, FVector Offset)
    {
    }
}

/// <summary>The <see cref="IMovementHooks"/> used when none is installed. Only SetWeaponLoaded does anything.</summary>
[Provenance(ProvenanceKind.Estimated, "Local stand-in for units of other areas")]
public sealed class MovementHooksLocal : IMovementHooks
{
    public static readonly MovementHooksLocal Instance = new();

    private MovementHooksLocal()
    {
    }

    public void SetCameraMode(SPlayerController PC, ECamMode Mode)
    {
    }

    public void CameraSmooth(SPlayerController PC, float Smooth)
    {
    }

    public void PlayWeaponClip(SPlayerController PC, MovementWeaponClip Clip)
    {
    }

    public void SetWeaponLoaded(SBasePawn Pawn, int Num) => Pawn.WeaponLoaded = (byte)Num;

    public void SwitchLaser(SPlayerController PC, bool On)
    {
    }

    public bool UseSearch(SPlayerController PC, int Step, bool bCantRollCuzColl) => false;

    public void DiscardPickup(SPlayerController PC)
    {
    }

    public void PlayAnimDeath(SPlayerController PC)
    {
    }

    public void FootPrint(SBasePawn Pawn, bool bTrueIfLeftFoot) => Pawn.FootPrint(bTrueIfLeftFoot);

    public void LaunchQuickGadget(SPlayerController PC)
    {
    }

    public void PerformDropAttack(SPlayerController PC, SBasePawn PawnToAttack)
    {
    }

    public void TellServerForDropAttack(SPlayerController PC, SBasePawn PawnToAttack)
    {
    }
}

/// <summary>
/// The movement layer of a level. Without it no player ticks and no pawn animates, which tests of other areas use.
/// </summary>
public sealed class MovementService
{
    public MovementService(IPawnAnimationSource? animations = null, IMovementHooks? hooks = null)
    {
        Animations = animations ?? PawnAnimationSource.Default;
        Hooks = hooks ?? MovementHooksLocal.Instance;
    }

    public IPawnAnimationSource Animations { get; }

    /// <summary>Calls into other areas.</summary>
    public IMovementHooks Hooks { get; set; }

    public static MovementService? Of(Actor actor) => actor.XLevel?.GetService<MovementService>();

    /// <summary>The hooks of an actor's level, or the local stand-in.</summary>
    public static IMovementHooks HooksOf(Actor actor) => Of(actor)?.Hooks ?? MovementHooksLocal.Instance;

    private readonly System.Collections.Generic.Dictionary<Name, PawnClip> _standIns = new();

    /// <summary>A short stand-in for a missing clip, so it still ends and raises AnimEnd.</summary>
    public PawnClip StandIn(Name Sequence, int Frames, float Fps)
    {
        if (!_standIns.TryGetValue(Sequence, out PawnClip? clip))
        {
            clip = new PawnClip(Sequence, Frames, Fps);
            _standIns[Sequence] = clip;
        }

        return clip;
    }
}
