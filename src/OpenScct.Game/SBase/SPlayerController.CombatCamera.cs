using OpenScct.Core;
using OpenScct.Game.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The head camera of the combat states, raised as CombatFx.HeadCamera and applied like the ladder's camera.
public partial class SPlayerController
{
    /// <summary>
    /// m_camera.AttachCamToBone(<paramref name="On"/>, 'B Head', <paramref name="Offset"/>). Detaching also clears
    /// bFirstPersonWithPawn. The original's HUD clears that after every frame (SHud.PostRender).
    /// </summary>
    [PortOf("uc:SBase.SPlayerCam:AttachCamToBone", Spec = "spec/native/camera.md#8-script-side-splayercam-and-splayercontroller")]
    [Provenance(ProvenanceKind.Estimated, "bFirstPersonWithPawn cleared on detach in place of SHud.PostRender's per-frame clear")]
    internal void CombatHeadCamera(bool On, FVector Offset)
    {
        MovementService.HooksOf(this).AttachCameraToBone(this, On, On ? MovementK.MercLadderCameraBone : default, On ? Offset : default);
        if (!On)
        {
            bFirstPersonWithPawn = false;
        }
    }
}
