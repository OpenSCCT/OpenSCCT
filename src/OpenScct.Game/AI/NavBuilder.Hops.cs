using System;
using System.Collections.Generic;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

public sealed partial class NavBuilder
{
    /// <summary>A part of the map with this many nodes is worth a climb (some 280 by 280 uu of floor).</summary>
    private const int WorthwhileNodes = 80;

    /// <summary>Links between the same two parts of the map start at least this far apart (uu).</summary>
    private const float HopSpread = 96f;

    /// <summary>
    /// The climbs that open a part of the map the graph cannot reach from where they start: hops onto steps, low
    /// ledges, rails and short fences, tested with the builder's own rules.
    /// </summary>
    internal static List<(NavLink Link, float Cost)> ShortClimbs(NavGraph graph, ICollisionWorld world, IReadOnlyList<GERecord> ges, byte mask)
    {
        NavBuilder b = Over(graph, world);
        var parts = new NavParts(graph);
        var found = new List<(NavLink Link, float Cost)>[Slices(graph.NodeCount)];
        b.InSlices(graph.NodeCount, SliceNodes, (view, first, end) =>
        {
            NavBuilder part = b.PartOn(view);
            part.AddStepHops(first, end, parts);
            found[first / SliceNodes] = part._found!;
        });

        var all = new List<(NavLink Link, float Cost)>();
        foreach (var slice in found) all.AddRange(slice);
        if (graph.Profile.Traversal)
        {
            b._found = all;
            foreach (GERecord ge in ges)
            {
                if (!ge.IsActive(mask) || ge.Platform == GEPlatform.PS2Only) continue;
                if (ge.Kind == GEKind.LG)
                {
                    b.AddLedgeHops(ge, parts);
                    b.AddBarrierHops(ge, AiK.BarrierHopRise, graph.Profile.SafeDrop);
                }
                else if (ge.Kind == GEKind.FENCE && (ge.P1 - ge.P0).Size2D() < 2f * (80f + graph.Profile.Radius))
                {
                    b.AddFence(ge, AiK.FenceEndMargin);
                }
                else if (ge.Kind == GEKind.ZL)
                {
                    // A line that starts out of reach is taken where it passes over a roof or a walkway.
                    float length = (ge.P1 - ge.P0).Size2D();
                    for (float t = 236f; t < length - 400f; t += 200f) b.AddZip(ge, t, t + 184f);
                }
            }
        }

        List<(NavLink Link, float Cost)> kept = parts.Worthwhile(all, WorthwhileNodes, HopSpread);
        if (graph.Profile.Traversal)
        {
            AddLongRides(graph, b, ges, mask, kept);
        }

        return kept;
    }

    /// <summary>
    /// The zip lines the graph has no ride on, taken where they first pass over a floor and left at the ledge they end
    /// at. A long ride is worth having even where a walk leads to the same place: it goes past the whole map.
    /// </summary>
    private static void AddLongRides(NavGraph graph, NavBuilder b, IReadOnlyList<GERecord> ges, byte mask, List<(NavLink Link, float Cost)> kept)
    {
        var ridden = new HashSet<int>();
        foreach (NavLink link in graph.Links)
        {
            if (link.Kind == NavEdgeKind.ZipLine) ridden.Add(link.GE);
        }

        foreach ((NavLink link, _) in kept)
        {
            if (link.Kind == NavEdgeKind.ZipLine) ridden.Add(link.GE);
        }

        b._found = kept;
        foreach (GERecord ge in ges)
        {
            if (ge.Kind != GEKind.ZL || !Active(ge, mask) || ge.Platform == GEPlatform.PS2Only || ridden.Contains(ge.Index)) continue;
            float length = (ge.P1 - ge.P0).Size2D();
            for (float t = 24f; t < length - 400f && !b.AddZip(ge, t, t + 184f, ges, mask); t += 200f)
            {
            }
        }
    }

