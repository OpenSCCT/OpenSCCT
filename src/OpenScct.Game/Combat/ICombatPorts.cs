using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Combat;

/// <summary>
/// Calls from combat into code other areas own, mostly movement. <see cref="CombatPortsLocal"/> is the default.
/// </summary>
public interface ICombatPorts
{
    /// <summary>SBasePawn.ChangeEnumAction: queues pawn action <paramref name="Action"/> (an SA_* constant).</summary>
    void ChangeEnumAction(SBasePawn Pawn, int Action, bool Forced);

    /// <summary>GotoWaitingState: back to the walking state that matches side, stance and weapon.</summary>
    void GotoWaitingState(SPlayerController PC);

    /// <summary>Pawn.EyePosition: the eye offset from the pawn location, with a merc's view bob.</summary>
    FVector EyePosition(Pawn Pawn);

    /// <summary>CanBeGrabbed of states combat does not own (spec/combat/spy-grab.md, evidence).</summary>
    bool CanBeGrabbed(SPlayerController PC);

    /// <summary>The global, walking and jump CanBeElbowShocked of states the combat port does not own.</summary>
    bool CanBeElbowShocked(SPlayerController PC);

    /// <summary>The global CanBeDropAttacked of states the combat port does not own.</summary>
    bool CanBeDropAttacked(SPlayerController PC);

    /// <summary>SPlayerController.ComputeCrouchOrRoll: the crouch and roll buttons while input is free.</summary>
    void ComputeCrouchOrRoll(SPlayerController PC);

    /// <summary>True when a crouched pawn has room to stand up (the uncrouch test of the movement natives).</summary>
    bool CanUncrouch(SBasePawn Pawn);

    /// <summary>SBasePawn.SetInfoForVandamme: starts PHYS_Repositionnal. Raises TopSynchro on arrival.</summary>
    void SetInfoForVandamme(SBasePawn Pawn, FVector Position, FRotator Rotation);

    /// <summary>SBasePawn.ChooseDeathAnimation (native 1405): the death direction for a momentum.</summary>
    EDeathDirection ChooseDeathAnimation(SBasePawn Pawn, FVector Momentum);

    /// <summary>True when the pawn's animation channel <paramref name="Channel"/> plays a clip.</summary>
    bool IsAnimating(SBasePawn Pawn, int Channel);

    /// <summary>The clip on the pawn's animation channel, or None.</summary>
    Name AnimSequence(SBasePawn Pawn, int Channel);

    /// <summary>The normalised frame (0 to 1) of the pawn's animation channel (GetAnimParams).</summary>
    float AnimFrame(SBasePawn Pawn, int Channel);

    /// <summary>The world placement of a bone (GetBoneCoords), for the weapon FX bones.</summary>
    FCoords BoneCoords(Actor Actor, Name Bone);

    /// <summary>SPlayerController.ResetZones (movement): clears the GE zone search state.</summary>
    void ResetZones(SPlayerController PC);
}

/// <summary>
/// The <see cref="ICombatPorts"/> used when none is installed. It also sets the downed flags of the KO actions.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "Local stand-in for units of other areas")]
public sealed class CombatPortsLocal : ICombatPorts
{
    public static readonly CombatPortsLocal Instance = new();

    private CombatPortsLocal()
    {
    }

    public void ChangeEnumAction(SBasePawn Pawn, int Action, bool Forced)
    {
        Pawn.ChangeEnumAction(Action, Forced);
        // The owner and received batches apply these flags through ExecuteAction. A server-only state entry needs them
        // without playing the remote owner's animation a second time.
        if (Pawn.Controller is null || Pawn.Controller.RemoteRole == ENetRole.ROLE_AutonomousProxy)
            CombatNatives.ApplyActionFlags(Pawn, Action);
    }

    public void GotoWaitingState(SPlayerController PC) => PC.GotoState(CombatNatives.WaitingStateFor(PC));

    public FVector EyePosition(Pawn Pawn) => new(0f, 0f, Pawn.EyeHeight);

    public bool CanBeGrabbed(SPlayerController PC) => CombatDispatch.DefaultCanBeGrabbed(PC.GetStateName());

    public bool CanBeElbowShocked(SPlayerController PC) =>
        CombatDispatch.DefaultCanBeElbowShocked(PC.GetStateName(), PC.SBPawn?.bStickyShocking ?? false);

    public bool CanBeDropAttacked(SPlayerController PC) => CombatDispatch.DefaultCanBeDropAttacked(PC.GetStateName());

    public void ComputeCrouchOrRoll(SPlayerController PC) => PC.ComputeCrouchOrRoll();

    public bool CanUncrouch(SBasePawn Pawn) => Pawn.CanUnCrouch();

    public void SetInfoForVandamme(SBasePawn Pawn, FVector Position, FRotator Rotation)
    {
        Pawn.vVandammePos = Position;
        Pawn.vWallJumpDir = Rotation.Vector();
    }

    public EDeathDirection ChooseDeathAnimation(SBasePawn Pawn, FVector Momentum) =>
        CombatNatives.ChooseDeathAnimation(Pawn, Momentum);

    public bool IsAnimating(SBasePawn Pawn, int Channel) => Pawn.PawnAnim.IsAnimating(Channel);

    public Name AnimSequence(SBasePawn Pawn, int Channel) => Pawn.PawnAnim[Channel].Sequence;

    public float AnimFrame(SBasePawn Pawn, int Channel) => Pawn.PawnAnim[Channel].Frame;

    public FCoords BoneCoords(Actor Actor, Name Bone) => CombatNatives.EstimatedBoneCoords(Actor);

    public void ResetZones(SPlayerController PC)
    {
    }
}

public static class CombatServices
{
    /// <summary>The level's combat ports, or the local stand-in.</summary>
    public static ICombatPorts Ports(Actor actor) => actor.XLevel?.GetService<ICombatPorts>() ?? CombatPortsLocal.Instance;

    /// <summary>The level's combat network, or the null one (every player is on this machine).</summary>
    public static ICombatNet Net(Actor actor) => actor.XLevel?.GetService<ICombatNet>() ?? NullCombatNet.Instance;

    /// <summary>The level's hit zone resolver, or the collision trace with the estimated pills.</summary>
    public static IHitZones HitZones(Actor actor) => actor.XLevel?.GetService<IHitZones>() ?? TraceHitZones.Instance;
}
