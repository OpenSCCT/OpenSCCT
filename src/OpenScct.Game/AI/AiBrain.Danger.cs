using System;
using OpenScct.Core;
using OpenScct.Core.Engine;

namespace OpenScct.Game.AI;

public abstract partial class AiBrain
{
    /// <summary>How often the route is checked for new danger, and how long a new route is kept (s).</summary>
    private const float DangerLookSeconds = 0.5f, RerouteRestSeconds = 3f;

    /// <summary>How much worse the route must have become before it is planned again (uu of running).</summary>
    private const float RerouteAt = 500f;

    /// <summary>The danger must last this long (s). Shorter ones are left to gadgets and fighting.</summary>
    private const float DangerLastsSeconds = 1.5f;

    /// <summary>The same three limits (s, uu, s) for a bot that is told where the danger is.</summary>
    private const float KnownLookSeconds = 0.25f, KnownRerouteAt = 300f, KnownRestSeconds = 1.5f;

    /// <summary>True when the bot learns at once what changes on its way, so it need not wait for the danger to last.</summary>
    private protected virtual bool SeesDangerComing => false;

    private float _nextDangerLook;
    private float _dangerSince = -1f;

    /// <summary>Routes changed because of new danger (diagnostics).</summary>
    public int Reroutes { get; private set; }

    /// <summary>Looks for a better route while walking when danger or a shut door turns up on this one.</summary>
    private void RouteRoundNewDanger(float now, Func<int, float>? penalty)
    {
        if (_nextDangerLook > now + RerouteRestSeconds) _nextDangerLook = 0f;
        if (_planSearch is not null || Lifts.Busy || Doors.Busy || World.BudgetSpent) return;
        if (Follower.NewWay && TakeNewWay(now, penalty)) return;
        if (now < _nextDangerLook || !Follower.CanKeepPath(Follower.Goal)) return;
        _nextDangerLook = now + (SeesDangerComing ? KnownLookSeconds : DangerLookSeconds);
        Func<int, float>? weighed = RoutePenalty(penalty);
        if (Follower.NewDanger(weighed) < (SeesDangerComing ? KnownRerouteAt : RerouteAt))
        {
            _dangerSince = -1f;
            return;
        }

        if (_dangerSince < 0f || now < _dangerSince) _dangerSince = now;
        if (now - _dangerSince < (SeesDangerComing ? 0f : DangerLastsSeconds) || World.RentSearch(Spy) is not { } search) return;
        _dangerSince = -1f;
        _nextDangerLook = now + (SeesDangerComing ? KnownRestSeconds : RerouteRestSeconds);
        if (!Follower.BeginReroute(Pawn, search, weighed))
        {
            World.ReturnSearch(Spy, search);
            return;
        }

        _planSearch = search;
        Reroutes++;
        Bot.Events.Add(now, "danger on the way: another route is looked for");
    }

    /// <summary>Plans again when a door the bot cannot open stands open nearby.</summary>
    private bool TakeNewWay(float now, Func<int, float>? penalty)
    {
        if (!Follower.CanKeepPath(Follower.Goal))
        {
            // A partial route only leads near the goal, so nothing is lost by a new plan.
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

    /// <summary>Adds what the brain knows against a node to the caller's own penalty.</summary>
    private Func<int, float>? RoutePenalty(Func<int, float>? penalty)
    {
        if (this is not SpyAi spy) return penalty;
        return n => (penalty?.Invoke(n) ?? 0f) + spy.Security.Penalty(Bot, Follower.Graph.Node(n).Floor);
    }
}
