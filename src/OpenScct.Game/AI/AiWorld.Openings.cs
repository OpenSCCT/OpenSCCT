using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

public sealed partial class AiWorld
{
    private readonly List<NavOpening>[] _openings = [new(), new()];
    private readonly HashSet<int>[] _boardedLinks = [new(), new()];
    private readonly HashSet<int>[] _boardedEdges = [new(), new()];

    /// <summary>The side's ways that are still closed by breakable objects.</summary>
    public IReadOnlyList<NavOpening> ClosedWays(bool spy) => _openings[spy ? 0 : 1];

    /// <summary>Closed ways the side can break open, left out for walkers that do not.</summary>
    public IReadOnlySet<int> BoardedLinks(bool spy) => _boardedLinks[spy ? 0 : 1];

    public IReadOnlySet<int> BoardedEdges(bool spy) => _boardedEdges[spy ? 0 : 1];

    /// <summary>Installs the ways that <see cref="NavOpenings.Add"/> added to a graph.</summary>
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

    /// <summary>Opens ways whose last board broke since the last tick.</summary>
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

    private readonly Dictionary<int, HashSet<SGamePlayObject>> _wallsBefore = new();

    /// <summary>Walls on the spies' later route that only a map event breaks. Cached per goal.</summary>
    public IReadOnlySet<SGamePlayObject> WallsBefore(int from, int to)
    {
        if (_wallsBefore.TryGetValue(to, out HashSet<SGamePlayObject>? known)) return known;
        var walls = new HashSet<SGamePlayObject>(ReferenceEqualityComparer.Instance);
        NavGraph graph = NavFor(true);
        var shut = new HashSet<int>(BadEdges(true));
        foreach (NavOpening way in _openings[0])
            if (way.ByEvent) shut.Remove(way.Edge);
        var path = new List<NavStep>();
        ChargeWork(graph.NodeCount);
        if (from >= 0 && graph.FindPath(from, to, path, badLinks: BadLinks(true), badEdges: shut))
        {
            int at = from;
            foreach (NavStep step in path)
            {
                foreach (NavOpening way in _openings[0])
                {
                    if (way.ByEvent && way.Closed && way.Edge >= graph.FirstEdge(at) && way.Edge < graph.FirstEdge(at + 1) &&
                        graph.EdgeEnd(way.Edge) == step.Node) walls.UnionWith(way.Boards);
                }

                at = step.Node;
            }

            _wallsBefore[to] = walls;
        }

        return walls;
    }
}
