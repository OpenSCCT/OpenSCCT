using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// What two spies agree on: who draws the mercs away while the other goes in, and which mercs are out of action for a
/// moment. Everything here is what a team mate would say over the radio (docs/AI.md, "Two spies together").
/// </summary>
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

    /// <summary>The mercs' eyes are on the helper, or his noise went off.</summary>
    public bool Drawn { get; private set; }

    /// <summary>The objective the mercs are drawn away from, or null with no diversion under way.</summary>
    public Actor? Objective => _objective;

    public AiController? Helper => _helper;

    /// <summary>Where the guard was believed to be when the diversion was asked for.</summary>
    public FVector Guard => _guard;

    /// <summary>Diversions begun and those that drew a merc.</summary>
    public int Diversions { get; private set; }

    public int DiversionsDrawn { get; private set; }

    /// <summary>A spy put <paramref name="merc"/> out of action until <paramref name="until"/> and says so.</summary>
    public void NoteDown(Pawn merc, AiController from, float now, float until)
    {
        _down.RemoveAll(d => ReferenceEquals(d.Merc, merc) || now >= d.Until || now < d.At);
        _down.Add((merc, from, now, until));
    }

    /// <summary>The seconds <paramref name="merc"/> stays out of action as <paramref name="asker"/> knows it.</summary>
    public float DownFor(Pawn merc, AiController asker, float now)
    {
        foreach ((Pawn pawn, AiController from, float at, float until) in _down)
        {
            if (!ReferenceEquals(pawn, merc) || now >= until || now < at) continue;
            // A team mate has to say it first, and to be listened to.
            if (!ReferenceEquals(from, asker) && (asker.Difficulty.Teamwork <= SpyPlayK.ListenTeamwork || now - at < AiK.CalloutDelay)) return 0f;
            return until - now;
        }

        return 0f;
    }

    /// <summary>
    /// Asks the other spy to draw the guard off <paramref name="objective"/> while <paramref name="lead"/> goes in.
    /// False when nobody can.
    /// </summary>
    public bool Ask(AiWorld world, Pawn lead, Actor objective, FVector guard, float now)
    {
        Expire(now);
        if (_objective is not null) return false;
        foreach (AiController mate in world.Bots)
        {
            if (ReferenceEquals(mate.Pawn, lead) || mate.Brain is not SpyAi spy) continue;
            // About to hack another terminal: that alarm draws the guard as well as anything.
            if (spy.CanBluff(objective)) return Begin(mate, lead, objective, guard, now, bluff: true);
            if (spy.CanDivert(objective, now)) return Begin(mate, lead, objective, guard, now);
        }

        return false;
    }

    /// <summary><paramref name="helper"/> draws the guard off for <paramref name="lead"/>, who may be a person.</summary>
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

    /// <summary>The spy who goes in keeps back: the guard is not drawn yet and the time for it is not over.</summary>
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

    /// <summary>The helper's own hack is under way: its alarm draws them.</summary>
    public void DrawByHack(AiController helper)
    {
        if (_bluff) Draw(helper);
    }

    /// <summary>The hack of <paramref name="bot"/> is there to draw the mercs: he drops it early.</summary>
    public bool Bluffs(AiController bot) => _bluff && Drawn && ReferenceEquals(_helper, bot);

    /// <summary>The helper gives it up: the other one no longer waits for him.</summary>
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

/// <summary>Constants of the plays two spies make together (play choices).</summary>
public static class SpyPlayK
{
    /// <summary>Teamwork above which a spy listens to the other one and plays with him.</summary>
    public const float ListenTeamwork = 0.3f;

    /// <summary>How long the one who goes in waits for the diversion, and how much longer with full teamwork.</summary>
    public const float HoldSeconds = 4f;

    public const float HoldSkillSeconds = 4f;

    /// <summary>A diversion that drew nobody by then is over.</summary>
    public const float DiversionSeconds = 14f;

    /// <summary>A spy asks for a diversion again after this long.</summary>
    public const float AskAgainSeconds = 25f;

    /// <summary>A merc believed this near the objective guards it (uu).</summary>
    public const float GuardRange = 900f;

    /// <summary>The one who draws the merc shows himself from between these distances (uu).</summary>
    public const float ShowMin = 900f;

    public const float ShowMax = 2100f;

    /// <summary>The longest he shows himself.</summary>
    public const float ShowSeconds = 3f;

    /// <summary>The one who goes in waits no nearer than this to the objective (uu).</summary>
    public const float HoldRange = 750f;

    /// <summary>Two spies start their hacks together when the second is this near in time, plus the skill's part.</summary>
    public const float DoubleSeconds = 3f;

    public const float DoubleSkillSeconds = 5f;

    /// <summary>A person this near a free terminal is taken to be after it (uu).</summary>
    public const float HumanTerminalRange = 900f;
}
