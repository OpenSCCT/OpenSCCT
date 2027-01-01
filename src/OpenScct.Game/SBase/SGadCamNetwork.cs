using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

/// <summary>SBase.SGadCamNetwork: the merc's CamNet (spec/equipment/camera-network-gadget.md rule 1).</summary>
public partial class SGadCamNetwork
{
    /// <summary>OpenSCCT: without a network camera the gadget does nothing and the HUD crosses it out.</summary>
    public bool HasNetwork => SCamNetwork.FindFirstCamera(XLevel) is not null;

    /// <summary>A walking, unperturbed merc asks for the first camera and waits. Nothing on a tutorial map.</summary>
    [Uc("SBase.SGadCamNetwork.Use", Sha1 = "0e5864c28b552eeb2786598a7c4193f5645e8c6f")]
    [PortOf("uc:SBase.SGadCamNetwork:Use", Spec = "spec/equipment/camera-network-gadget.md#rules")]
    public override void Use(float Value)
    {
        if (GadgetWorld.CurLevelIsTutorial(this))
        {
            return;
        }

        // OpenSCCT: without a network camera the original still enters the wait state and the merc stays frozen in it.
        if (!HasNetwork)
        {
            return;
        }

        if (OwnerPawn is { Physics: EPhysics.PHYS_Walking } pawn && pawn.Controller is SPlayerController pc && !pc.IsHudPerturbed)
        {
            pc.eventChangeState(pawn.bIsCrouched ? GadgetStates.s_UseObject_CamNetworkCrWaitForServer : GadgetStates.s_UseObject_CamNetworkStWaitForServer);
            pc.UseCamNetwork(0);
        }

        base.Use(Value);
    }
}
