using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using K = OpenScct.Game.GameFlow.K;

namespace OpenScct.Game.SBase;

// The moment a round-deciding death gets before the result (an OpenSCCT addition, spec/game/end-of-round.md
// rules 23 to 25). The winner, the reason and the clock are fixed at once, as in the original.
public partial class SPlayerController
{
    private static readonly Name NAME_DeadBody = new("s_Dead");

    /// <summary>The server: the round is over and this player enters GameEnded once his death has played.</summary>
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

    /// <summary>
    /// The server: this player is dead but his death has not reached s_Dead yet, so entering GameEnded now would stop
    /// it (a body in the air never lands, and a landing body keeps the pose of a living one).
    /// </summary>
    internal bool DeathStillStarting => !bGameEnded && Pawn is { bDeleteMe: false, Health: <= 0 } &&
        !IsInState(NAME_DeadBody) && !IsSpectating();

    /// <summary>
    /// GameEnded began: the result of a round that a death decided is due <see cref="K.DeathResultHold"/> seconds after
    /// that death. The player who died was let into GameEnded that much later, so his result and his end menu count
    /// from his death.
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

    /// <summary>The end banner and the end music may start: the winner is known and a deciding death had its moment.</summary>
    public bool RoundResultShown => bGameEnded && GameReplicationInfo is { WinningTeam: not K.NoResult } gri &&
        (!DecidedByDeath(gri) || Level.TimeSeconds >= _resultDate);

    private static bool DecidedByDeath(GameReplicationInfo gri) =>
        gri.WinningReason == (byte)EEndReason.END_TEAMDEATH ||
        (gri.GameMode == EGameMode.GM_MercDeathMatch && gri.WinningReason == (byte)EEndReason.END_STORY);
}
