using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.Svm;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>A way through joined crawlspaces, from floor outside one opening to floor outside another.</summary>
/// <param name="Link">The crawl's index in the graph's links.</param>
/// <param name="Points">Floor points along the centre lines. The first and last are outside.</param>
public sealed record NavCrawlWay(int Link, FVector[] Points);

/// <summary>
/// Adds the ways through crawlspaces to the spies' graph in memory. Stored graphs lack them, because a crouched body
/// does not fit there.
/// </summary>
public static class NavCrawls
{
    /// <summary>Distances outside an opening at which a crawl may start or end (uu), tried in order.</summary>
    private static readonly float[] Outside = [40f, 56f, 72f];

    /// <summary>Largest gap between joined spaces (uu).</summary>
    private const float JoinSlack = 8f;

    /// <summary>Cost of getting down and up again (s).</summary>
    private const float StanceSeconds = 1.5f;

    private static readonly ConditionalWeakTable<NavGraph, NavGraph> Widened = new();

    /// <summary>The side's graph with the crawls added, or the graph itself when there are none.</summary>
    public static NavGraph Add(NavGraph graph, Level level, ICollisionWorld collision, bool spy, List<NavCrawlWay> ways)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(collision);
        ArgumentNullException.ThrowIfNull(ways);
        ways.Clear();
        if (!spy || graph.NodeCount == 0 || level.GetService<CrawlField>() is not { } field) return graph;

        var mouths = new List<Mouth>();
        for (int i = 0; i < field.Spaces.Count; i++)
        {
            foreach (int side in (int[])[-1, 1])
            {
                if (Find(graph, collision, field.Spaces[i], side) is { } found) mouths.Add(found with { Space = i });
            }
        }

        var links = new List<NavLink>();
        var edges = new List<(int From, int To, NavEdgeKind Kind, float Cost, int Link)>();
        for (int a = 0; a < mouths.Count; a++)
        for (int b = 0; b < mouths.Count; b++)
        {
            if (a == b || Between(field.Spaces, mouths[a], mouths[b]) is not { } points) continue;
            float length = 0f;
            for (int k = 1; k < points.Length; k++)
            {
                length += (points[k] - points[k - 1]).Size();
            }

            int link = graph.Links.Count + links.Count;
            links.Add(new NavLink(NavEdgeKind.Crawl, mouths[a].Node, mouths[b].Node, points[0], NavFollower.YawTo(points[0], points[1]),
                points[^1], -1, points[^1].Z - points[0].Z));
            edges.Add((mouths[a].Node, mouths[b].Node, NavEdgeKind.Crawl, (length / Crawling.Speed + StanceSeconds) * AiK.RunSpeed, link));
            ways.Add(new NavCrawlWay(link, points));
        }