    /// <summary>
    /// Hops from the nodes <paramref name="first"/> to <paramref name="end"/> onto a floor up to three cells on that a
    /// standing jump against its side gets onto.
    /// </summary>
    private void AddStepHops(int first, int end, NavParts parts)
    {
        ReadOnlySpan<(int X, int Y)> directions = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];
        float most = _profile.Traversal ? AiK.SpyHopRise : AiK.MercHopRise;
        for (int from = first; from < end; from++)
        {
            if (!_nodes[from].Standing) continue;
            FVector a = _nodes[from].Floor;
            (int ix, int iy) = ColumnOf(a);
            foreach ((int dx, int dy) in directions)
            {
                int found = -1;
                for (int k = 1; k <= 3 && found < 0; k++)
                {
                    if (!_columns.TryGetValue((ix + dx * k, iy + dy * k), out List<int>? column)) continue;
                    foreach (int to in column)
                    {
                        float rise = _nodes[to].Floor.Z - a.Z;
                        if (rise > _profile.StepUp && rise <= most && _nodes[to].Standing && !parts.Same(from, to)) found = to;
                    }
                }

                if (found < 0) continue;
                FVector b = _nodes[found].Floor;
                TryHop(from, found, a, Flat(b - a), b, crouchedTop: false, ge: -1);
            }
        }
    }

    /// <summary>Hops onto a ledge too low for the pull-up of <see cref="AddLedge"/>: by the feet or the waist.</summary>
    private void AddLedgeHops(GERecord ge, NavParts parts)
    {
        FVector along = ge.P1 - ge.P0;
        float length = along.Size2D(), margin = AiK.LedgeEndMargin + _profile.Radius;
        if (length < 2f * (_profile.Radius + 2f) || MathF.Abs(along.Z) > 8f) return;
        // The mouth of a duct has an edge hardly wider than the body: its middle is the one place to climb it.
        bool narrow = length < 2f * margin;
        along = Flat(along);
        FVector side = new(-along.Y, along.X, 0f);
        int samples = narrow ? 1 : (int)MathF.Ceiling((length - 2f * margin) / _profile.Radius) + 1;
        for (int i = 0; i < samples; i++)
        {
            FVector at = ge.P0 + along * (samples == 1 ? length * 0.5f : margin + (length - 2f * margin) * i / (samples - 1));
            for (int way = -1; way <= 1; way += 2)
            {
                FVector inward = side * way;
                FVector stand = at - inward * 45f;
                if (FloorNear(at + inward * 40f, at.Z + 20f, at.Z - 20f) is not { } top ||
                    FloorNear(stand, at.Z - _profile.StepUp - 4f, at.Z - AiK.LedgeReach) is not { } bottom) continue;
                float rise = at.Z - bottom;
                // The builder's own pull-ups cover what lies between.
                if (!narrow && rise > AiK.LedgeJumpMin && rise <= AiK.LedgeJumpMax) continue;
                stand.Z = bottom;
                int from = NearestTo(stand, 40f), to = NearestTo(new FVector(at.X, at.Y, top) + inward * 50f, 48f);
                if (from < 0 || to < 0 || !_nodes[from].Standing || parts.Same(from, to)) continue;
                TryHop(from, to, stand, inward, _nodes[to].Floor, crouchedTop: rise > AiK.FeetLedgeRise, ge.Index);
            }
        }
    }

    private static FVector Flat(FVector v) => new FVector(v.X, v.Y, 0f).SafeNormal();

    /// <summary>
    /// Adds the hop from <paramref name="stand"/> facing <paramref name="forward"/> onto <paramref name="top"/> when a
    /// body is stopped by the step, has room to rise in front of it, and room to go over and stand on it.
    /// </summary>
    private void TryHop(int from, int to, FVector stand, FVector forward, FVector top, bool crouchedTop, int ge)
    {
        float h = _profile.StandingHeight, rise = top.Z - stand.Z;
        FVector body = stand + new FVector(0f, 0f, Lift(h));
        // The step itself stops the walker close in front, on floor that goes on up to it.
        if (!_world.LineCheck(out FCheckResult wall, CollisionProbe, body + forward * 64f, body, Body(h), WorldFlags) || wall.bStartPenetrating) return;
        FVector foot = stand + forward * (64f * wall.Time);
        if (FloorNear(foot, stand.Z + _profile.StepUp, stand.Z - _profile.StepUp) is null) return;
        FVector up = new(foot.X, foot.Y, stand.Z);
        FVector high = up + new FVector(0f, 0f, rise);
        float over = crouchedTop && !Sweep(high, top, top.Z, h) ? _profile.CrouchHeight : h;
        // A spy does not land on a thin rail of this height: the same jump vaults it (AddBarrierHops).
        if (_profile.Traversal && ge >= 0 && rise > h - 5f && rise < AiK.BarrierHopRise + 2f &&
            FloorNear(top + forward * 90f, top.Z + 20f, top.Z - 85f) is null && VaultsFrom(foot, forward, top.Z)) return;
        // The pull by the waist starts with the body lower than the top: only the head must be free above it.
        var head = new FVector(0f, 0f, Lift(over));
        if (_world.LineCheck(out _, CollisionProbe, high + head, up + head, Body(over), AnyHit) || !Sweep(high, top, top.Z, over)) return;
        AddLink(new NavLink(NavEdgeKind.HopUp, from, to, stand, FaceYaw(forward), top, ge, rise),
            (top - stand).Size2D() + (rise > AiK.SpyHopRise ? 2.5f : 1.5f) * AiK.CrouchSpeed);
    }
}

