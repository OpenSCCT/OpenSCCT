using System;
using OpenScct.Core;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Searches where a hack stopped before the merc arrived (docs/AI.md, "A hack that stops").</summary>
public sealed partial class MercAi
{
    private SComputerObjectiveTrigger? _leftHack;
    private float _leftHackAt = -100f;
    private float _leftHackSearchAt = -1f;
    private AiSearch? _hackSearch;
    private AiContact? _hackTrail;

    /// <summary>True while the merc follows up a hack that has stopped.</summary>
    internal bool FollowsLeftHack => _alert is null && _leftHack is not null;

    /// <summary>The terminal being answered: one being hacked, or one whose hack just stopped.</summary>
    private SComputerObjectiveTrigger? Answered => _alert ?? _leftHack;

    /// <summary>Searches made after a hack had stopped (diagnostics).</summary>
    public int LeftHacksSearched { get; private set; }

    /// <summary>Compares the radar with the terminal it showed at the last decision.</summary>
    private void FollowRadar(SComputerObjectiveTrigger? before, float now)
    {
        if (_alert is not null)
        {
            // Hacked again: respond from a vantage again.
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

        // A visible spy is what the merc came for. A terminal taken meanwhile no longer needs guarding.
        if (_leftHack is { } left && (_target is not null || left.bDeleteMe || World.IsTaken(left) ||
            (_leftHackSearchAt < 0f ? now - _leftHackAt > MercAiK.LeftHackWalkSeconds : now - _leftHackSearchAt > MercAiK.LeftHackSearchSeconds)))
            DropLeftHack();
        if (_leftHack is null) _respondTo = null;
    }

    /// <summary>Score of following up: above mines and patrol, below a hack, a hit and a visible spy.</summary>
    private float LeftHackScore(float now) => now - Bot.HurtAt < 3f ? 0.8f : 1.25f + (.2f * Traits.Lean(AiTrait.Objective));

    /// <summary>Searches from the terminal, or watches the way out for some seconds.</summary>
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

    private SComputerObjectiveTrigger? _lateFor;
    private int _lateFrom;

    /// <summary>True when the hack is nearly done and the merc noticed in time. Rolled once per hack.</summary>
    private bool LateHack(SComputerObjectiveTrigger terminal)
    {
        if (!ReferenceEquals(terminal, _lateFor))
        {
            _lateFor = terminal;
            _lateFrom = Bot.Random.FRand() < MercAiK.LateHackChance + (MercAiK.LateHackTrait * Traits.Lean(AiTrait.Objective))
                ? MercAiK.LateHackFrom + Bot.Random.Rand(MercAiK.LateHackSpread + 1) : int.MaxValue;
        }

        int percent = terminal.GetHackPercent();
        if (percent < _lateFrom) return false;
        float left = (100 - percent) * 0.01f * terminal.DominationCaptureTime;
        return (terminal.Location - Pawn.Location).Size() < AiK.RunSpeed * (left + 1f) &&
            !(_target is { } spy && (spy.Position - terminal.Location).Size() < MercAiK.LateHackSpyNear);
    }

    /// <summary>Distance for ranking a visible spy. Carried disks make it shorter (Disk Hunt).</summary>
    private float TargetDistance(AiContact c) => (c.Position - Pawn.Location).Size() - (250f * World.DisksOf(c.Pawn));

    /// <summary>What a lost spy's disks add to the score of hunting them (Disk Hunt).</summary>
    private float DiskLean(AiContact c) => MathF.Min(0.4f, 0.08f * World.DisksOf(c.Pawn));

    private void DropLeftHack()
    {
        if (_leftHack is null) return;
        _leftHack = null;
        _hackTrail = null;
        if (_leftHackSearchAt >= 0f) World.Teams[1].ReleaseSearch(Bot);
        _leftHackSearchAt = -1f;
    }
}
