using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.Objectives;
using OpenScct.Provenance;
using K = OpenScct.Game.Objectives.K;

namespace OpenScct.Game.SBase;

// A client walks to a panel, hold switch or terminal as soon as Use is released. The server's order for the same walk
// comes a round trip later and only confirms it.
public partial class SPlayerController
{
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: how long a walk goes on without the server's answer, longer than any playable round trip")]
    private const float UseWalkAnswerTimeout = 2f;

    [Provenance(ProvenanceKind.Decoded, "SBase.SWeaponAttaque.AnimateUnDrawWeapon: the stance while the gun is put away")]
    private const byte HolsteringStance = 4;

    private Name _startedUseWalk;
    private float _useWalkAnswerDue;

    private bool InUseSequence => StateNode is
        s_Hack_GoTo or s_Hack_Enter or s_Hack_Use or
        s_Maintain_GoTo or s_Maintain_Enter or s_Maintain_Use or
        s_Computer_GoTo or s_Computer_Enter or s_Computer_Use;

    /// <summary>Client: starts the walk the server will order when it accepts the use of <paramref name="entry"/>.</summary>
    internal void StartUseWalk(SInteractObject? entry)
    {
        Name walk = UseWalkOf(entry);
        if (walk.IsNone)
        {
            return;
        }

        _startedUseWalk = walk;
        _useWalkAnswerDue = Level.TimeSeconds + UseWalkAnswerTimeout;
        GotoState(walk);
    }

    private static Name UseWalkOf(SInteractObject? entry) => entry switch
    {
        SComputerInteraction => K.s_Computer_GoTo,
        STriggerInteraction { Owner: SBasicGamePlayObject { iAttenteAvantActivation: not 0 } } => default,
        STriggerInteraction { bHackable: true } => K.s_Hack_GoTo,
        STriggerInteraction { bMaintain: true } => K.s_Maintain_GoTo,
        _ => default,
    };

    /// <summary>
    /// True when the server's order is the answer to a walk this client started: the walk itself confirms it, and a
    /// walking state refuses it. Any other order, such as a hit, is followed as usual.
    /// </summary>
    private bool TakeUseWalkAnswer(Name state)
    {
        Name started = _startedUseWalk;
        _startedUseWalk = default;
        if (started.IsNone || state == started)
        {
            return !started.IsNone;
        }

        bool armed = state == MovementStateNames.s_PlayerWalkingSt2H || state == MovementStateNames.s_PlayerWalkingCr2H;
        bool unarmed = state == MovementStateNames.s_PlayerWalkingSt0H || state == MovementStateNames.s_PlayerWalkingCr0H;
        if (!InUseSequence || (!armed && !unarmed))
        {
            return false;
        }

        StopUseWalk();
        // The walk put the gun away. The walking states draw it again on this request.
        bForceFireMode |= armed && SBPawn is { WeaponLoaded: 0 };
        return true;
    }

    private void CheckUseWalkTimeout()
    {
        if (!_startedUseWalk.IsNone && Level.TimeSeconds > _useWalkAnswerDue)
        {
            _startedUseWalk = default;
            StopUseWalk();
        }
    }

    /// <summary>Gives up the walk to a use spot and stands where the pawn is now.</summary>
    private void StopUseWalk()
    {
        if (SBPawn is not { } pawn)
        {
            return;
        }

        // Leaving a repositioning normally snaps the server's pawn to its destination. A cancelled one must stop
        // here, even when a correction already restored walking physics on the owner.
        if (pawn.Physics == EPhysics.PHYS_Repositionnal)
        {
            pawn.ChangeEnumAction(SBasePawn.SA_EXIT_REPOS);
        }

        if (pawn is { WeaponLoaded: HolsteringStance, MyWeapon: SWeaponAttaque gun })
        {
            gun.AnimateQuickUnDrawWeapon();
        }

        pawn.vVandammePos = pawn.Location;
        pawn.SetInfoForVandamme(pawn.Rotation.Vector());
        GotoWaitingState();
    }
}