/// <summary>
/// The parts of a graph that plain walking joins, and which parts lead to which: tells whether a new climb opens
/// anything.
/// </summary>
internal sealed class NavParts
{
    private readonly int[] _part;
    private readonly int[] _size;
    private readonly HashSet<(int From, int To)> _ways = new();

    public NavParts(NavGraph graph)
    {
        int[] root = new int[graph.NodeCount];
        for (int n = 0; n < root.Length; n++) root[n] = n;
        int Find(int n)
        {
            while (root[n] != n) n = root[n] = root[root[n]];
            return n;
        }

        for (int n = 0; n < root.Length; n++)
        {
            foreach ((int to, NavEdgeKind kind, _, _) in graph.EdgesOf(n))
            {
                if (kind is NavEdgeKind.Walk or NavEdgeKind.Crouch) root[Find(n)] = Find(to);
            }
        }

        _part = new int[root.Length];
        var number = new Dictionary<int, int>();
        var size = new List<int>();
        for (int n = 0; n < root.Length; n++)
        {
            int r = Find(n);
            if (!number.TryGetValue(r, out int part))
            {
                number[r] = part = size.Count;
                size.Add(0);
            }

            _part[n] = part;
            size[part]++;
        }

        _size = size.ToArray();
        for (int n = 0; n < root.Length; n++)
        {
            foreach ((int to, NavEdgeKind kind, _, _) in graph.EdgesOf(n))
            {
                if (_part[to] != _part[n]) _ways.Add((_part[n], _part[to]));
            }
        }
    }

    /// <summary>Walking alone joins the two nodes.</summary>
    public bool Same(int a, int b) => _part[a] == _part[b];

    /// <summary>
    /// The links that lead, with the other links' help, to a part of <paramref name="nodes"/> nodes or more that the
    /// graph does not reach from where they start. Links between the same two parts are kept <paramref name="spread"/>
    /// uu apart.
    /// </summary>
    public List<(NavLink Link, float Cost)> Worthwhile(List<(NavLink Link, float Cost)> links, int nodes, float spread)
    {
        var kept = new List<(NavLink Link, float Cost)>();
        if (links.Count == 0) return kept;
        var large = new List<int>();
        for (int p = 0; p < _size.Length; p++) if (_size[p] >= nodes) large.Add(p);
        ulong[][] now = Reach(large, _ways);
        var ways = new HashSet<(int, int)>(_ways);
        foreach ((NavLink link, _) in links) ways.Add((_part[link.From], _part[link.To]));
        ulong[][] then = Reach(large, ways);
        var taken = new Dictionary<(int, int), List<FVector>>();
        foreach ((NavLink link, float cost) in links)
        {
            int from = _part[link.From], to = _part[link.To];
            bool opens = false;
            for (int w = 0; w < now[from].Length && !opens; w++) opens = (then[to][w] & ~now[from][w]) != 0;
            if (!opens) continue;
            if (!taken.TryGetValue((from, to), out List<FVector>? at)) taken[(from, to)] = at = new List<FVector>();
            if (at.Exists(p => (p - link.Start).SizeSquared() < spread * spread)) continue;
            at.Add(link.Start);
            kept.Add((link, cost));
        }

        return kept;
    }

    /// <summary>For each part, the large parts it leads to (a bit each).</summary>
    private ulong[][] Reach(List<int> large, HashSet<(int From, int To)> ways)
    {
        var into = new List<int>[_size.Length];
        foreach ((int from, int to) in ways) (into[to] ??= new List<int>()).Add(from);
        var reach = new ulong[_size.Length][];
        int words = (large.Count + 63) / 64;
        for (int p = 0; p < reach.Length; p++) reach[p] = new ulong[words];
        var open = new Stack<int>();
        for (int i = 0; i < large.Count; i++)
        {
            ulong bit = 1UL << (i & 63);
            open.Push(large[i]);
            reach[large[i]][i >> 6] |= bit;
            while (open.TryPop(out int p))
            {
                if (into[p] is not { } before) continue;
                foreach (int from in before)
                {
                    if ((reach[from][i >> 6] & bit) != 0) continue;
                    reach[from][i >> 6] |= bit;
                    open.Push(from);
                }
            }
        }

        return reach;
    }
}
