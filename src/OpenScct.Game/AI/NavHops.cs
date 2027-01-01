using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenScct.Content;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>
/// Adds short climbs that the stored graphs lack to a side's graph in memory (docs/AI.md, "Short climbs"). Removes
/// vaults that the game refuses.
/// </summary>
public static class NavHops
{
    /// <summary>Graphs with climbs added, by their original. Matches on one map share them.</summary>
    private static readonly ConditionalWeakTable<NavGraph, NavGraph> Widened = new();

    /// <summary>The graph with its short climbs, or <paramref name="graph"/> itself when it needs none.</summary>
    public static NavGraph Add(NavGraph graph, ICollisionWorld collision, IReadOnlyList<GERecord> ges, byte mask)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(collision);
        ArgumentNullException.ThrowIfNull(ges);
        if (graph.NodeCount == 0) return graph;
        lock (Widened)
        {
            if (Widened.TryGetValue(graph, out NavGraph? known)) return known;
        }

        NavGraph sound = NavBuilder.WithoutShutVaults(graph, collision);
        List<(NavLink Link, float Cost)> hops = NavBuilder.ShortClimbs(sound, collision, ges, mask);
        NavGraph wide = sound;
        if (hops.Count > 0)
        {
            var links = new List<NavLink>(hops.Count);
            var edges = new List<(int From, int To, NavEdgeKind Kind, float Cost, int Link)>(hops.Count);
            foreach ((NavLink link, float cost) in hops)
            {
                edges.Add((link.From, link.To, link.Kind, cost, sound.Links.Count + links.Count));
                links.Add(link);
            }

            wide = sound.With(edges, links, out _);
        }

        lock (Widened)
        {
            if (Widened.TryGetValue(graph, out NavGraph? known)) return known;
            Widened.Add(graph, wide);
        }

        return wide;
    }
}
