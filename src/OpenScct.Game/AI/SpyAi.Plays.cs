using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>One spy helps the other in, or both hack at once (docs/AI.md, "Two spies together").</summary>
public sealed partial class SpyAi
{
    /// <summary>Goal: draw a guard away from the other spy's objective.</summary>
    public const int GDivert = 9;

    private float _askAt = -100f;
    private float _lookForHumanAt = -100f;
    private FVector _showSpot;
    private bool _hasShowSpot;
    private float _showSince = -1f;
    private SComputerObjectiveTrigger? _doubleTried;
    private float _doubleSince = -1f;

    private AiSpyPlays Plays => World.Teams[0].Plays;

    /// <summary>The objective a decoy serves: the other spy's during a diversion, else this spy's own.</summary>
    internal Actor? DecoyFor => Goal == GDivert ? Plays.Objective : Wanted;

    /// <summary>True when the spy is healthy, unseen and free to draw a guard away.</summary>
    internal bool CanDivert(Actor objective, float now) =>
        Bot is { Held: false, Stopped: false, Route: null, Team: 0 } && Difficulty.Teamwork > SpyPlayK.ListenTeamwork &&
        Bot.Pawn is SPawnAttaque { Health: > SpyAiK.AmbushHealth, bLyingOnGround: false, CarriedFlag: null, Physics: EPhysics.PHYS_Walking } me &&
        Bot.TeamPlay.Goal == TeamGoal.None && Goal is GIdle or GHack or GObjective or GHide or GErrand && !AtTerminal && !InMelee &&
        Bot.Gadgets.Active == SpyGadgetAct.None && now - Bot.HurtAt > 4f && AiMatchState.LivesOf(Pc) != 1 &&
        (Wanted is not { } own || (own.Location - me.Location).SizeSquared() > 700f * 700f) &&
        (objective.Location - me.Location).SizeSquared() is > 700f * 700f and < 4500f * 4500f;

    /// <summary>True when the spy is about to start a hack somewhere other than the objective.</summary>
    internal bool CanBluff(Actor objective) => Difficulty.Teamwork > SpyPlayK.ListenTeamwork && ApproachingHack && _target is { } own &&
        !ReferenceEquals(own, objective) && Bot is { Held: false, Stopped: false } && Bot.Pawn is { Health: > 0 } me &&
        (own.Location - me.Location).SizeSquared() < 1000f * 1000f;

    /// <summary>Asks the other spy for a diversion when a guard is at this spy's objective.</summary>
    private void AskForDiversion(float now)
    {
        if (now - _askAt < SpyPlayK.AskAgainSeconds && now >= _askAt || Difficulty.Teamwork <= SpyPlayK.ListenTeamwork ||
            Nerve > 0.8f || KnowsMercs || Wanted is not { } objective || AtTerminal || GuardOf(objective, now) is not { } guard) return;
        float d = (objective.Location - Pawn.Location).Size();
        if (d is < SpyPlayK.HoldRange or > 2500f) return;
        _askAt = now;
        if (Bot.Random.FRand() < Difficulty.Teamwork) Plays.Ask(World, Pawn, objective, guard.Position, now);
    }

