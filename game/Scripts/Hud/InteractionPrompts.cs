using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScctGame.Hud;

/// <summary>Picks the spy page's coop icon like the native driver (spec/objectives/team-interactions.md).</summary>
public static class InteractionPrompts
{
    private static readonly Name NAME_s_Hack_Use = new("s_Hack_Use");
    private static readonly Name NAME_s_Computer_Use = new("s_Computer_Use");

    /// <summary>
    /// The icon for a ready helper in reach (Move_coop2 to climb, Move_coop4 to be boosted), else for a spot where the
    /// player can offer a ladder (Move_coop) or a hoist (Move_coop3). None while hacking, in a tutorial or as a ready
    /// helper.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Spy HUD coop driver game 0x10b2db20: state names s_Hack_Use / s_Computer_Use, CurLevelIsTutorial, bReadyFor* bits 0x3, CheckIfCanInteractWithMate(mate, 1), Physics 1 + FUN_10ae6d40, Physics 9 + FUN_10ae5b50")]
    public static HudCoopIcon Coop(SPlayerController pc, SBasePawn? pawn)
    {
        if (pawn is null || pc.IsInState(NAME_s_Hack_Use) || pc.IsInState(NAME_s_Computer_Use) || pc.CoopTutorialLevel() ||
            pawn.bReadyForShortLadder || pawn.bReadyForHoistClimb)
        {
            return HudCoopIcon.None;
        }

        switch (pc.CheckIfCanInteractWithMate(out _, true))
        {
            case SPlayerController.CA_ShortLadder:
                return HudCoopIcon.ClimbMate;
            case SPlayerController.CA_HoistClimb:
                return HudCoopIcon.BoostedUp;
            case SPlayerController.CA_None:
                if (pawn.Physics == EPhysics.PHYS_Walking && pawn.CheckIfCanStartSHL(out _, out _))
                {
                    return HudCoopIcon.OfferLadder;
                }

                if (pawn.Physics == EPhysics.PHYS_Ledge && pawn.FindHoistClimbType() > 0)
                {
                    return HudCoopIcon.LedgeHoist;
                }

                return HudCoopIcon.None;
            default:
                return HudCoopIcon.None;
        }
    }
}
