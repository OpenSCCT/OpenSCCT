using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>How much a spy risks now, and which mercs are out of action (docs/AI.md, "How much a spy risks").</summary>
public sealed partial class SpyAi
{
    /// <summary>How much the spy risks: 1 is reckless, -1 takes all the time there is.</summary>
    internal float Nerve { get; private set; }

    /// <summary>The part of <see cref="Nerve"/> above 0.</summary>
    private float Rush => SvmMath.Max(0f, Nerve);

    /// <summary>The part of <see cref="Nerve"/> below 0, as a positive number.</summary>
    private float Care => SvmMath.Max(0f, -Nerve);

    private void WeighMatch()
    {
        AiMatchState match = World.Match;
        Nerve = NerveOf(match.Urgency(0), match.LastObjective, AiMatchState.LivesOf(Pc), match.SecondsLeft, Difficulty.Stealth);
        Nerve = SvmMath.Clamp(Nerve + (KnowsMercs ? SpyAiK.InformedNerve : 0f) - (.6f * Traits.Lean(AiTrait.Caution)), -1f, 1f);
    }

    /// <summary>The risk from the public numbers. <paramref name="lives"/> is 0 without a limit.</summary>
    internal static float NerveOf(float urgency, bool lastObjective, int lives, float secondsLeft, float skill)
    {
        float nerve = urgency + (lastObjective ? SpyAiK.LastObjectiveNerve : 0f);
        // Saving the last life is pointless when the clock is about to run out.
        if (lives == 1 && secondsLeft > SpyAiK.LastRushSeconds) nerve -= SpyAiK.LastLifeCare;
        return SvmMath.Clamp(nerve, -1f, 1f) * (0.4f + (0.6f * skill));
    }

    /// <summary>How strongly routes avoid light and mercs now.</summary>
    private float Caution => Difficulty.Stealth * (1f - (0.5f * Nerve));

    /// <summary>Seconds that a merc stays out of action, as far as this spy knows. 0 for one who can act.</summary>
    internal float DisabledFor(Pawn merc, float now)
    {
        float left = SvmMath.Max(ConfirmedShockTimeLeft(merc, now), World.Teams[0].Plays.DownFor(merc, Bot, now));
        if (Bot.Memory.Find(merc) is { Pose: { Alive: true, Downed: true } } seen)
            left = SvmMath.Max(left, SpyAiK.DownSeconds - (now - seen.PoseTime));
        return left;
    }

    /// <summary>True when the merc at an objective is out of action and no other is believed there.</summary>
    private bool WindowAt(Actor objective, float now)
    {
        bool open = false;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Confidence <= 0.35f || (c.Position - objective.Location).SizeSquared() > SpyAiK.WindowRange * SpyAiK.WindowRange) continue;
            if (DisabledFor(c.Pawn, now) <= 0.5f) return false;
            open = true;
        }

        return open;
    }

    /// <summary>True when the spy's objective is a short run away and no merc who can act guards it.</summary>
    internal bool ObjectiveOpen(float now) => ObjectiveWithin(Pawn.Location, SpyAiK.StunDashRange) &&
        !GuardedByAnother((_target ?? (Actor?)_otherObjective)!, now);

    /// <summary>True when the spy's objective lies within <paramref name="range"/> of <paramref name="at"/>.</summary>
    internal bool ObjectiveWithin(FVector at, float range) =>
        (_target ?? (Actor?)_otherObjective) is { } objective && (objective.Location - at).SizeSquared() < range * range;

    private bool GuardedByAnother(Actor objective, float now)
    {
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Confidence > 0.35f && (c.Position - objective.Location).SizeSquared() < SpyAiK.WindowRange * SpyAiK.WindowRange &&
                DisabledFor(c.Pawn, now) <= 0.5f) return true;
        }

        return false;
    }

    /// <summary>Extra way cost for mercs believed near <paramref name="at"/> who can act.</summary>
    private float DangerAbout(FVector at, float now)
    {
        float cost = 0f;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Confidence <= 0.2f || DisabledFor(c.Pawn, now) > 1f) continue;
            float d = (c.Position - at).Size();
            if (d < 1000f) cost += (1000f - d) * c.Confidence * Caution * 2f;
        }

        return cost;
    }

    /// <summary>True when the merc has noticed the spy or is about to. Gadgets used unseen give them away.</summary>
    internal bool NoticedBy(Pawn merc, float distance, bool facing, float now)
    {
        if (now - Bot.HurtAt < 1.5f) return true;
        if (!facing || DisabledFor(merc, now) > 0f) return false;
        if (WatchedInEmf()) return true;
        if (SuitHidesFrom(AiSight.Eye(merc))) return false;
        if (distance < SpyAiK.TouchNotice) return true;
        float light = World.LightOn(Pawn, AiSight.Eye(merc));
        if (light > EvasionK.LitLevel) return true;
        // Half light, or a merc walking closer: noticed within a second or two.
        FVector to = (Pawn.Location - merc.Location).SafeNormal();
        return (light > SpyAiK.DimLight || (merc.Velocity | to) > SpyGadgetK.ClosingSpeed) && distance < SpyAiK.SoonNoticed;
    }

    private Func<int, float>? _wayCost;
    private Func<int, float>? _wayDanger;
    private float _wayScale;
    private float _wayBuiltScale = -1f;
    private float _wayBuiltAt = -100f;
    private FVector? _wayTasteTo;

    /// <summary>
    /// Extra way costs for <see cref="AiBrain.MoveTo"/>: known danger and, on the way to the objective
    /// <paramref name="tasteTo"/>, this life's taste and the mercs' views (<see cref="TripDanger"/>).
    /// One delegate per bot, whose data is made only when a search asks.
    /// </summary>
    private Func<int, float> WayCost(float danger, FVector? tasteTo = null)
    {
        _wayScale = danger;
        _wayTasteTo = tasteTo;
        return _wayCost ??= CostOfWay;
    }

    private float CostOfWay(int node)
    {
        float now = World.Now;
        if (_wayBuiltScale != _wayScale || now - _wayBuiltAt > SpyAiK.DangerFreshSeconds || now < _wayBuiltAt)
        {
            _wayBuiltAt = now;
            _wayBuiltScale = _wayScale;
            _wayDanger = DangerPenalty(_wayScale);
            GatherViews(now);
        }

        float cost = _wayDanger?.Invoke(node) ?? 0f;
        if (_wayTasteTo is not { } goal) return cost;
        cost += TripDanger(node);
        if (_side == SideStage.Direct) return cost;
        // Keep the last stretch straight, because objectives are used from the front. Taste counts less in a hurry.
        FVector floor = Follower.Graph.Node(node).Floor;
        if (OnDirectWay(floor)) cost += Follower.Graph.Profile.Spacing * SpyAiK.SideRouteCost;
        return (floor - goal).SizeSquared() < SpyAiK.PlainApproach * SpyAiK.PlainApproach ? cost
            : cost + Bot.Taste.RouteCost(floor, Follower.Graph.Profile.Spacing, SpyAiK.RouteTaste * (1f - (0.8f * Rush)));
    }
}
