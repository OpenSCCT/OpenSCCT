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

    /// <summary>Lift rides of the side's graph, left out for walkers that ride none.</summary>
    public IReadOnlySet<int> LiftLinks(bool spy) => _liftLinks[spy ? 0 : 1];

    /// <summary>The ride a link stands for, or null.</summary>
    public NavLiftRide? RideOf(bool spy, int link) => _rides[spy ? 0 : 1].GetValueOrDefault(link);

    /// <summary>Installs the rides that <see cref="NavLifts.Add"/> added to the side's graph.</summary>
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

    /// <summary>True for an edge that no open door makes a way, such as the step past a landing door into a shaft.</summary>
    internal bool ShutForGood(bool spy, int edge) => _badEdges[spy ? 0 : 1].TryGetValue(edge, out float until) && float.IsPositiveInfinity(until);

    /// <summary>Leaves the lift out of use for the side for a while: it did not come, or it is blocked.</summary>
    public void MarkBadLift(bool spy, NavLift lift)
    {
        foreach (NavLiftRide ride in _rides[spy ? 0 : 1].Values)
            if (ReferenceEquals(ride.Lift, lift)) MarkBadLink(spy, ride.Link);
    }

    private readonly List<(int Side, NavLift Lift, Mover Door, int Key)> _shutLifts = [];

    /// <summary>Leaves the lift out of use until <paramref name="door"/>, which blocks the cabin, moves.</summary>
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

    /// <summary>Opens lifts to the side again once their door has moved.</summary>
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
}
