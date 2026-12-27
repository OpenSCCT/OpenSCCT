using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;

namespace OpenScct.Game.AI;

/// <summary>
/// What the scoreboard and the HUD tell every player about the match: the clock, the objectives left and the lives of
/// each side. The bots weigh risks with it (docs/AI.md, "Match awareness"). Nothing here is known to one side only.
/// </summary>
public sealed class AiMatchState
{
    private const float RefreshSeconds = 1f;

    private readonly Level _level;
    private float _readAt = -100f;

    public AiMatchState(Level level) => _level = level ?? throw new System.ArgumentNullException(nameof(level));

    /// <summary>Seconds left on the clock; infinity in a match without a time limit.</summary>
    public float SecondsLeft { get; private set; } = float.PositiveInfinity;

    /// <summary>The share of the clock that has run, 0 to 1 (0 without a time limit).</summary>
    public float TimeUsed { get; private set; }

    public int ObjectivesNeeded { get; private set; }

    public int ObjectivesLeft { get; private set; }

    /// <summary>
    /// How far the spies are behind (above 0, to 1: they must take risks) or ahead of the clock (below 0, to -1: they
    /// can take their time). The mercs win on time, so the same number read the other way is theirs.
    /// </summary>
    public float SpyUrgency { get; private set; }

    /// <summary>The spies need one more objective.</summary>
    public bool LastObjective => ObjectivesNeeded > 0 && ObjectivesLeft == 1;

    /// <summary>How much <paramref name="team"/> must risk: above 0 it is losing on the clock, below 0 it is winning.</summary>
    public float Urgency(int team) => team == 0 ? SpyUrgency : -SpyUrgency;

    /// <summary>Reads the public state again, once a second.</summary>
    public void Refresh()
    {
        float now = _level.TimeSeconds;
        if (now - _readAt < RefreshSeconds && now >= _readAt)
        {
            return;
        }

        _readAt = now;
        GameReplicationInfo? gri = _level.Info.Game?.GameReplicationInfo;
        float limit = (gri?.TimeLimit ?? 0) * 60f;
        SecondsLeft = limit > 0f ? System.MathF.Max(0f, limit - gri!.ElapsedTime) : float.PositiveInfinity;
        TimeUsed = limit > 0f ? SvmMath.Clamp(gri!.ElapsedTime / limit, 0f, 1f) : 0f;
        ObjectivesNeeded = System.Math.Max(0, gri?.NumObjectives ?? 0);
        ObjectivesLeft = System.Math.Clamp(MissionRules.GetObjectivesLeft(_level), 0, ObjectivesNeeded);
        SpyUrgency = UrgencyOf(TimeUsed, SecondsLeft, ObjectivesNeeded, ObjectivesLeft);
    }

    /// <summary>The spies' urgency from the public numbers alone.</summary>
    public static float UrgencyOf(float timeUsed, float secondsLeft, int needed, int left)
    {
        if (needed <= 0 || left <= 0 || float.IsPositiveInfinity(secondsLeft))
        {
            return 0f;
        }

        // About a minute and a half an objective is a comfortable pace at the end of a round.
        if (secondsLeft < left * 30f)
        {
            return 1f;
        }

        float done = 1f - ((float)left / needed);
        float behind = (timeUsed - done - 0.15f) * 1.6f;
        float rush = secondsLeft < left * 90f ? 1f - ((secondsLeft - (left * 30f)) / (left * 60f)) : -1f;
        return SvmMath.Clamp(System.MathF.Max(behind, rush), -1f, 1f);
    }

    /// <summary>The lives a player has left as the scoreboard shows them.</summary>
    public static int LivesOf(Controller? player) => player?.PlayerReplicationInfo?.NumLives ?? 0;
}
