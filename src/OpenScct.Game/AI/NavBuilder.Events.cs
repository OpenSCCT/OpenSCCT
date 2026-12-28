using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

public sealed partial class NavBuilder
{
    /// <summary>How far apart the ways through one wall lie (uu), and how many of them there may be.</summary>
    private const float BreachSpread = 128f;
    private const int MaxBreaches = 8;

    /// <summary>The longest walk through a breach, in cells: the rubble of a wall has no nodes of its own.</summary>
    private const int LongestBreach = 10;

    /// <summary>The colliders a mesh swap takes away have the first bit of these and not the second (CSRC.variants).</summary>
    private const int IntactMesh = 1, TriggeredMesh = 2;

    /// <summary>
    /// The walks that open when a map event swaps <paramref name="wall"/>'s mesh for its broken one (the digger's wall
    /// of Factory, the blown wall of Orphanage). The wall's colliders are swapped for the search and put back.
    /// </summary>
    internal static List<Way> WaysThroughEvents(NavGraph graph, CollisionWorld world, IReadOnlyList<SGamePlayObject> walls, float detour)
    {
        var ways = new List<Way>();
        if (walls.Count == 0) return ways;
        NavBuilder b = Over(graph, world);
        foreach (SGamePlayObject wall in walls) b.WaysThroughEvent(graph, world, wall, detour, ways);
        return ways;
    }

    private void WaysThroughEvent(NavGraph graph, CollisionWorld world, SGamePlayObject wall, float detour, List<Way> ways)
    {
        var colliders = new List<int>();
        world.GetActorColliders(wall, colliders);
        var before = new List<(int Collider, bool Enabled)>();
        FVector min = new(float.MaxValue, float.MaxValue, float.MaxValue), max = new(float.MinValue, float.MinValue, float.MinValue);
        foreach (int c in colliders)
        {
            int variants = world.GetColliderVariants(c);
            ColliderInfo info = world.GetCollider(c);
            before.Add((c, info.Enabled));
            if (!info.Enabled || (variants & IntactMesh) == 0 || (variants & TriggeredMesh) != 0) continue;
            min = new FVector(MathF.Min(min.X, info.Min.X), MathF.Min(min.Y, info.Min.Y), MathF.Min(min.Z, info.Min.Z));
            max = new FVector(MathF.Max(max.X, info.Max.X), MathF.Max(max.Y, info.Max.Y), MathF.Max(max.Z, info.Max.Z));
        }

        if (min.X > max.X) return;
        var open = new List<(int From, int To, float Length)>();
        SGamePlayObject[] walls = [wall];
        FindShut(min, max, walls, open);
        if (open.Count == 0) return;
        try
        {
            foreach (int c in colliders)
            {
                int variants = world.GetColliderVariants(c);
                if (variants != 0) world.SetColliderEnabled(c, (variants & TriggeredMesh) != 0);
            }

            open.RemoveAll(o => !WalksOver(_nodes[o.From].Floor, _nodes[o.To].Floor, 2 * (int)MathF.Round(o.Length / _profile.Spacing)));
        }
        finally
        {
            foreach ((int c, bool enabled) in before) world.SetColliderEnabled(c, enabled);
        }

        var path = new List<NavStep>();
        var looked = new List<FVector>();
        int breaches = 0;
        foreach ((int from, int to, float length) in open)
        {
            FVector p = graph.Node(from).Floor, q = graph.Node(to).Floor, middle = (p + q) * 0.5f;
            if (looked.Exists(t => (t - middle).SizeSquared() < BreachSpread * BreachSpread)) continue;
            looked.Add(middle);
            if (graph.FindPath(from, to, path, maxCost: detour) && graph.FindPath(to, from, path, maxCost: detour)) continue;
            ways.Add(new Way(from, to, NavEdgeKind.Walk, length, null, walls));
            ways.Add(new Way(to, from, NavEdgeKind.Walk, length, null, walls));
            if (++breaches >= MaxBreaches) break;
        }
    }

    /// <summary>Pairs of nodes two to ten cells apart near the box with one of the walls between them, nearest first.</summary>
    private void FindShut(FVector min, FVector max, SGamePlayObject[] walls, List<(int From, int To, float Length)> open)
    {
        ReadOnlySpan<(int X, int Y)> directions = [(1, 0), (0, 1)];
        float reach = LongestBreach * _profile.Spacing, h = _profile.StandingHeight;
        for (int from = 0; from < _nodes.Count; from++)
        {
            FVector p = _nodes[from].Floor;
            if (!_nodes[from].Standing || p.X < min.X - reach || p.X > max.X + reach || p.Y < min.Y - reach || p.Y > max.Y + reach ||
                p.Z < min.Z - 2f * h || p.Z > max.Z) continue;
            (int ix, int iy) = ColumnOf(p);
            foreach ((int dx, int dy) in directions)
            {
                for (int k = 2; k <= LongestBreach; k++)
                {
                    if (!_columns.TryGetValue((ix + dx * k, iy + dy * k), out List<int>? column)) continue;
                    int to = column.FindIndex(n => _nodes[n].Standing && MathF.Abs(_nodes[n].Floor.Z - p.Z) <= _profile.StepUp);
                    if (to < 0) continue;
                    to = column[to];
                    FVector q = _nodes[to].Floor;
                    if (Between(p, q, MathF.Max(p.Z, q.Z), walls).Length == 0) continue;
                    open.Add((from, to, (q - p).Size2D()));
                    break;
                }
            }
        }

        open.Sort((a, b) => a.Length != b.Length ? a.Length.CompareTo(b.Length) : a.From != b.From ? a.From.CompareTo(b.From) : a.To.CompareTo(b.To));
    }

    /// <summary>A standing body gets from <paramref name="a"/> to <paramref name="b"/> over uneven floor, no step too high.</summary>
    private bool WalksOver(FVector a, FVector b, int samples)
    {
        var body = new FVector(_profile.Radius, _profile.Radius, FloorProbe.Z);
        FVector last = a;
        for (int i = 1; i <= samples; i++)
        {
            FVector point = a + (b - a) * (i / (float)samples);
            if (FloorNear(point, last.Z + _profile.StepUp, last.Z - _profile.StepUp, body) is not { } height) return false;
            point.Z = height;
            if (!Sweep(last, point, MathF.Max(last.Z, height), _profile.StandingHeight)) return false;
            last = point;
        }

        return MathF.Abs(last.Z - b.Z) <= _profile.StepUp;
    }
}
