using System;
using OpenScct.Core;
using OpenScct.Core.Engine;

namespace OpenScct.Game.AI;

public abstract partial class AiBrain
{
    /// <summary>How often the way ahead is looked at for danger learned since it was planned, and how long a new route is kept (s).</summary>
    private const float DangerLookSeconds = 0.5f, RerouteRestSeconds = 3f;

    /// <summary>The way ahead must have become this much worse to be planned again (uu of a run).</summary>
    private const float RerouteAt = 500f;

    /// <summary>The danger must last this long: a gadget or a fight answers what is met face to face (s).</summary>
    private const float DangerLastsSeconds = 1.5f;

    private float _nextDangerLook;
    private float _dangerSince = -1f;

    /// <summary>Routes changed on the way because of danger learned (diagnostics).</summary>
    public int Reroutes { get; private set; }

    /// <summary>
    /// A walker who learns of an enemy, a camera or a running fan on his way, or finds that a door has shut, looks for
    /// another way without stopping. He goes on as before when there is none that is better.
    /// </summary>
    private void RouteRoundNewDanger(float now, Func<int, float>? penalty)
    {
        if (_nextDangerLook > now + RerouteRestSeconds) _nextDangerLook = 0f;
        if (_planSearch is not null || Lifts.Busy || Doors.Busy || World.BudgetSpent) return;
        if (Follower.NewWay && TakeNewWay(now, penalty)) return;
        if (now < _nextDangerLook || !Follower.CanKeepPath(Follower.Goal)) return;
        _nextDangerLook = now + DangerLookSeconds;
        Func<int, float>? weighed = RoutePenalty(penalty);
        if (Follower.NewDanger(weighed) < RerouteAt)
        {
            _dangerSince = -1f;
            return;
        }

        if (_dangerSince < 0f || now < _dangerSince) _dangerSince = now;
        if (now - _dangerSince < DangerLastsSeconds || World.RentSearch(Spy) is not { } search) return;
        _dangerSince = -1f;
        _nextDangerLook = now + RerouteRestSeconds;
        if (!Follower.BeginReroute(Pawn, search, weighed))
        {
            World.ReturnSearch(Spy, search);
            return;
        }

        _planSearch = search;
        Reroutes++;
        Bot.Events.Add(now, "danger on the way: another route is looked for");
    }

    /// <summary>A door that does not open for him stands open near by: the route is searched again with it.</summary>
    private bool TakeNewWay(float now, Func<int, float>? penalty)
    {
        if (!Follower.CanKeepPath(Follower.Goal))
        {
            // No whole way was known: the walk so far led to a place near the goal. Nothing is lost by a new plan.
            if (!Follower.Partial || Follower.WantsPlan) return false;
            Follower.NewWay = false;
            Follower.Replan(Pawn);
            return true;
        }

        if (World.RentSearch(Spy) is not { } search) return false;
        Follower.NewWay = false;
        if (!Follower.BeginReroute(Pawn, search, RoutePenalty(penalty)))
        {
            World.ReturnSearch(Spy, search);
            return false;
        }

        _planSearch = search;
        Reroutes++;
        Bot.Events.Add(now, "a door stands open: the route is looked for again");
        return true;
    }

    /// <summary>What the brain knows against a node beyond the caller's own reasons.</summary>
    private Func<int, float>? RoutePenalty(Func<int, float>? penalty)
    {
        if (this is not SpyAi spy) return penalty;
        return n => (penalty?.Invoke(n) ?? 0f) + spy.Security.Penalty(Bot, Follower.Graph.Node(n).Floor);
    }
}
