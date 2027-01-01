using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// DetectedByMarqueurSpy, the native that puts a spy mark on a pawn or takes it off
// (spec/objectives/team-interactions.md, unspy mate).
public partial class SBasePawn
{
    /// <summary>
    /// Marks this pawn for <paramref name="Team"/> and holds the mark, or releases it. A release backdates fTimeSpy, so
    /// the pawn's tick ends the mark at once with its usual message.
    /// </summary>
    [UcNative("ASBasePawn::execDetectedByMarqueurSpy", Exe = 0x10AE70C0)]
    [PortOf("nat:SBase.SBasePawn.DetectedByMarqueurSpy", Spec = "spec/objectives/team-interactions.md#unspy-mate")]
    [Provenance(ProvenanceKind.Decoded, "Game execDetectedByMarqueurSpy 0x10ae70c0; bits from local/reflect (bSpyBulletOn 0xaf4 bit 0, bForceSpied 0xaf0 bit 3, bCanListenSpyBulletedGuy 0xc38 bit 2)")]
    public void DetectedByMarqueurSpy(int Team, bool bActivate)
    {
        using var clock = WorldEventTime();
        if (bActivate)
        {
            bSpyBulletOn = true;
            bForceSpied = true;
            foreach (SPlayerController pc in XLevel.AllActors<SPlayerController>())
            {
                if (pc.SPawnType != SPawnType)
                {
                    pc.bCanListenSpyBulletedGuy = true;
                }
            }

            iTeamSpying = Team;
            fTimeSpy = Level.TimeSeconds;
            PawnVision.SetEMF(this);
            return;
        }

        if (!bSpyBulletOn)
        {
            return;
        }

        bForceSpied = false;
        bSpyBulletOn = false;
        bool anyMarked = false;
        foreach (SBasePawn pawn in GadgetWorld.Pawns(XLevel))
        {
            if (pawn.SPawnType == SPawnType && pawn.bSpyBulletOn)
            {
                anyMarked = true;
                break;
            }
        }

        if (!anyMarked)
        {
            foreach (SPlayerController pc in XLevel.AllActors<SPlayerController>())
            {
                if (pc.SPawnType != SPawnType)
                {
                    pc.bCanListenSpyBulletedGuy = false;
                }
            }
        }

        // OtherTeamCantHearMe is not ported. The voice port reads bSpyBulletOn itself (OpenScct.Net VoiceRoster).
        fTimeSpy = Level.TimeSeconds - TimeSpyBullet;
    }
}
