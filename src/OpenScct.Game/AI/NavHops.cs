using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenScct.Content;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>
/// Adds the short climbs the stored graphs lack to a side's graph in memory (the stored graph is left as it is, so
/// caches and downloaded packs stay good): hops onto steps and low ledges, vaults over rails with a lower floor behind
/// them, and climbs over fences too short for the builder's margin. Only climbs that open a part of the map are
/// added. On some maps the spies' way out of their spawn is one of these. Vaults that the game's own test turns down
/// are taken out.
/// </summary>
public static class NavHops
{
    /// <summary>The graphs with climbs added, by the graph they came from: the matches of one map share them.</summary>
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
