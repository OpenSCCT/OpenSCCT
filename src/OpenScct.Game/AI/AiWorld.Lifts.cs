using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

public sealed partial class AiWorld
{
    private readonly Dictionary<int, NavLiftRide>[] _rides = [new(), new()];
    private readonly HashSet<int>[] _liftLinks = [new(), new()];
    private readonly List<NavLift>[] _lifts = [new(), new()];

    /// <summary>The lifts the side can ride.</summary>
    public IReadOnlyList<NavLift> Lifts(bool spy) => _lifts[spy ? 0 : 1];

    /// <summary>The links of the side's graph that are lift rides: left out by a walker that rides none (<see cref="NavFollower.RidesLifts"/>).</summary>
    public IReadOnlySet<int> LiftLinks(bool spy) => _liftLinks[spy ? 0 : 1];

    /// <summary>The ride a link stands for, or null.</summary>
    public NavLiftRide? RideOf(bool spy, int link) => _rides[spy ? 0 : 1].GetValueOrDefault(link);

    /// <summary>Takes the rides added to the side's graph (<see cref="NavLifts.Add"/>).</summary>
    public void SetLifts(bool spy, IReadOnlyList<NavLiftRide> rides)
    {
        ArgumentNullException.ThrowIfNull(rides);
        int side = spy ? 0 : 1;
        _rides[side].Clear();
        _liftLinks[side].Clear();
        _lifts[side].Clear();
        foreach (NavLiftRide ride in rides)
        {
            _rides[side][ride.Link] = ride;
            _liftLinks[side].Add(ride.Link);
            if (!_lifts[side].Contains(ride.Lift)) _lifts[side].Add(ride.Lift);
        }

        ShutShafts(side);

        BadRevision++;
    }

    private void ShutShafts(int side)
    {
        foreach (int e in NavLifts.ShaftEdges(NavFor(side == 0), _lifts[side]))
        {
            _badEdges[side][e] = float.PositiveInfinity;
            _badEdgeSets[side].Add(e);
        }
    }

    /// <summary>The lift is out of use for the side for a while: it did not come, or it is blocked.</summary>
    public void MarkBadLift(bool spy, NavLift lift)
    {
        foreach (NavLiftRide ride in _rides[spy ? 0 : 1].Values)
            if (ReferenceEquals(ride.Lift, lift)) MarkBadLink(spy, ride.Link);
    }

    private readonly List<(int Side, NavLift Lift, Mover Door, int Key)> _shutLifts = [];

    /// <summary>
    /// A door that nobody on the side has a switch for stands before the cabin: the lift is out of use until the door
    /// moves (an event of the map opens it).
    /// </summary>
    public void MarkShutLift(bool spy, NavLift lift, Mover door)
    {
        ArgumentNullException.ThrowIfNull(door);
        int side = spy ? 0 : 1;
        _shutLifts.Add((side, lift, door, door.CurrentKey));
        foreach (NavLiftRide ride in _rides[side].Values)
        {
            if (!ReferenceEquals(ride.Lift, lift)) continue;
            _badLinks[side][ride.Link] = float.PositiveInfinity;
            if (_badLinkSets[side].Add(ride.Link)) BadRevision++;
        }
    }

    /// <summary>Lifts whose door has moved since are open to the side again.</summary>
    private void FollowLiftDoors()
    {
        for (int i = _shutLifts.Count - 1; i >= 0; i--)
        {
            (int side, NavLift lift, Mover door, int key) = _shutLifts[i];
            if (door.CurrentKey == key) continue;
            _shutLifts.RemoveAt(i);
            foreach (NavLiftRide ride in _rides[side].Values)
            {
                if (!ReferenceEquals(ride.Lift, lift)) continue;
                _badLinks[side].Remove(ride.Link);
                if (_badLinkSets[side].Remove(ride.Link)) BadRevision++;
            }
        }
    }

    /// <summary>
    /// A lift that <paramref name="bot"/> hears run, within <paramref name="hearing"/> uu of the cabin, with nobody of
    /// his own side aboard: whoever rides it steps out at <paramref name="exit"/>. A player hears the same motor and
    /// knows the map's floors. False when there is none.
    /// </summary>
    public bool LiftHeard(AiController bot, float hearing, out NavLift? lift, out FVector exit)
    {
        ArgumentNullException.ThrowIfNull(bot);
        lift = null;
        exit = default;
        if (bot.Pawn is not { } pawn) return false;
        bool spy = pawn is SPawnAttaque;
        float nearest = hearing * hearing;
        foreach (NavLift l in _lifts[spy ? 0 : 1])
        {
            if (!l.Moving) continue;
            float away = (l.InsideNow - pawn.Location).SizeSquared();
            int to = l.StopNow;
            if (away >= nearest || to < 0 || l.Stops[to].Landings.Length == 0 || MateAboard(bot, l)) continue;
            nearest = away;
            lift = l;
            exit = NavFor(spy).Node(l.Stops[to].Landings[0]).Floor;
        }

        return lift is not null;
    }

    private bool MateAboard(AiController bot, NavLift lift)
    {
        foreach (SBasePawn pawn in Level.DynamicActors<SBasePawn>())
            if (ReferenceEquals(pawn.Base, lift.Cabin) && pawn is SPawnAttaque == bot.Pawn is SPawnAttaque) return true;
        return false;
    }
}
