using System;
using System.Collections.Generic;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

public sealed partial class NavBuilder
{
    /// <summary>A way through breakable objects: an edge the graph lacks, and what closes it.</summary>
    internal readonly record struct Way(int From, int To, NavEdgeKind Kind, float Cost, NavLink? Link, SGamePlayObject[] Boards);

    /// <summary>How far from a board a hop's rail may lie, and how far apart the ends of a walk through a doorway (uu).</summary>
    private const float BoardReach = 140f;
    private const float DoorwaySpan = 200f;

    /// <summary>
    /// The ways that open when <paramref name="boards"/> break: a spy's hops over the rails near them and short walks
    /// across them, each tested with the builder's own rules in <paramref name="see"/>, the collision without the
    /// boards. A way the graph already has (or one within <paramref name="detour"/> of cost) is left out.
    /// </summary>
    internal static List<Way> WaysThrough(NavGraph graph, ICollisionWorld see, IReadOnlyList<SGamePlayObject> boards,
        IReadOnlyList<GERecord> ges, byte mask, int walksPerBoard, float detour)
    {
        var b = new NavBuilder(see, graph.Profile, graph.Origin, graph.Origin);
        for (int n = 0; n < graph.NodeCount; n++)
        {
            b._nodes.Add(graph.Node(n));
            var column = b.ColumnOf(graph.Node(n).Floor);
            if (!b._columns.TryGetValue(column, out List<int>? list)) b._columns[column] = list = new List<int>(2);
            list.Add(n);
        }

        var ways = new List<Way>();
        var path = new List<NavStep>();
        bool Known(int from, int to) => graph.FindPath(from, to, path, maxCost: detour);
        if (graph.Profile.Traversal)
        {
            foreach (GERecord ge in ges)
            {
                if (ge.Kind != GEKind.LG || !ge.IsActive(mask) || ge.Platform == GEPlatform.PS2Only || !NearBoard(ge, boards)) continue;
                b._found = new List<(NavLink Link, float Cost)>();
                b.AddBarrierHops(ge);
                foreach ((NavLink link, float cost) in b._found)
                {
                    SGamePlayObject[] closing = b.Between(link.Start, link.Start + (link.End - link.Start), link.Start.Z + link.Height + 4f, boards);
                    if (closing.Length > 0 && !Known(link.From, link.To)) ways.Add(new Way(link.From, link.To, link.Kind, cost, link, closing));
                }
            }
        }

        var near = new List<int>();
        var pairs = new List<(float Length, int From, int To)>();
        foreach (SGamePlayObject board in boards)
        {
            // Nodes from two bodies under the object's middle to a step above it: it may hang anywhere in the doorway.
            graph.NodesNear(board.Location - new FVector(0f, 0f, 100f), DoorwaySpan * 0.75f, near);
            pairs.Clear();
            foreach (int from in near)
            {
                FVector p = graph.Node(from).Floor;
                foreach (int to in near)
                {
                    FVector q = graph.Node(to).Floor;
                    float across = (p.X - board.Location.X) * (q.X - board.Location.X) + (p.Y - board.Location.Y) * (q.Y - board.Location.Y);
                    float length = (q - p).Size2D();
                    if (from < to && across < 0f && length <= DoorwaySpan && MathF.Abs(q.Z - p.Z) <= graph.Profile.StepUp &&
                        graph.Node(from).Standing && graph.Node(to).Standing) pairs.Add((length, from, to));
                }
            }

            pairs.Sort();
            int taken = 0;
            foreach ((float length, int from, int to) in pairs)
            {
                if (taken >= walksPerBoard) break;
                FVector p = graph.Node(from).Floor, q = graph.Node(to).Floor;
                float z = MathF.Max(p.Z, q.Z), h = graph.Profile.StandingHeight;
                if (!b.Sweep(p, q, z, h) || b.Between(p, q, z, boards) is not { Length: > 0 } closing ||
                    !b.ContinuousStep(p, q, Math.Max(1, (int)(length / graph.Profile.Spacing)))) continue;
                if (Known(from, to) && Known(to, from)) break;
                ways.Add(new Way(from, to, NavEdgeKind.Walk, length, null, closing));
                ways.Add(new Way(to, from, NavEdgeKind.Walk, length, null, closing));
                taken++;
            }
        }

        return ways;
    }

    private static bool NearBoard(GERecord ge, IReadOnlyList<SGamePlayObject> boards)
    {
        foreach (SGamePlayObject board in boards)
        {
            FVector along = ge.P1 - ge.P0;
            float t = Math.Clamp(((board.Location - ge.P0) | along) / MathF.Max(along.SizeSquared(), 1f), 0f, 1f);
            FVector off = board.Location - (ge.P0 + along * t);
            if (off.Size2D() < BoardReach && MathF.Abs(off.Z) < 200f) return true;
        }

        return false;
    }

    /// <summary>The boards a standing body meets from <paramref name="a"/> to <paramref name="b"/> with its feet at <paramref name="z"/>.</summary>
    private SGamePlayObject[] Between(FVector a, FVector b, float z, IReadOnlyList<SGamePlayObject> boards)
    {
        float h = _profile.StandingHeight;
        var hits = new List<FCheckResult>();
        _world.MultiLineCheck(hits, CollisionProbe, new FVector(b.X, b.Y, z + Lift(h)), new FVector(a.X, a.Y, z + Lift(h)), Body(h), WorldFlags);
        var met = new List<SGamePlayObject>();
        foreach (SGamePlayObject board in boards)
        {
            if (hits.Exists(hit => ReferenceEquals(hit.Actor, board))) met.Add(board);
        }

        return met.ToArray();
    }
}
