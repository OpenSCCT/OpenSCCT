using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>What two spies have agreed on over the radio (docs/AI.md, "Two spies together").</summary>
internal sealed class AiSpyPlays
{
    private readonly List<(Pawn Merc, AiController From, float At, float Until)> _down = new();
    private AiController? _helper;
    private Pawn? _lead;
    private Actor? _objective;
    private FVector _guard;
    private float _goBy;
    private float _until;
    private bool _bluff;

    /// <summary>True once the mercs watch the helper or the helper's noise went off.</summary>
    public bool Drawn { get; private set; }

    /// <summary>The objective the mercs are drawn away from, or null without a diversion.</summary>
    public Actor? Objective => _objective;

    public AiController? Helper => _helper;

    /// <summary>Where the guard was believed to be when the diversion was requested.</summary>
    public FVector Guard => _guard;

    /// <summary>Diversions started, and those that drew a merc.</summary>
    public int Diversions { get; private set; }

    public int DiversionsDrawn { get; private set; }

    /// <summary>A spy reports that <paramref name="merc"/> is out of action until <paramref name="until"/>.</summary>
    public void NoteDown(Pawn merc, AiController from, float now, float until)
    {
        _down.RemoveAll(d => ReferenceEquals(d.Merc, merc) || now >= d.Until || now < d.At);
        _down.Add((merc, from, now, until));
    }

    /// <summary>Takes back what <paramref name="from"/> reported with NoteDown about <paramref name="merc"/>.</summary>
    public void NoteUp(Pawn merc, AiController from) => _down.RemoveAll(d => ReferenceEquals(d.Merc, merc) && ReferenceEquals(d.From, from));

    /// <summary>Seconds a merc stays out of action, as far as <paramref name="asker"/> knows.</summary>
    public float DownFor(Pawn merc, AiController asker, float now)
    {
        foreach ((Pawn pawn, AiController from, float at, float until) in _down)
        {
            if (!ReferenceEquals(pawn, merc) || now >= until || now < at) continue;
            // A teammate's report needs time to arrive and teamwork to be listened to.
            if (!ReferenceEquals(from, asker) && (asker.Difficulty.Teamwork <= SpyPlayK.ListenTeamwork || now - at < AiK.CalloutDelay)) return 0f;
            return until - now;
        }

        return 0f;
    }

    /// <summary>Asks the other spy to draw the guard off <paramref name="objective"/>. False when nobody can.</summary>
    public bool Ask(AiWorld world, Pawn lead, Actor objective, FVector guard, float now)
    {
        Expire(now);
        if (_objective is not null) return false;
        foreach (AiController mate in world.Bots)
        {
            if (ReferenceEquals(mate.Pawn, lead) || mate.Brain is not SpyAi spy) continue;
            // About to hack another terminal: that alarm draws the guard too.
            if (spy.CanBluff(objective)) return Begin(mate, lead, objective, guard, now, bluff: true);
            if (spy.CanDivert(objective, now)) return Begin(mate, lead, objective, guard, now);
        }

        return false;
    }

    /// <summary>Starts a diversion by <paramref name="helper"/> for <paramref name="lead"/>.</summary>
    public bool Begin(AiController helper, Pawn lead, Actor objective, FVector guard, float now, bool bluff = false)
    {
        Expire(now);
        if (_objective is not null) return false;
        _bluff = bluff;
        _helper = helper;
        _lead = lead;
        _objective = objective;
        _guard = guard;
        _goBy = now + SpyPlayK.HoldSeconds + SpyPlayK.HoldSkillSeconds * helper.Difficulty.Teamwork;
        _until = now + SpyPlayK.DiversionSeconds;
        Drawn = false;
        Diversions++;
        return true;
    }

    public bool IsHelper(AiController bot, float now)
    {
        Expire(now);
        return ReferenceEquals(_helper, bot) && !Drawn && !_bluff;
    }

    /// <summary>True while the spy who goes in should wait for the guard to be drawn away.</summary>
    public bool MustHold(Pawn lead, Actor objective, float now)
    {
        Expire(now);
        return ReferenceEquals(_lead, lead) && ReferenceEquals(_objective, objective) && !Drawn && now < _goBy;
    }

    public void Draw(AiController helper)
    {
        if (!ReferenceEquals(_helper, helper) || Drawn) return;
        Drawn = true;
        DiversionsDrawn++;
    }

    /// <summary>The helper's own hack has started, and its alarm draws the mercs.</summary>
    public void DrawByHack(AiController helper)
    {
        if (_bluff) Draw(helper);
    }

    /// <summary>True when <paramref name="bot"/> is only hacking as a diversion and should stop early.</summary>
    public bool Bluffs(AiController bot) => _bluff && Drawn && ReferenceEquals(_helper, bot);

    /// <summary>The helper gives up, so the other spy stops waiting.</summary>
    public void GiveUp(AiController helper)
    {
        if (ReferenceEquals(_helper, helper)) End();
    }

    private void Expire(float now)
    {
        if (_objective is not null && (now >= _until || now < _until - SpyPlayK.DiversionSeconds - 1f || _helper?.Pawn is not { Health: > 0, bDeleteMe: false, bLyingOnGround: false } ||
            _helper.Held || _helper.Stopped || _lead is not { Health: > 0, bDeleteMe: false })) End();
    }

    private void End()
    {
        _helper = null;
        _lead = null;
        _objective = null;
        _bluff = false;
        Drawn = false;
    }
}

/// <summary>Tuning of the plays two spies make together. These are bot choices, not game values.</summary>
public static class SpyPlayK
{
    /// <summary>Teamwork above which a spy listens to and plays with the other one.</summary>
    public const float ListenTeamwork = 0.3f;

    /// <summary>How long the spy who goes in waits for the diversion, and what full teamwork adds (s).</summary>
    public const float HoldSeconds = 4f;

    public const float HoldSkillSeconds = 4f;

    /// <summary>A diversion that drew nobody within this time is over (s).</summary>
    public const float DiversionSeconds = 14f;

    /// <summary>Shortest time between two requests for a diversion (s).</summary>
    public const float AskAgainSeconds = 25f;

    /// <summary>A merc believed this close to the objective guards it (uu).</summary>
    public const float GuardRange = 900f;

    /// <summary>Distances between which the helper shows up to the merc (uu).</summary>
    public const float ShowMin = 900f;

    public const float ShowMax = 2100f;

    /// <summary>Longest time the helper stays visible (s).</summary>
    public const float ShowSeconds = 3f;

    /// <summary>Closest the waiting spy gets to the objective (uu).</summary>
    public const float HoldRange = 750f;

    /// <summary>Two hacks start together when the second spy is this close (s), plus the skill's part.</summary>
    public const float DoubleSeconds = 3f;

    public const float DoubleSkillSeconds = 5f;

    /// <summary>A person this close to a free terminal is assumed to want it (uu).</summary>
    public const float HumanTerminalRange = 900f;
}
