using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Movement;
using OpenScct.Physics.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// SBase.SPlayerController as the SCCT natives see it (docs/PHYSICS.md, pawn movement API): the fields the physics
// writes, handed out by reference, and the events it raises (the dispatchers live with the movement functions).
public partial class SPlayerController : ISPlayerControllerPhysics
{
    ref float ISPlayerControllerPhysics.fZMaxFalling => ref fZMaxFalling;

    ref float ISPlayerControllerPhysics.fLastTimeOnAMover => ref fLastTimeOnAMover;

    bool ISPlayerControllerPhysics.bTestBackFeetGrab => bTestBackFeetGrab;

    float ISPlayerControllerPhysics.fDistanceForContextualJump => fDistanceForContextualJump;

    public interface IStickyBlast
    {
        void StickyBlast(SPlayerController self, Actor? Other);
    }

    /// <summary>
    /// The walking or falling physics found a sticky-skinned pawn to land on (drop-attack.md rule 13): the state's
    /// version, nothing in the states that ignore it (the blast states), else the global StickyBlast.
    /// </summary>
    public void eventStickyBlast(Actor? Other)
    {
        if (StateNode is IStickyBlast s)
        {
            s.StickyBlast(this, Other);
            return;
        }

        if (Combat.CombatStateEvents.Lookup(this, "StickyBlast", out _) != Combat.CombatStateEvents.StateFunction.Ignored)
        {
            StickyBlast(Other);
        }
    }

    /// <summary>UE2 Controller.MayFall: nothing in this game (no bot path following).</summary>
    public void eventMayFall()
    {
    }

    private static readonly Name PNAME_ClientStopRM = new("ClientStopRM");

    /// <summary>
    /// The server found no room on top for a pull-up: the spy is back on the ledge on both machines. The original sends
    /// this too, and its client ignores it.
    /// </summary>
    [Uc("SBase.SPlayerController.ClientStopRM", Sha1 = "23aff4eecf0e2e62053f2e78cf6e28d2d332361e")]
    [PortOf("uc:SBase.SPlayerController:ClientStopRM", Spec = "spec/native/physics-rootmotion-repositioning.md#bservertestrootmotionaction-vmove-yaw-server")]
    public void eventClientStopRM(int TheAction)
    {
        if (!IsRemotePlayer)
        {
            HangAgain();
        }
        else if (StateNode is OnLedge or TopLedge)
        {
            InvalidateOwnerStateAcknowledgement();
            eventMirrorState(MovementStateNames.OnLedge);
            CombatNet.ClientCall(this, new CombatCall(PNAME_ClientStopRM) { Int1 = TheAction });
        }
    }

    /// <summary>The owner stops the climb clip and returns to where it began.</summary>
    private void HangAgain()
    {
        if (StateNode is not OnLedge || SBPawn is not { } pawn)
        {
            return;
        }

        FVector hang = pawn.vLocationBeforeRM;
        int yaw = pawn.rRotBeforeRM;
        pawn.ChangeEnumAction(SBasePawn.SA_ONLEDGE);
        MovementNatives.FarMoveActor(pawn, hang);
        pawn.Rotation = new FRotator(0, yaw, 0);
    }
}
