using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>A lift link of a side's graph: the lift and the floors it goes from and to.</summary>
public sealed record NavLiftRide(int Link, NavLift Lift, int From, int To);

/// <summary>
/// Adds the rides of a level's lifts to a side's graph in memory (the stored graph is left as it is). A ride goes from
/// a landing the side can call the cabin to, to a floor one of the side's switches in the cabin sends it to. Its cost
/// is the time a rider can expect it to take, in uu of a run: the walk to the switch, half the chance that the cabin
/// is away, the doors and the ride. So a bot takes a lift where it is the quicker way or the only one.
/// </summary>
public static class NavLifts
{
    /// <summary>What working a switch, stepping in and stepping out take (s).</summary>
    private const float PressSeconds = 1.8f, StepSeconds = 1f;

    /// <summary>What the doors of a lift take to shut or to open: its check runs every half second (s).</summary>
    private const float DoorSeconds = 1.5f;

    /// <summary>The graphs with rides added, by the graph they came from: the matches of one map share them.</summary>
    private static readonly ConditionalWeakTable<NavGraph, NavGraph> Widened = new();

    /// <summary>The side's graph with the rides of <paramref name="level"/>'s lifts, or <paramref name="graph"/> itself when there are none.</summary>
    public static NavGraph Add(NavGraph graph, Level level, ICollisionWorld collision, bool spy, List<NavLiftRide> rides)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(rides);
        rides.Clear();
        if (graph.NodeCount == 0 || collision is not CollisionWorld world) return graph;
        var links = new List<NavLink>();
        var edges = new List<(int From, int To, NavEdgeKind Kind, float Cost, int Link)>();
        foreach (NavLift lift in NavLift.Find(level, world, graph, spy))
        {
            for (int from = 0; from < lift.Stops.Count; from++)
            for (int to = 0; to < lift.Stops.Count; to++)
            {
                NavLiftStop a = lift.Stops[from], b = lift.Stops[to];
                if (from == to || a.Calls.Count == 0 || lift.Sender(spy, from, to) is null) continue;
                foreach (int start in a.Landings)
                foreach (int end in b.Landings)
                {
                    int link = graph.Links.Count + links.Count;
                    FVector p = graph.Node(start).Floor, q = graph.Node(end).Floor;
                    links.Add(new NavLink(NavEdgeKind.Lift, start, end, p, NavFollower.YawTo(p, a.Inside), q, -1, q.Z - p.Z));
                    edges.Add((start, end, NavEdgeKind.Lift, MathF.Max(Seconds(lift, from, to) * AiK.RunSpeed, (q - p).Size()), link));
                    rides.Add(new NavLiftRide(link, lift, from, to));
                }
            }
        }

        if (edges.Count == 0) return graph;
        lock (Widened)
        {
            NavGraph wide = graph.With(edges, links, out _);
            if (Widened.TryGetValue(graph, out NavGraph? known) && known.SameEdges(wide)) return known;
            Widened.AddOrUpdate(graph, wide);
            return wide;
        }
    }

    /// <summary>
    /// The edges into the lifts' shafts. The graph is baked without the cabins, so it walks through their pits and
    /// drops down their shafts. Nobody goes in there: the cabin is in the way, or it comes down on him. The edges that
    /// lead out are not among them.
    /// </summary>
    public static List<int> ShaftEdges(NavGraph graph, IReadOnlyList<NavLift> lifts)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(lifts);
        var edges = new List<int>();
        if (lifts.Count == 0) return edges;
        var inside = new HashSet<int>();
        for (int n = 0; n < graph.NodeCount; n++)
            foreach (NavLift lift in lifts)
                if (lift.InShaft(graph.Node(n).Floor)) inside.Add(n);
        for (int n = 0; n < graph.NodeCount && inside.Count > 0; n++)
        {
            if (inside.Contains(n)) continue;
            int e = graph.FirstEdge(n);
            foreach ((int next, _, _, _) in graph.EdgesOf(n))
            {
                if (inside.Contains(next)) edges.Add(e);
                e++;
            }
        }

        return edges;
    }

    /// <summary>The time a ride takes on average, from the landing to the other landing (s).</summary>
    public static float Seconds(NavLift lift, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(lift);
        float ride = lift.RideSeconds(from, to) + 2f * DoorSeconds;
        return 0.5f * (PressSeconds + ride) + 2f * StepSeconds + PressSeconds + ride;
    }
}
