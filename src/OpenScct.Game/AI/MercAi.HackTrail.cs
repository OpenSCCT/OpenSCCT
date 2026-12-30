using System;
using OpenScct.Core;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// A hack that stopped while he was on his way (docs/AI.md, "A hack that stops"). The radar goes quiet, but a spy stood
/// there a moment ago. The merc stays the course: he goes on to the terminal and searches round it.
/// </summary>
public sealed partial class MercAi
{
    private SComputerObjectiveTrigger? _leftHack;
    private float _leftHackAt = -100f;
    private float _leftHackSearchAt = -1f;
    private AiSearch? _hackSearch;
    private AiContact? _hackTrail;

    /// <summary>He is after a hack that is no longer running.</summary>
    internal bool FollowsLeftHack => _alert is null && _leftHack is not null;

    /// <summary>The terminal he answers: one being hacked, or the one whose hack has just stopped.</summary>
    private SComputerObjectiveTrigger? Answered => _alert ?? _leftHack;

    /// <summary>Terminals he searched round after the hack there had stopped (diagnostics).</summary>
    public int LeftHacksSearched { get; private set; }

    /// <summary>Takes in what the radar shows now, against <paramref name="before"/>, what it showed at the last decision.</summary>
    private void FollowRadar(SComputerObjectiveTrigger? before, float now)
    {
        if (_alert is not null)
        {
            // Hacked again: answered from a vantage again.
            if (_leftHack is not null) _respondTo = null;
            DropLeftHack();
            return;
        }

        if (before is not null && (Goal == GRespond || Goal == GFrag && _fragObjective is not null))
        {
            _leftHack = before;
            _leftHackAt = now;
            _leftHackSearchAt = -1f;
        }

        // A spy in sight is what he came for. A terminal taken meanwhile has nothing left to keep.
        if (_leftHack is { } left && (_target is not null || left.bDeleteMe || World.IsTaken(left) ||
            (_leftHackSearchAt < 0f ? now - _leftHackAt > MercAiK.LeftHackWalkSeconds : now - _leftHackSearchAt > MercAiK.LeftHackSearchSeconds)))
            DropLeftHack();
        if (_leftHack is null) _respondTo = null;
    }

    /// <summary>The score of staying the course: above mines and patrol, below a running hack, a hit and a spy in sight.</summary>
    private float LeftHackScore(float now) => now - Bot.HurtAt < 3f ? 0.8f : 1.25f + (.2f * Traits.Lean(AiTrait.Objective));

    /// <summary>He has reached his place and the hack is off: a search from the terminal, or some seconds on the way out.</summary>
    private void SearchLeftHack(FVector spot, float now, ref AiPlan plan)
    {
        if (_leftHackSearchAt < 0f)
        {
            _leftHackSearchAt = now;
            _investigateArrived = -1f;
            _hackTrail = new AiContact(Pawn) { Position = spot, Time = now, Confidence = 1f };
            (_hackSearch ??= new AiSearch(World, Bot, 1)).Reset();
        }

        if (_respondingAsCover)
        {
            if (now - _leftHackSearchAt > MercAiK.LeftHackCoverSeconds) DropLeftHack();
            else LookRound(now, ref plan, spot + new FVector(0f, 0f, AiK.SpyCrouchHeight));
            return;
        }

        if (SearchRound(_hackSearch!, _hackTrail!, now, ref plan)) return;
        LeftHacksSearched++;
        DropLeftHack();
    }

    private void DropLeftHack()
    {
        if (_leftHack is null) return;
        _leftHack = null;
        _hackTrail = null;
        if (_leftHackSearchAt >= 0f) World.Teams[1].ReleaseSearch(Bot);
        _leftHackSearchAt = -1f;
    }
}