    /// <summary>The most certain merc believed at <paramref name="objective"/> who can act.</summary>
    private AiContact? GuardOf(Actor objective, float now)
    {
        AiContact? best = null;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Confidence > 0.45f && (c.Position - objective.Location).SizeSquared() < SpyPlayK.GuardRange * SpyPlayK.GuardRange &&
                DisabledFor(c.Pawn, now) <= 0f && (best is null || c.Confidence > best.Confidence)) best = c;
        }

        return best;
    }

    /// <summary>Draws the guard for a person who waits near a guarded terminal, without being asked.</summary>
    private void HelpHuman(float now)
    {
        if (now - _lookForHumanAt < 2f && now >= _lookForHumanAt) return;
        _lookForHumanAt = now;
        if (Mate(out SPawnAttaque? mate) is not null || mate is null || TerminalOf(mate) is not { bTriggering: false } terminal ||
            !CanDivert(terminal, now) || GuardOf(terminal, now) is not { } guard) return;
        if (now - _askAt < SpyPlayK.AskAgainSeconds && now >= _askAt) return;
        _askAt = now;
        if (Bot.Random.FRand() < Difficulty.Teamwork) Plays.Begin(Bot, mate, terminal, guard.Position, now);
    }

    /// <summary>The other living spy's controller, or null with <paramref name="pawn"/> set for a person.</summary>
    private AiController? Mate(out SPawnAttaque? pawn)
    {
        pawn = null;
        foreach (AiController bot in World.Bots)
        {
            if (!ReferenceEquals(bot, Bot) && bot.Pawn is SPawnAttaque { Health: > 0, bDeleteMe: false, bLyingOnGround: false } spy)
            {
                pawn = spy;
                return bot;
            }
        }

        foreach (SPawnAttaque spy in World.Level.DynamicActors<SPawnAttaque>())
        {
            if (!ReferenceEquals(spy, Pawn) && spy is { Health: > 0, bDeleteMe: false, bLyingOnGround: false, Controller: SPlayerController { bDeleteMe: false } })
            {
                pawn = spy;
                return null;
            }
        }

        return null;
    }

    /// <summary>The free terminal a person stands near, assumed to be their target.</summary>
    private SComputerObjectiveTrigger? TerminalOf(SPawnAttaque mate)
    {
        SComputerObjectiveTrigger? best = null;
        float bestD = SpyPlayK.HumanTerminalRange * SpyPlayK.HumanTerminalRange;
        foreach (SComputerObjectiveTrigger t in World.Terminals)
        {
            float d = (t.Location - mate.Location).SizeSquared();
            if (d < bestD && t is { bActive: true, bLocked: false } && !World.IsTaken(t))
            {
                bestD = d;
                best = t;
            }
        }

        return best;
    }

    /// <summary>True when the other spy hacks somewhere else. The alarm draws the mercs there.</summary>
    private bool MateHacks()
    {
        foreach (SComputerObjectiveTrigger t in World.Terminals)
            if (t.bTriggering && !ReferenceEquals(t, _target) && !World.IsTaken(t)) return true;
        return false;
    }

    /// <summary>True while the spy waits crouched for the guard to be drawn away.</summary>
    private bool HoldForDiversion(Actor objective, float now, ref AiPlan plan)
    {
        if (!Plays.MustHold(Pawn, objective, now) || _exposure > 0.25f || now - Bot.HurtAt < 4f || GuardOf(objective, now) is null ||
            (objective.Location - Pawn.Location).SizeSquared() > (SpyPlayK.HoldRange + 500f) * (SpyPlayK.HoldRange + 500f) ||
            World.LightAround(Feet) > EvasionK.LitLevel && (objective.Location - Pawn.Location).SizeSquared() > SpyPlayK.HoldRange * SpyPlayK.HoldRange) return false;
        plan.Crouched = true;
        LookAt(objective.Location, ref plan);
        _progressAt = _objectiveProgressAt = now;
        return true;
    }

    /// <summary>True while the spy waits so that both hacks start together and split the mercs.</summary>
    private bool HoldForDouble(float now, ref AiPlan plan)
    {
        if (_target is not { } mine || ReferenceEquals(_doubleTried, mine)) return false;
        float limit = SpyPlayK.DoubleSeconds + (SpyPlayK.DoubleSkillSeconds * Difficulty.Teamwork);
        if (_doubleSince < 0f || now < _doubleSince) _doubleSince = now;
        if (now - _doubleSince > limit || Difficulty.Teamwork <= SpyPlayK.ListenTeamwork || Nerve > 0.6f || World.Match.ObjectivesLeft < 2 ||
            _exposure > 0.25f || now - Bot.HurtAt < 5f || MercBelievedAt(Pawn.Location, 1100f) || !MateComes(mine, limit - (now - _doubleSince)))
        {
            _doubleTried = mine;
            _doubleSince = -1f;
            return false;
        }

        plan.Crouched = true;
        return true;
    }

    /// <summary>True when the other spy will soon reach another terminal and has not started yet.</summary>
    private bool MateComes(SComputerObjectiveTrigger mine, float seconds)
    {
        if (Mate(out SPawnAttaque? pawn) is { } mate)
        {
            if (mate.Held || mate.Stopped || mate.Brain is not SpyAi { ApproachingHack: true, Target: { bTriggering: false } his } spy ||
                ReferenceEquals(his, mine)) return false;
            // Both stand ready: start.
            if (spy._hack == HackPhase.Settle) return false;
            return (his.Location - pawn!.Location).Size() / SpyAiK.SpyPace < seconds;
        }

        return pawn is not null && TerminalOf(pawn) is { bTriggering: false } near && !ReferenceEquals(near, mine) &&
            (near.Location - pawn.Location).Size() / SpyAiK.SpyPace < seconds;
    }

    /// <summary>Shows the spy to the guard from a safe distance. Evasion then takes over.</summary>
    private void Divert(float now, ref AiPlan plan)
    {
        if (Plays.Objective is not { } objective)
        {
            return;
        }

        // A snare's noise is enough.
        if (Bot.Gadgets.SnareSetAt > GoalSince)
        {
            Plays.Draw(Bot);
            return;
        }

        FVector guard = GuardOf(objective, now)?.Position ?? Plays.Guard;
        float d = (guard - Pawn.Location).Size();
        bool line = World.LineOpen(guard + new FVector(0f, 0f, AiK.EyeHeightStanding), AiSight.BodyCenter(Pawn));
        if (_threat is not null && _exposure > 0.2f && line || now - Bot.HurtAt < 1f)
        {
            Plays.Draw(Bot);
            return;
        }

        if (line && d < SpyPlayK.ShowMax && _showSince < 0f) _showSince = now;
        if (_showSince >= 0f && now - _showSince > SpyPlayK.ShowSeconds)
        {
            // Shown for long enough. If nobody came, the other spy decides from what they see.
            Plays.GiveUp(Bot);
            return;
        }

        if (!_hasShowSpot || _showSince >= 0f && Follower.Arrived)
        {
            if (FindShowSpot(guard, out bool waiting) is { } spot)
            {
                _showSpot = spot;
                _hasShowSpot = true;
            }
            else if (!waiting)
            {
                Plays.GiveUp(Bot);
                return;
            }
        }

        // Stand and run, because the guard is meant to hear the steps.
        plan.Crouched = false;
        if (_hasShowSpot && !MoveTo(_showSpot, now, ref plan, sneak: _showSince < 0f && d < SpyPlayK.ShowMin, 0f, WayCost(0.5f)) && Follower.Failed)
        {
            Plays.GiveUp(Bot);
        }
    }

    private FVector? FindShowSpot(FVector guard, out bool waiting)
    {
        waiting = false;
        if (ReachableAround(1500f, SpyAiK.HideSpotCost) is not { } nodes)
        {
            waiting = true;
            return null;
        }

        FVector? best = null;
        float bestScore = float.MaxValue;
        FVector eye = guard + new FVector(0f, 0f, AiK.EyeHeightStanding);
        int stride = Math.Max(1, nodes.Count / 60);
        for (int i = Bot.Random.Rand(stride); i < nodes.Count; i += stride)
        {
            FVector floor = Follower.Graph.Node(nodes[i]).Floor;
            float d = (floor - guard).Size();
            float walk = (floor - Feet).Size();
            if (d is < SpyPlayK.ShowMin or > SpyPlayK.ShowMax || walk < 150f) continue;
            float score = walk + MathF.Abs(d - 1400f) * 0.5f;
            if (score < bestScore && World.LineOpen(eye, floor + new FVector(0f, 0f, AiK.StandingHeight)))
            {
                bestScore = score;
                best = floor;
            }
        }

        return best;
    }

    private void BeginDivert()
    {
        _hasShowSpot = false;
        _showSince = -1f;
    }
}
