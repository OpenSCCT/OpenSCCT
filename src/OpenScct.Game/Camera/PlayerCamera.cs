using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Camera;

/// <summary>
/// The controller's camera actor (SpawnCamCtrl, camera.md rule 8.1). Spawned on first use, because a client's
/// controller arrives by replication before it is the local player.
/// </summary>
public static class PlayerCamera
{
    /// <summary>
    /// The camera of a player, spawned when needed for a local viewport. Null for others without one.
    /// </summary>
    [PortOf("uc:SBase.SPlayerController:SpawnCamCtrl", Spec = "spec/native/camera.md#8-script-side-splayercam-and-splayercontroller")]
    [Provenance(ProvenanceKind.Estimated, "Spawned on first use for the local viewport player instead of in PostBeginPlay on every machine")]
    public static SPlayerCam? Of(SPlayerController PC)
    {
        if (PC.m_camera is { bDeleteMe: false } camera)
        {
            return camera;
        }

        if (PC.bDeleteMe || PC.Player is not UViewport || PC.Level.NetMode == ENetMode.NM_DedicatedServer)
        {
            return null;
        }

        SPlayerCam? spawned = PC.XLevel.SpawnActor(new SPlayerCam(), PC.Location, PC.Rotation, PC);
        if (spawned is not null)
        {
            spawned.m_EPC = PC;
            PC.m_camera = spawned;
        }

        return spawned;
    }
}
