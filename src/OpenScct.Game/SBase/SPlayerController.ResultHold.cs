using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using K = OpenScct.Game.GameFlow.K;

namespace OpenScct.Game.SBase;

// OpenSCCT: a pause between a round-deciding death and the result (spec/game/end-of-round.md rules 23 to 25). Winner,
// reason and clock are fixed at once, as in the original.
public partial class SPlayerController
{
    private static readonly Name NAME_DeadBody = new("s_Dead");

    /// <summary>The server: the round is over. The player enters GameEnded once their death has played.</summary>
    internal bool bEndsAfterDeath;

    private SBasePawn? _diedBody;
    private float _diedDate;
    private float _resultDate;

    /// <summary>The body started to die on this machine (kept once per pawn).</summary>
    private void NoteDeath()
    {
        if (SBPawn is { } body && !ReferenceEquals(body, _diedBody))
        {
            _diedBody = body;
            _diedDate = Level.TimeSeconds;
        }
    }

    /// <summary>The server: dead but not yet in s_Dead. Entering GameEnded now would freeze the body.</summary>
    internal bool DeathStillStarting => !bGameEnded && Pawn is { bDeleteMe: false, Health: <= 0 } &&
        !IsInState(NAME_DeadBody) && !IsSpectating();

    /// <summary>
    /// GameEnded began: the result is due <see cref="K.DeathResultHold"/> seconds after the death that decided the
    /// round. Counted from the player's own death when that was it.
    /// </summary>
    private void BeginResultHold()
    {
        float now = Level.TimeSeconds;
        float since = _diedBody is not null && ReferenceEquals(_diedBody, SBPawn) ? now - _diedDate : 0f;
        if (since > K.DeathResultHold + K.DeathResultSlack)
        {
            since = 0f;  // An earlier death: another player's decided the round.
        }

        _resultDate = now + SvmMath.Max(0f, K.DeathResultHold - since);
        fGrabDate = now - SvmMath.Min(since, K.DeathResultHold);
    }

    /// <summary>The end banner and music may start: the winner is known and the pause is over.</summary>
    public bool RoundResultShown => bGameEnded && GameReplicationInfo is { WinningTeam: not K.NoResult } gri &&
        (!DecidedByDeath(gri) || Level.TimeSeconds >= _resultDate);

    private static bool DecidedByDeath(GameReplicationInfo gri) =>
        gri.WinningReason == (byte)EEndReason.END_TEAMDEATH ||
        (gri.GameMode == EGameMode.GM_MercDeathMatch && gri.WinningReason == (byte)EEndReason.END_STORY);
}
