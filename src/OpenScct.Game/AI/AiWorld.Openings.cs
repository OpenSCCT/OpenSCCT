using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenScct.Game.AI;

public sealed partial class AiWorld
{
    private readonly List<NavOpening>[] _openings = [new(), new()];
    private readonly HashSet<int>[] _boardedLinks = [new(), new()];
    private readonly HashSet<int>[] _boardedEdges = [new(), new()];

    /// <summary>The side's ways that breakable objects still close.</summary>
    public IReadOnlyList<NavOpening> ClosedWays(bool spy) => _openings[spy ? 0 : 1];

    /// <summary>
    /// Closed ways the side can open itself: a walker that breaks what is in its way plans through them, the others
    /// (<see cref="NavFollower.BreaksBoards"/> false) leave them out.
    /// </summary>
    public IReadOnlySet<int> BoardedLinks(bool spy) => _boardedLinks[spy ? 0 : 1];

    public IReadOnlySet<int> BoardedEdges(bool spy) => _boardedEdges[spy ? 0 : 1];

    /// <summary>Takes a graph's added ways (<see cref="NavOpenings.Add"/>). A way the side cannot open is shut for all of it.</summary>
    public void SetOpenings(bool spy, IReadOnlyList<NavOpening> openings)
    {
        ArgumentNullException.ThrowIfNull(openings);
        int side = spy ? 0 : 1;
        _openings[side].Clear();
        _openings[side].AddRange(openings);
        CloseWays(side);
    }

    private void CloseWays(int side)
    {
        _boardedLinks[side].Clear();
        _boardedEdges[side].Clear();
        foreach (NavOpening way in _openings[side])
        {
            if (!way.CanBreak)
            {
                _badEdgeSets[side].Add(way.Edge);
                _badEdges[side][way.Edge] = float.PositiveInfinity;
            }
            else if (way.Link >= 0) _boardedLinks[side].Add(way.Link);
            else _boardedEdges[side].Add(way.Edge);
        }

        BadRevision++;
    }

    /// <summary>Ways whose last board broke since the last tick are open to everybody.</summary>
    private void FollowOpenings()
    {
        for (int side = 0; side < 2; side++)
        {
            List<NavOpening> ways = _openings[side];
            if (ways.Count == 0 || ways.All(way => way.Closed)) continue;
            foreach (NavOpening way in ways)
            {
                if (way.Closed || way.CanBreak) continue;
                _badEdgeSets[side].Remove(way.Edge);
                _badEdges[side].Remove(way.Edge);
            }

            ways.RemoveAll(way => !way.Closed);
            CloseWays(side);
        }
    }
}