        if (links.Count == 0) return graph;
        lock (Widened)
        {
            NavGraph wide = graph.With(edges, links, out _);
            if (Widened.TryGetValue(graph, out NavGraph? known) && known.SameEdges(wide)) return known;
            Widened.AddOrUpdate(graph, wide);
            return wide;
        }
    }

    private sealed record Mouth(int Space, FVector Edge, FVector Out, int Node);

    /// <summary>An opening with room for a crouched spy outside and a graph node to reach it from, or null.</summary>
    private static Mouth? Find(NavGraph graph, ICollisionWorld collision, CrawlSpace space, int side)
    {
        NavProfile p = graph.Profile;
        FVector edge = space.At(side * space.Length * 0.5f);
        const ETraceFlags flags = ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry |
            ETraceFlags.TRACE_Volumes | ETraceFlags.TRACE_Others;
        var body = new FVector(p.Radius, p.Radius, p.CrouchHeight - p.StepUp * 0.25f);
        var near = new List<int>();
        foreach (float off in Outside)
        {
            FVector spot = edge + space.Axis * (side * off);
            if (!collision.LineCheck(out FCheckResult floor, NavBuilder.CollisionProbe, spot - new FVector(0f, 0f, Crawling.StepHeight + 8f),
                spot + new FVector(0f, 0f, Crawling.StepHeight), default, flags)) continue;
            spot.Z = floor.Location.Z;
            FVector middle = spot + new FVector(0f, 0f, p.CrouchHeight + p.StepUp * 0.25f + 2f);
            if (collision.PointCheck(out _, NavBuilder.CollisionProbe, middle, body, flags)) continue;

            // The way out must be open. A space can also end at a wall with floor behind it.
            float low = MathF.Max(spot.Z, edge.Z) + 4f, high = edge.Z + 2f * Crawling.HalfHeight - 2f;
            var slot = new FVector(p.Radius, p.Radius, (high - low) * 0.5f);
            if (collision.LineCheck(out _, NavBuilder.CollisionProbe, new FVector(spot.X, spot.Y, (low + high) * 0.5f),
                new FVector(edge.X, edge.Y, (low + high) * 0.5f), slot, flags)) continue;

            graph.NodesNear(spot, p.Spacing * 4f, near);
            int best = -1;
            float nearest = float.MaxValue;
            foreach (int n in near)
            {
                FVector at = graph.Node(n).Floor;
                float d = (at - spot).SizeSquared();
                if (d >= nearest || MathF.Abs(at.Z - spot.Z) > p.StepUp) continue;
                FVector from = at + new FVector(0f, 0f, middle.Z - spot.Z), to = middle;
                from.Z = to.Z = MathF.Max(from.Z, to.Z);
                if (collision.LineCheck(out _, NavBuilder.CollisionProbe, to, from, body, flags)) continue;
                best = n;
                nearest = d;
            }

            if (best >= 0) return new Mouth(-1, edge, spot, best);
        }

        return null;
    }

    /// <summary>Points of the shortest chain of joined spaces between two openings, or null.</summary>
    private static FVector[]? Between(IReadOnlyList<CrawlSpace> spaces, Mouth a, Mouth b)
    {
        if (a.Space == b.Space) return [a.Out, a.Edge, b.Edge, b.Out];
        var before = new Dictionary<int, int> { [a.Space] = -1 };
        var open = new Queue<int>();
        open.Enqueue(a.Space);
        while (open.TryDequeue(out int at) && at != b.Space)
        {
            for (int n = 0; n < spaces.Count; n++)
            {
                if (!before.ContainsKey(n) && Joint(spaces[at], spaces[n], out _, out _))
                {
                    before[n] = at;
                    open.Enqueue(n);
                }
            }
        }

        if (!before.ContainsKey(b.Space)) return null;
        var points = new List<FVector> { b.Out, b.Edge };
        for (int at = b.Space; before[at] >= 0; at = before[at])
        {
            Joint(spaces[at], spaces[before[at]], out FVector here, out FVector there);
            points.Add(here);
            if (NavFollower.Horizontal(here - there) > JoinSlack) points.Add(there);
        }

        points.Add(a.Edge);
        points.Add(a.Out);
        points.Reverse();
        return [.. points];
    }

    /// <summary>Finds where the centre lines of two spaces meet. False when they do not touch.</summary>
    private static bool Joint(CrawlSpace s, CrawlSpace t, out FVector onS, out FVector onT)
    {
        float hs = s.Length * 0.5f, ht = t.Length * 0.5f;
        FVector d = t.Location - s.Location;
        float cross = s.Axis.X * t.Axis.Y - s.Axis.Y * t.Axis.X;
        float a, b;
        if (MathF.Abs(cross) > 0.1f)
        {
            a = Math.Clamp((d.X * t.Axis.Y - d.Y * t.Axis.X) / cross, -hs, hs);
            b = Math.Clamp((s.At(a) - t.Location) | t.Axis, -ht, ht);
            a = Math.Clamp((t.At(b) - s.Location) | s.Axis, -hs, hs);
        }
        else
        {
            float along = d | s.Axis;
            float lo = MathF.Max(-hs, along - ht), hi = MathF.Min(hs, along + ht);
            a = Math.Clamp((lo + hi) * 0.5f, -hs, hs);
            b = Math.Clamp((s.At(a) - t.Location) | t.Axis, -ht, ht);
        }

        onS = s.At(a);
        onT = t.At(b);
        return Near(s, onT) || Near(t, onS);
    }

    private static bool Near(CrawlSpace s, FVector p)
    {
        FVector l = s.Local(p);
        return MathF.Abs(l.X) <= s.Length * 0.5f + JoinSlack && MathF.Abs(l.Y) <= s.Width * 0.5f + JoinSlack &&
            MathF.Abs(l.Z) <= Crawling.StepHeight;
    }
}
