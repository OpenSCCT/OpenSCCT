using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.AI;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The sounds of a vision mode change (spec/equipment/vision-goggles.md rule 8), played by the owner's controller: the
// switch once, the loop until the next change.
public partial class SGoggle
{
    [Provenance(ProvenanceKind.Decoded, "SGoggle.Activate: the vision mode sounds")]
    private static readonly AssetRef VisionStartSound = new("Armes_impacts.Gadgets.VisionRUN_1");

    private static readonly AssetRef VisionSwitchSound = new("Armes_impacts.Gadgets.VisionSWIT_1");
    private static readonly AssetRef ThermalLoopSound = new("Armes_impacts.Gadgets.JUMloop");
    private static readonly AssetRef NightLoopSound = new("Armes_impacts.Gadgets.VisionNight_loop");
    private static readonly AssetRef EmfLoopSound = new("Armes_impacts.Gadgets.Emf_fond");
    private static readonly AssetRef MotionInOutSound = new("Armes_impacts.Gadgets.Hud_EMF_motion_In_Out");

    [Provenance(ProvenanceKind.Decoded, "SGoggle.Activate: PlaySound(..., 1.0, , 20.0)")]
    public const float VisionSoundRadius = 20f;

    /// <summary>
    /// Replaces the mode loops with the new mode's sounds: thermal 36, night 34, motion tracking 37, EMF 38. The normal
    /// view (5) is silent. Only the owner hears them (<see cref="OwnerHearsVision"/>).
    /// </summary>
    [PortOf("uc:SBase.SGoggle:Activate", Spec = "spec/equipment/vision-goggles.md#rules")]
    public void PlayVisionSounds()
    {
        if (Owner is not PlayerController pc || !OwnerHearsVision(pc))
        {
            return;
        }

        pc.StopSound(ThermalLoopSound);
        pc.StopSound(NightLoopSound);
        pc.StopSound(EmfLoopSound);
        switch (CurrentMode)
        {
            case REN_ThermalVision:
                Play(pc, VisionStartSound, ESoundSlot.SLOT_Interface);
                Play(pc, VisionSwitchSound, ESoundSlot.SLOT_None);
                Play(pc, ThermalLoopSound, ESoundSlot.SLOT_Misc);
                break;
            case REN_NightVision:
                Play(pc, VisionSwitchSound, ESoundSlot.SLOT_Interface);
                Play(pc, VisionStartSound, ESoundSlot.SLOT_None);
                Play(pc, NightLoopSound, ESoundSlot.SLOT_Misc);
                break;
            case REN_MotionTrackingVision:
                Play(pc, MotionInOutSound, ESoundSlot.SLOT_Interface);
                Play(pc, NightLoopSound, ESoundSlot.SLOT_Misc);
                break;
            case REN_EMFVision:
                Play(pc, MotionInOutSound, ESoundSlot.SLOT_Interface);
                Play(pc, EmfLoopSound, ESoundSlot.SLOT_Misc);
                break;
        }
    }

    /// <summary>
    /// False for a bot. Goggles are heard on the owner's machine only (vision-goggles.md rule 1, audio.md rule 4). A
    /// bot plays in the server world, which would relay its 2D sounds to nearby players at full volume.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "SGoggle is client-only; Activate plays on the owner's controller (a client's sounds stay local)")]
    public static bool OwnerHearsVision(PlayerController? pc) => pc is not null && pc.Player is not AiViewport;

    private static void Play(PlayerController pc, AssetRef sound, ESoundSlot slot) =>
        pc.PlaySound(sound, slot, 1f, false, VisionSoundRadius);
}
