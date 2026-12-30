using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

public sealed partial class SpyAi
{
    /// <summary>The objective he cannot get at because of a merc he believes there, or null.</summary>
    internal SObjectiveTrigger? GuardedObjective(float now) =>
        !AtTerminal && !InMelee && Pawn.CarriedFlag is null && Goal is not (GDivert or GShock) &&
        (_target ?? _otherObjective) is { bTriggering: false } objective && GuardOf(objective, now) is not null &&
        (objective.Location - Pawn.Location).SizeSquared() < 3500f * 3500f ? objective : null;

    /// <summary>
    /// The nearest ledge on which a mate's boost opens the way to an objective or saves him a good part of it. Without a
    /// person about (<paramref name="shortcuts"/> off) only when he has nothing else to go for. False as well while the
    /// ways are still being measured.
    /// </summary>
    internal bool WantsBoost(float now, bool shortcuts, Func<AiWorld.BoostPlace, bool> rested, out AiWorld.BoostPlace place, out SObjectiveTrigger? objective)
    {
        place = default;
        objective = null;
        bool idle = Goal == GIdle && _target is null && _otherObjective is null;
        if (!idle && (!shortcuts || Goal is not (GHack or GObjective or GErrand) || AtTerminal || InMelee) || Pawn.CarriedFlag is not null ||
            HuntedAt(now) || MercsAbout(now) || World.BoostPlaces(Pawn).Count == 0 || WholeGraphCosts() is not { } costs) return false;

        // What the way he has now costs him.
        NavGraph graph = Follower.Graph;
        float best = float.MaxValue;
        if (!idle && (_target ?? _otherObjective) is { } has && NodeAt(has) is >= 0 and var there && float.IsFinite(costs[there]))
            best = costs[there] * AiRequestK.BoostSaves;
        foreach (AiWorld.BoostPlace p in World.BoostPlaces(Pawn))
        {
            float walk = costs[p.Floor];
            if (!(walk < AiRequestK.BoostWalk) || walk + AiRequestK.BoostCost >= best || costs[p.Top] < walk + (AiRequestK.BoostCost * 2f) || !rested(p)) continue;
            if (World.CostsFromTop(p.Top) is not { } on) break;
            foreach (SObjectiveTrigger o in World.Objectives)
            {
                if (!Open(o, now) || NodeAt(o) is not (>= 0 and var at) || !float.IsFinite(on[at])) continue;
                float cost = walk + AiRequestK.BoostCost + on[at];
                if (cost >= best || costs[at] <= cost / AiRequestK.BoostSaves) continue;
                best = cost;
                place = p;
                objective = o;
            }
        }

        return objective is not null;

        int NodeAt(SObjectiveTrigger o) => o is SComputerObjectiveTrigger t
            ? UseSpot(t, out FVector floor, out _) ? graph.NearestNode(floor) : -1
            : graph.NearestNode(o.Location);
    }

    /// <summary>One he could still see to, that nobody of his side is at.</summary>
    private bool Open(SObjectiveTrigger o, float now) => !World.Teams[0].IsClaimedByOther(o, Bot) && (o is SComputerObjectiveTrigger t
        ? t is { bDeleteMe: false, bActive: true, bLocked: false, bTriggering: false } && !World.IsTaken(t) &&
            !(_givenUp.TryGetValue(t, out float gaveUp) && now - gaveUp < 25f)
        : AvailableObjective(o, now));
}

public sealed partial class MercAi
{
    /// <summary>The attacked objective he is on his way to, or null.</summary>
    internal SObjectiveTrigger? AnswersTo => Goal switch { GRespond => Answered, GDefuse => _bomb, _ => null };
}
