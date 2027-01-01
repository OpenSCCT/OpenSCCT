using System;
using System.Collections.Generic;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Movement;
using OpenScct.Physics.Traversal;

namespace OpenScct.Game.AI;

/// <summary>
/// Builds a <see cref="NavGraph"/> from a map's collision and GEs (docs/AI.md "Navigation"). Poles get no links,
/// because movement has no pole states and no map has a POLE GE. The result never depends on the processor count.
/// </summary>
public sealed partial class NavBuilder
{
    // What a walking pawn collides with, except pawns and movers. Doors are opened when reached.
    private const ETraceFlags WorldFlags = ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry |
        ETraceFlags.TRACE_Volumes | ETraceFlags.TRACE_Others;

    // For tests that only need to know whether something is in the way.
    private const ETraceFlags AnyHit = WorldFlags | ETraceFlags.TRACE_StopAtFirstHit;

    // The pawn makes queries ignore decorative meshes that do not block players.
    private sealed class NavigationPawn : Pawn;

    internal static readonly Pawn CollisionProbe = new NavigationPawn
    {
        bIsAPawn = true, bCollideWorld = true, bCollideActors = true, bBlockActors = true, bBlockPlayers = true,
    };

    private static readonly FVector FloorProbe = new(4f, 4f, 2f);

    private readonly ICollisionWorld _world;
    private readonly NavProfile _profile;
    private readonly FVector _min;
    private readonly FVector _max;
    private readonly int _nx;
    private readonly int _ny;
    private readonly List<NavNode> _nodes = new();
    private readonly Dictionary<(int X, int Y), List<int>> _columns = new();
    private readonly List<List<(int To, NavEdgeKind Kind, float Cost, int Link)>> _edges = new();
    private readonly List<NavLink> _links = new();
    private readonly Pawn _ledgeProbe;
    private readonly List<GEHit> _ledgeHits = new();

    /// <summary>A builder over a finished graph's nodes, to find additions to it.</summary>
    private static NavBuilder Over(NavGraph graph, ICollisionWorld world)
    {
        var b = new NavBuilder(world, graph.Profile, graph.Origin, graph.Origin);
        for (int n = 0; n < graph.NodeCount; n++)
        {
            b._nodes.Add(graph.Node(n));
            var column = b.ColumnOf(graph.Node(n).Floor);
            if (!b._columns.TryGetValue(column, out List<int>? list)) b._columns[column] = list = new List<int>(2);
            list.Add(n);
        }

        return b;
    }

    private NavBuilder(ICollisionWorld world, NavProfile profile, FVector min, FVector max)
    {
        _world = world;
        _profile = profile;
        _ledgeProbe = new NavigationPawn
        {
            bIsAPawn = true, bCollideWorld = true, bCollideActors = true, bBlockActors = true, bBlockPlayers = true,
            CollisionRadius = profile.Radius, CollisionHeight = profile.StandingHeight, CrouchHeight = profile.CrouchHeight,
        };
        _min = min;
        _max = max;
        _nx = Math.Max(1, (int)((max.X - min.X) / profile.Spacing) + 1);
        _ny = Math.Max(1, (int)((max.Y - min.Y) / profile.Spacing) + 1);
    }

    /// <summary>Builds the graph of a box of <paramref name="world"/>, with links for the active GEs.</summary>
    public static NavGraph Build(ICollisionWorld world, FVector min, FVector max, NavProfile profile, IReadOnlyList<GERecord>? ges = null,
        byte activationMask = 0)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(profile);
        var b = new NavBuilder(world, profile, min, max);
        b.SampleFloors();
        b.Connect();
        b.NoteLadders(ges, activationMask);
        b.AddJumps();
        if (ges is not null)
        {
            b.AddLinks(ges, activationMask);
            b.AddTraversalChains(ges, activationMask);
        }

        return b.Finish();
    }

    /// <summary>The box around points, widened by <paramref name="margin"/> (X, Y, below and above).</summary>
    public static (FVector Min, FVector Max) BoundsOf(IEnumerable<FVector> points, FVector margin)
    {
        ArgumentNullException.ThrowIfNull(points);
        bool any = false;
        FVector min = default;
        FVector max = default;
        foreach (FVector p in points)
        {
            min = any ? new FVector(MathF.Min(min.X, p.X), MathF.Min(min.Y, p.Y), MathF.Min(min.Z, p.Z)) : p;
            max = any ? new FVector(MathF.Max(max.X, p.X), MathF.Max(max.Y, p.Y), MathF.Max(max.Z, p.Z)) : p;
            any = true;
        }

        return (min - margin, max + margin);
    }

    // ---- floors ----------------------------------------------------------------------------------------------

    private FVector ColumnXY(int ix, int iy) => new(_min.X + ix * _profile.Spacing, _min.Y + iy * _profile.Spacing, 0f);

    private (int X, int Y) ColumnOf(FVector p) =>
        ((int)MathF.Round((p.X - _min.X) / _profile.Spacing), (int)MathF.Round((p.Y - _min.Y) / _profile.Spacing));

    /// <summary>The box for a body of half height <paramref name="h"/>, from just above the feet to the head.</summary>
    private FVector Body(float h) => new(_profile.Radius, _profile.Radius, h - _profile.StepUp * 0.25f);

    private float Lift(float h) => h + _profile.StepUp * 0.25f + 2f;

    private bool Fits(FVector floor, float h) => !_world.OverlapMoveShape(out _, CollisionProbe, floor + new FVector(0f, 0f, Lift(h)), Body(h), AnyHit);

    private void SampleFloors()
    {
        var rows = new NavBuilder[_nx];
        InSlices(_nx, 1, (world, ix, _) =>
        {
            var row = new NavBuilder(world, _profile, _min, _max);
            row.SampleRow(ix);
            rows[ix] = row;
        });

        foreach (NavBuilder row in rows)
        {
            int first = _nodes.Count;
            _nodes.AddRange(row._nodes);
            foreach (int n in row._shifted) _shifted.Add(first + n);
            foreach (((int X, int Y) cell, List<int> column) in row._columns)
            {
                for (int i = 0; i < column.Count; i++) column[i] += first;
                _columns[cell] = column;
            }
        }

        for (int i = 0; i < _nodes.Count; i++)
        {
            _edges.Add(new List<(int, NavEdgeKind, float, int)>(8));
        }
    }

    /// <summary>Samples the floors of the columns at <paramref name="ix"/>.</summary>
    private void SampleRow(int ix)
    {
        // A body on stairs rests on the highest tread under its footprint. Sampling only the centre would put the body
        // inside the next tread and lose the stair nodes.
        var supportProbe = new FVector(_profile.Radius, _profile.Radius, FloorProbe.Z);
        for (int iy = 0; iy < _ny; iy++)
        {
            FVector c = ColumnXY(ix, iy);
            List<int>? column = null;
            if (SampleColumn(c, supportProbe, ref column, shifted: false))
            {
                SampleShifted(c, supportProbe, ref column);
            }

            if (column is not null)
            {
                _columns[(ix, iy)] = column;
            }
        }
    }

    /// <summary>Adds the floors under <paramref name="c"/>. True when an obstacle may hide more floor.</summary>
    private bool SampleColumn(FVector c, FVector supportProbe, ref List<int>? column, bool shifted)
    {
        float bottom = _min.Z;
        float z = _max.Z;
        bool blocked = false;
        bool blockedAbove = false;
        for (int guard = 0; guard < 32 && z > bottom; guard++)
        {
            var start = new FVector(c.X, c.Y, z);
            var end = new FVector(c.X, c.Y, bottom);
            if (!_world.LineCheck(out FCheckResult hit, CollisionProbe, end, start, supportProbe, WorldFlags))
            {
                break;
            }

            blocked |= blockedAbove;
            float floorZ = hit.Location.Z - FloorProbe.Z;
            if (!hit.bStartPenetrating && hit.Normal.Z >= _profile.MinFloorNormalZ)
            {
                var floor = new FVector(c.X, c.Y, floorZ);
                // Require support under the centre, so the wide probe does not bridge a gap. A footprint may span two
                // stair treads. A shifted sample gets one step, or it could rest on a block's edge and let a walk climb
                // the riser.
                float support = shifted ? _profile.StepUp : 2f * _profile.StepUp;
                if (FloorNear(floor, floorZ + 2f, floorZ - support - 2f) is not null && !(shifted && HasFloor(column, floorZ)))
                {
                    if (Fits(floor, _profile.CrouchHeight))
                    {
                        if (shifted)
                        {
                            floor = TowardsMiddle(floor, c, supportProbe);
                            _shifted.Add(_nodes.Count);
                        }

                        column ??= new List<int>(2);
                        column.Add(_nodes.Count);
                        _nodes.Add(new NavNode(floor, Fits(floor, _profile.StandingHeight)));
                    }
                    else
                    {
                        blocked = true;
                    }
                }
            }

            // Clear the whole footprint before sampling down again. Otherwise the probe hits the same ledge again and
            // adds a floor every few units.
            z = floorZ - 2f;
            int digs = 0;
            for (; digs < 64 && z > bottom && _world.OverlapMoveShape(out _, CollisionProbe, new FVector(c.X, c.Y, z), supportProbe, AnyHit); digs++)
            {
                // A lower floor needs a crouched body of free space above. Steps of half that height cannot skip such a
                // gap and save hundreds of probes inside walls.
                z -= _profile.CrouchHeight;
            }

            // Only with something under it: solid ground hides no floor.
            blockedAbove = digs >= 2;
        }

        return blocked;
    }

    // Shifts for a column with a blocked centre, nearest first. All stay under half a cell, so the node keeps its
    // column.
    private static readonly (int X, int Y)[] ShiftDirections = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    private const float ShiftStep = 6f;

    private const int ShiftSteps = 2;

    // Nodes that stand off their column's centre (SampleShifted).
    private readonly HashSet<int> _shifted = new();

    /// <summary>Samples a blocked column again 6 and 12 uu off its centre, to find narrow doorways.</summary>
    private void SampleShifted(FVector c, FVector supportProbe, ref List<int>? column)
    {
        for (int step = 1; step <= ShiftSteps; step++)
        {
            foreach ((int dx, int dy) in ShiftDirections)
            {
                // Diagonals (a doorway in a corner) only at the first distance.
                if (step > 1 && dx != 0 && dy != 0)
                {
                    continue;
                }

                SampleColumn(new FVector(c.X + dx * step * ShiftStep, c.Y + dy * step * ShiftStep, 0f), supportProbe, ref column, shifted: true);
            }
        }
    }

    private bool HasFloor(List<int>? column, float z)
    {
        if (column is not null)
        {
            foreach (int n in column)
            {
                if (MathF.Abs(_nodes[n].Floor.Z - z) <= _profile.StepUp)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Moves a shifted floor point to the middle of the free run, away from the door jamb.</summary>
    private FVector TowardsMiddle(FVector floor, FVector c, FVector supportProbe)
    {
        int dx = Math.Sign(floor.X - c.X);
        int dy = Math.Sign(floor.Y - c.Y);
        int first = (int)MathF.Round(MathF.Max(MathF.Abs(floor.X - c.X), MathF.Abs(floor.Y - c.Y)) / ShiftStep);
        int last = first;
        while (last < ShiftSteps)
        {
            var p = new FVector(c.X + dx * (last + 1) * ShiftStep, c.Y + dy * (last + 1) * ShiftStep, floor.Z);
            if (FloorNear(p, floor.Z + _profile.StepUp + 2f, floor.Z - 2f, supportProbe) is not { } height || MathF.Abs(height - floor.Z) >= 2f ||
                FloorNear(p, floor.Z + 2f, floor.Z - _profile.StepUp - 2f) is null || !Fits(p, _profile.CrouchHeight))
            {
                break;
            }

            last++;
        }

        float d = (first + last) * 0.5f * ShiftStep;
        return new FVector(c.X + dx * d, c.Y + dy * d, floor.Z);
    }

    // ---- edges -----------------------------------------------------------------------------------------------

    private void Connect()
    {
        // Connect neighbours first. Longer edges only fill missing stair and threshold nodes. Passes can run in slices,
        // because walk chains use single-cell edges, which only the first pass adds.
        for (int k = 1; k <= 3; k++)
        {
            int cells = k;
            var found = new List<(int From, int To, NavEdgeKind Kind, float Cost)>[Slices(_nodes.Count)];
            InSlices(_nodes.Count, SliceNodes, (world, first, end) =>
            {
                NavBuilder part = PartOn(world);
                part.Connect(first, end, cells);
                found[first / SliceNodes] = part._foundEdges;
            });

            foreach (var slice in found)
            {
                foreach ((int from, int to, NavEdgeKind kind, float cost) in slice)
                {
                    _edges[from].Add((to, kind, cost, -1));
                }
            }
        }
    }

    private void Connect(int first, int end, int k)
    {
        float s = _profile.Spacing;
        Span<(int dx, int dy)> dirs = stackalloc (int, int)[] { (1, 0), (0, 1), (1, 1), (1, -1) };
        for (int n = first; n < end; n++)
        {
            FVector a = _nodes[n].Floor;
            int ix = (int)MathF.Round((a.X - _min.X) / s);
            int iy = (int)MathF.Round((a.Y - _min.Y) / s);
            foreach ((int dx, int dy) in dirs)
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    int cx = ix + sign * dx * k;
                    int cy = iy + sign * dy * k;
                    if (!_columns.TryGetValue((cx, cy), out List<int>? column))
                    {
                        continue;
                    }

                    // The lower index tests each walk pair, and the higher end tests each drop. Drops reach up to three
                    // cells out.
                    foreach (int m in column)
                    {
                        TryPair(n, m, k, dx != 0 && dy != 0);
                    }
                }
            }
        }
    }

    private void TryPair(int n, int m, int k, bool diagonal)
    {
        FVector a = _nodes[n].Floor;
        FVector b = _nodes[m].Floor;
        float dz = b.Z - a.Z;
        if (m <= n && dz >= 0f)
        {
            return;
        }

        if (k > 1 && HasWalkChain(n, m, k))
        {
            return;
        }

        float horizontal = k * _profile.Spacing * (diagonal ? 1.4142f : 1f);
        float rise = MathF.Abs(dz);
        // Neighbouring columns can span several narrow treads, so check the support at each half cell.
        bool stairs = rise > _profile.StepUp && rise <= _profile.StepUp * k * 2f && ContinuousStep(a, b, k);
        if (rise <= _profile.StepUp || stairs)
        {
            if (m <= n || !stairs && k > 1 && !ContinuousStep(a, b, k))
            {
                return;
            }

            // A shifted node may need a small sidestep as well as a straight walk.
            bool jog = !diagonal && (_shifted.Contains(n) || _shifted.Contains(m));
            bool standing = _nodes[n].Standing && _nodes[m].Standing && Clear(a, b, MathF.Max(a.Z, b.Z), _profile.StandingHeight, jog);
            if (standing)
            {
                AddBoth(n, m, NavEdgeKind.Walk, horizontal);
            }
            else if (Clear(a, b, MathF.Max(a.Z, b.Z), _profile.CrouchHeight, jog))
            {
                AddBoth(n, m, NavEdgeKind.Crouch, horizontal * (AiK.RunSpeed / AiK.CrouchSpeed));
            }

            return;
        }

        // Only the higher end tests the drop.
        if (dz > 0f)
        {
            return;
        }

        if (-dz > _profile.MaxDrop)
        {
            return;
        }

        float h = _profile.CrouchHeight;
        var over = new FVector(b.X, b.Y, a.Z + Lift(h));
        if (_world.LineCheck(out _, CollisionProbe, over, a + new FVector(0f, 0f, Lift(h)), Body(h), AnyHit) ||
            _world.LineCheck(out _, CollisionProbe, b + new FVector(0f, 0f, Lift(h)), over, Body(h), AnyHit))
        {
            return;
        }

        // Only off an edge: the floor must end before the drop column.
        if (k > 1 && HasFloorAtLevel(a, b, k))
        {
            return;
        }

        // The landing floor must continue past the landing node, because a walker leaves the edge with some speed. A
        // narrow shelf would catch the pawn by the arms.
        var along = new FVector(b.X - a.X, b.Y - a.Y, 0f);
        float alongLength = along.Size();
        if (alongLength > 1f)
        {
            along *= 1f / alongLength;
            for (int r = 1; r <= 2; r++)
            {
                FVector q = b + along * (r * _profile.Spacing);
                if (FloorNear(q, b.Z + _profile.StepUp, b.Z - _profile.StepUp) is null)
                {
                    return;
                }
            }
        }

        float hurt = -dz > _profile.SafeDrop ? (-dz - _profile.SafeDrop) * 6f : 0f;
        _foundEdges.Add((n, m, NavEdgeKind.Drop, horizontal + -dz * 0.5f + _profile.Spacing + hurt));
    }

    private bool HasWalkChain(int from, int to, int cells)
    {
        // By column: a shifted node stands off its column's centre.
        (int ax, int ay) = ColumnOf(_nodes[from].Floor);
        (int bx, int by) = ColumnOf(_nodes[to].Floor);
        int nextX = ax + (bx - ax) / cells;
        int nextY = ay + (by - ay) / cells;
        foreach (var edge in _edges[from])
        {
            // A crouched chain may be slower than a standing shortcut, so keep testing.
            if (edge.Kind != NavEdgeKind.Walk)
            {
                continue;
            }

            if (cells == 1 && edge.To == to)
            {
                return true;
            }

            if (cells > 1 && ColumnOf(_nodes[edge.To].Floor) == (nextX, nextY) && HasWalkChain(edge.To, to, cells - 1))
            {
                return true;
            }
        }

        return false;
    }

    private bool HasFloorAtLevel(FVector a, FVector b, int k)
    {
        for (int i = 1; i < k; i++)
        {
            FVector p = a + (b - a) * (i / (float)k);
            var top = new FVector(p.X, p.Y, a.Z + 8f);
            var bottom = new FVector(p.X, p.Y, a.Z - _profile.StepUp - 8f);
            if (_world.LineCheck(out _, CollisionProbe, bottom, top, default, WorldFlags))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when a body gets straight across, or with <paramref name="jog"/> by a sidestep.</summary>
    private bool Clear(FVector a, FVector b, float z, float h, bool jog)
    {
        if (Sweep(a, b, z, h))
        {
            return true;
        }

        if (!jog)
        {
            return false;
        }

        // The corner on the longer axis keeps the sidestep short.
        bool alongX = MathF.Abs(b.X - a.X) >= MathF.Abs(b.Y - a.Y);
        FVector first = alongX ? new FVector(a.X, b.Y, a.Z) : new FVector(b.X, a.Y, a.Z);
        FVector second = alongX ? new FVector(b.X, a.Y, b.Z) : new FVector(a.X, b.Y, b.Z);
        return Sweep(a, first, z, h) && Sweep(first, b, z, h) || Sweep(a, second, z, h) && Sweep(second, b, z, h);
    }

    private bool Sweep(FVector a, FVector b, float z, float h)
    {
        var from = new FVector(a.X, a.Y, z + Lift(h));
        var to = new FVector(b.X, b.Y, z + Lift(h));
        return !_world.LineCheck(out _, CollisionProbe, to, from, Body(h), AnyHit);
    }

    /// <summary>Bridges the gap that a small step or threshold leaves between nodes.</summary>
    private bool ContinuousStep(FVector a, FVector b, int cells)
    {
        float last = a.Z;
        int samples = cells * 2;
        for (int i = 1; i <= samples; i++)
        {
            FVector point = a + (b - a) * (i / (float)samples);
            if (FloorNear(point, last + _profile.StepUp + 2f, last - _profile.StepUp - 2f,
                    new FVector(_profile.Radius, _profile.Radius, FloorProbe.Z)) is not { } height)
            {
                return false;
            }

            if (FloorNear(point, height + 2f, height - 2f * _profile.StepUp - 2f) is null)
            {
                return false;
            }

            last = height;
        }

        return MathF.Abs(last - b.Z) < 2f;
    }

    private void AddBoth(int n, int m, NavEdgeKind kind, float cost)
    {
        _foundEdges.Add((n, m, kind, cost));
        _foundEdges.Add((m, n, kind, cost));
    }

    // ---- traversal links -------------------------------------------------------------------------------------

    private void AddLinks(IReadOnlyList<GERecord> ges, byte mask)
    {
        GEIndex? index = null;
        foreach (GERecord ge in ges)
        {
            if (!ge.IsActive(mask) || ge.Platform == GEPlatform.PS2Only)
            {
                continue;
            }

            // Ladders are the only traversal both sides use (spec/movement/ladder.md).
            if (ge.Kind == GEKind.LADDER)
            {
                AddLadder(ge);
                continue;
            }

            if (!_profile.Traversal)
            {
                continue;
            }

            switch (ge.Kind)
            {
                case GEKind.LG:
                    AddLedge(ge, index ??= new GEIndex(ges), mask);
                    AddBarrierHops(ge);
                    break;
                case GEKind.PIPE:
                    AddPipe(ge);
                    break;
                case GEKind.ZL:
                    AddZip(ge);
                    break;
                case GEKind.HOH:
                    AddHandOverHand(ge);
                    break;
                case GEKind.FENCE:
                    AddFence(ge);
                    break;
            }
        }
    }

    private void AddLedge(GERecord ge, GEIndex index, byte mask)
    {
        FVector p0 = ge.P0;
        FVector p1 = ge.P1;
        var along = new FVector(p1.X - p0.X, p1.Y - p0.Y, 0f);
        float length = along.Size();
        if (length < 2f * (AiK.LedgeEndMargin + _profile.Radius) || MathF.Abs(p1.Z - p0.Z) > 8f)
        {
            return;
        }

        along *= 1f / length;
        var side = new FVector(-along.Y, along.X, 0f);
        float lip = (p0.Z + p1.Z) * 0.5f;

        int lastBottom = -1;
        float margin = AiK.LedgeEndMargin + _profile.Radius + 8f;
        int samples = Math.Max(1, (int)MathF.Ceiling((length - 2f * margin) / AiK.PawnRadius) + 1);
        for (int i = 0; i < samples; i++)
        {
            float t = samples == 1 ? length * 0.5f : margin + (length - 2f * margin) * (i / (float)(samples - 1));
            FVector at = p0 + along * t;
            // Find the top locally, so a gap in the middle of a GE does not hide its usable ends.
            FVector inward;
            if (FloorNear(at + side * 40f, lip + 30f, lip - 40f) is not null)
            {
                inward = side;
            }
            else if (FloorNear(at - side * 40f, lip + 30f, lip - 40f) is not null)
            {
                inward = -side;
            }
            else
            {
                continue;
            }

            FVector outward = -inward;
            int yaw = FaceYaw(inward);
            FVector approach = at + outward * 45f;
            float? bottomZ = FloorNear(approach, lip - 20f, lip - AiK.LedgeJumpMax - 10f);
            if (bottomZ is not { } bz)
            {
                continue;
            }

            float height = lip - bz;
            if (height < AiK.LedgeJumpMin || height > AiK.LedgeJumpMax)
            {
                continue;
            }

            // There must be a wall under the lip to jump at.
            var standAt = new FVector(approach.X, approach.Y, bz + Lift(_profile.StandingHeight));
            if (!_world.LineCheck(out _, CollisionProbe, standAt + inward * 60f, standAt, Body(_profile.StandingHeight), WorldFlags))
            {
                continue;
            }

            int bottom = NearestTo(new FVector(approach.X, approach.Y, bz), 40f);
            int topNode = NearestTo(new FVector(at.X, at.Y, lip) + inward * 45f, 48f);
            if (bottom < 0 || topNode < 0 || bottom == lastBottom || !_nodes[bottom].Standing)
            {
                continue;
            }

            // Check the hang spot. A walkway behind a rail has floor even where the spy cannot get over the lip.
            FVector hang = at + outward * AiK.LedgeHangReach - new FVector(0f, 0f, AiK.LedgeHangDrop);
            if (!PhysicsDriver.CanExitLedge(_world, _ledgeProbe, hang, inward, ge, index, mask, _ledgeHits, AiK.LedgeArmsRadius, WorldFlags))
                continue;

            lastBottom = bottom;
            AddLink(new NavLink(NavEdgeKind.LedgeClimb, bottom, topNode, new FVector(approach.X, approach.Y, bz), yaw,
                _nodes[topNode].Floor, ge.Index, height), 4.2f * AiK.CrouchSpeed);
        }
    }

    private void AddPipe(GERecord ge)
    {
        ReadOnlySpan<FVector> p = ge.Points;
        FVector bottomP = p[0];
        FVector topP = p[1];
        var toClimber = new FVector(p[2].X - p[0].X, p[2].Y - p[0].Y, 0f);
        float len = toClimber.Size();
        float height = topP.Z - bottomP.Z;
        if (len < 0.5f || height < 100f)
        {
            return;
        }

        toClimber *= 1f / len;
        FVector approach = bottomP + toClimber * 100f;
        float? floorZ = FloorNear(approach, bottomP.Z + 60f, bottomP.Z - 60f);
        if (floorZ is not { } fz)
        {
            return;
        }

        int bottom = NearestTo(new FVector(approach.X, approach.Y, fz), 40f);
        int top = -1;
        foreach (float across in stackalloc float[] { 60f, 90f, 120f })
        {
            FVector exit = topP - toClimber * across;
            if (FloorNear(exit, topP.Z + 60f, topP.Z - 80f) is { } tz)
            {
                top = NearestTo(new FVector(exit.X, exit.Y, tz), 48f);
                if (top >= 0)
                {
                    break;
                }
            }
        }

        if (bottom < 0 || top < 0 || !_nodes[bottom].Standing)
        {
            return;
        }

        AddLink(new NavLink(NavEdgeKind.PipeClimb, bottom, top, new FVector(approach.X, approach.Y, fz), FaceYaw(-toClimber),
            _nodes[top].Floor, ge.Index, height), (height / AiK.PipeClimbSpeed + 3f) * AiK.CrouchSpeed);
    }

    /// <summary>Adds a ladder. Up starts 35 uu out on the climber's side, down 72 uu back from the top.</summary>
    private void AddLadder(GERecord ge)
    {
        ReadOnlySpan<FVector> p = ge.Points;
        if (p.Length < 3)
        {
            return;
        }

        FVector bottomP = p[0].Z <= p[1].Z ? p[0] : p[1];
        FVector topP = p[0].Z <= p[1].Z ? p[1] : p[0];
        var toClimber = new FVector(p[2].X - p[0].X, p[2].Y - p[0].Y, 0f);
        float len = toClimber.Size();
        float height = topP.Z - bottomP.Z;
        if (len < 0.5f || height < 64f)
        {
            return;
        }

        toClimber *= 1f / len;
        FVector grab = bottomP + toClimber * AiK.LadderGrabOut;
        if (FloorNear(grab, bottomP.Z + 60f, bottomP.Z - 60f) is not { } fz)
        {
            return;
        }

        int bottom = NearestTo(new FVector(grab.X, grab.Y, fz), 40f);
        if (bottom < 0 || !_nodes[bottom].Standing)
        {
            return;
        }

        var start = new FVector(grab.X, grab.Y, fz);
        int top = -1;
        foreach (float across in stackalloc float[] { 60f, 90f, 120f })
        {
            FVector exit = topP - toClimber * across;
            if (FloorNear(exit, topP.Z + 60f, topP.Z - 80f) is { } tz)
            {
                top = NearestTo(new FVector(exit.X, exit.Y, tz), 48f);
                if (top >= 0)
                {
                    break;
                }
            }
        }

        if (top < 0)
        {
            return;
        }

        float climb = (height / AiK.LadderSpeed + 4f) * AiK.CrouchSpeed;
        AddLink(new NavLink(NavEdgeKind.LadderUp, bottom, top, start, FaceYaw(-toClimber), _nodes[top].Floor, ge.Index, height), climb);

        // Down: walk toward the ladder from 72 back. The feet test hangs the pawn on at the top.
        FVector back = topP - toClimber * AiK.LadderTopBack;
        if (FloorNear(back, topP.Z + 60f, topP.Z - 80f) is { } bz)
        {
            int from = NearestTo(new FVector(back.X, back.Y, bz), 40f);
            if (from >= 0 && _nodes[from].Standing)
            {
                AddLink(new NavLink(NavEdgeKind.LadderDown, from, bottom, new FVector(back.X, back.Y, bz), FaceYaw(toClimber), start,
                    ge.Index, height), climb + AiK.CrouchSpeed);
            }
        }
    }

    /// <summary>Adds a horizontal pipe that a standing jump catches, one link each way.</summary>
    private void AddHandOverHand(GERecord ge)
    {
        FVector p0 = ge.P0;
        FVector p1 = ge.P1;
        var along = new FVector(p1.X - p0.X, p1.Y - p0.Y, 0f);
        float length = along.Size();
        if (length < 2f * AiK.HohGrabIn + 32f || MathF.Abs(p1.Z - p0.Z) > 16f)
        {
            return;
        }

        along *= 1f / length;
        float barZ = (p0.Z + p1.Z) * 0.5f;
        for (int way = 0; way < 2; way++)
        {
            FVector a = way == 0 ? p0 : p1;
            FVector d = way == 0 ? along : -along;
            FVector at = a + d * AiK.HohGrabIn;
            if (FloorNear(at, barZ - AiK.HohJumpMin + 20f, barZ - AiK.HohJumpMax) is not { } fz || barZ - fz < AiK.HohJumpMin ||
                FloorNear(at - d * AiK.HohRunIn, fz + 12f, fz - 12f) is null)
            {
                continue;
            }

            int from = NearestTo(new FVector(at.X, at.Y, fz), 24f);
            if (from < 0 || !_nodes[from].Standing)
            {
                continue;
            }

            // The hands stop 27 short of the far end, then the pawn drops. The feet hang about 200 below the bar.
            FVector end = a + d * (length - AiK.HohEndStop - 8f);
            if (FloorNear(end, barZ - 150f, barZ - 200f - _profile.MaxDrop) is not { } ez)
            {
                continue;
            }

            int to = NearestTo(new FVector(end.X, end.Y, ez), 48f);
            if (to < 0)
            {
                continue;
            }

            float fall = MathF.Max(0f, barZ - 200f - ez);
            float cost = ((length - AiK.HohGrabIn) / AiK.HohSpeed + 4f) * AiK.CrouchSpeed + (fall > _profile.SafeDrop ? 600f : 0f);
            AddLink(new NavLink(NavEdgeKind.HandOverHand, from, to, new FVector(at.X, at.Y, fz), FaceYaw(d), _nodes[to].Floor, ge.Index,
                barZ - fz), cost);
        }
    }

    /// <summary>Adds links over a fence under a FENCE line, both ways. The fence must stop the body.</summary>
    private void AddFence(GERecord ge, float endMargin = 80f)
    {
        FVector p0 = ge.P0;
        FVector p1 = ge.P1;
        var along = new FVector(p1.X - p0.X, p1.Y - p0.Y, 0f);
        float length = along.Size();
        float margin = endMargin + _profile.Radius;
        if (length < 2f * margin || MathF.Abs(p1.Z - p0.Z) > 16f)
        {
            return;
        }

        along *= 1f / length;
        var side = new FVector(-along.Y, along.X, 0f);
        float topZ = (p0.Z + p1.Z) * 0.5f;
        float reach = _profile.Radius + 25f;
        int samples = Math.Max(1, (int)MathF.Ceiling((length - 2f * margin) / 96f) + 1);
        for (int i = 0; i < samples; i++)
        {
            float t = samples == 1 ? length * 0.5f : margin + (length - 2f * margin) * (i / (float)(samples - 1));
            FVector at = p0 + along * t;
            for (int way = 0; way < 2; way++)
            {
                FVector s = way == 0 ? side : -side;
                FVector near = at + s * reach;
                FVector far = at - s * reach;
                if (FloorNear(near, topZ - AiK.FenceMinHeight, topZ - AiK.FenceMaxHeight) is not { } nz ||
                    FloorNear(far, topZ - 60f, topZ - AiK.FenceMaxHeight) is not { } fz)
                {
                    continue;
                }

                // A standing body walking at the fence must be stopped.
                var body = new FVector(near.X, near.Y, nz + Lift(_profile.StandingHeight));
                if (!_world.LineCheck(out _, CollisionProbe, body - s * (reach + 20f), body, Body(_profile.StandingHeight), WorldFlags))
                {
                    continue;
                }

                int from = NearestTo(new FVector(near.X, near.Y, nz), 40f);
                int to = NearestTo(new FVector(far.X, far.Y, fz), 48f);
                if (from < 0 || to < 0 || !_nodes[from].Standing)
                {
                    continue;
                }

                float cost = ((topZ - nz + topZ - fz) / AiK.FenceSpeed + 5f) * AiK.CrouchSpeed;
                AddLink(new NavLink(NavEdgeKind.FenceClimb, from, to, new FVector(near.X, near.Y, nz), FaceYaw(-s), _nodes[to].Floor, ge.Index,
                    topZ - nz), cost);
            }
        }
    }

    private bool AddZip(GERecord ge, float first = 24f, float last = 220f, IReadOnlyList<GERecord>? ledges = null, byte mask = 0)
    {
        FVector high = ge.P0.Z >= ge.P1.Z ? ge.P0 : ge.P1;
        FVector low = ge.P0.Z >= ge.P1.Z ? ge.P1 : ge.P0;
        var down = new FVector(low.X - high.X, low.Y - high.Y, 0f);
        float flat = down.Size();
        if (flat < 200f)
        {
            return false;
        }

        down *= 1f / flat;
        float slope = (low.Z - high.Z) / flat;

        // The run-up: floor 250 to 330 uu under the line near its high end, with 80 uu more ahead.
        int start = -1;
        FVector startFloor = default;
        for (float t = first; t <= last && start < 0; t += 16f)
        {
            FVector q = high + down * t;
            float lineZ = high.Z + slope * t;
            if (FloorNear(q, lineZ - 230f, lineZ - 340f) is not { } fz || FloorNear(q + down * 80f, fz + 12f, fz - 12f) is null)
            {
                continue;
            }

            int node = NearestTo(new FVector(q.X, q.Y, fz), 32f);
            if (node >= 0 && _nodes[node].Standing)
            {
                start = node;
                startFloor = new FVector(q.X, q.Y, fz);
            }
        }

        if (start < 0)
        {
            return false;
        }

        // The landing: floor under the line about 60 uu before the low end, no deeper than a planned drop.
        int land = -1;
        foreach (float back in stackalloc float[] { 60f, 100f, 150f })
        {
            FVector q = low - down * back;
            float lineZ = low.Z - slope * back;
            float hang = lineZ - AiK.LedgeHangDrop - _profile.StandingHeight;
            if (FloorNear(q, hang + 40f, hang - _profile.MaxDrop) is { } lz)
            {
                land = NearestTo(new FVector(q.X, q.Y, lz), 48f);
                if (land >= 0)
                {
                    break;
                }
            }
        }

        if (land < 0 && ledges is not null)
        {
            land = LedgeLanding(low, down, ledges, mask);
        }

        if (land < 0)
        {
            return false;
        }

        float rideLength = (high - low).Size() - first;
        AddLink(new NavLink(NavEdgeKind.ZipLine, start, land, startFloor, FaceYaw(down), _nodes[land].Floor, ge.Index, high.Z - startFloor.Z),
            (rideLength / AiK.ZipSpeed + 3f) * AiK.CrouchSpeed);
        return true;
    }

    /// <summary>The floor behind a ledge that catches a zip line's rider, or -1.</summary>
    private int LedgeLanding(FVector low, FVector down, IReadOnlyList<GERecord> ledges, byte mask)
    {
        ReadOnlySpan<float> inside = [40f, 64f, 90f, 120f];
        foreach (GERecord ge in ledges)
        {
            if (ge.Kind != GEKind.LG || !Active(ge, mask)) continue;
            FVector along = ge.P1 - ge.P0;
            float t = Math.Clamp(((low - ge.P0) | along) / MathF.Max(1f, along.SizeSquared()), 0f, 1f);
            FVector lip = ge.P0 + along * t;
            if ((lip - low).Size2D() > 45f || lip.Z > low.Z - 40f || lip.Z < low.Z - 300f) continue;
            foreach (float back in inside)
            {
                FVector q = lip + down * back;
                if (FloorNear(q, lip.Z + 12f, lip.Z - 220f) is not { } z) continue;
                int node = NearestTo(new FVector(q.X, q.Y, z), 48f);
                if (node >= 0 && _nodes[node].Standing) return node;
            }
        }

        return -1;
    }

    /// <summary>When set, receives the links instead of the graph.</summary>
    private List<(NavLink Link, float Cost)>? _found;

    private void AddLink(NavLink link, float cost)
    {
        if (_found is { } found)
        {
            found.Add((link, cost));
            return;
        }

        int index = _links.Count;
        _links.Add(link);
        _edges[link.From].Add((link.To, link.Kind, cost, index));
    }

    private static int FaceYaw(FVector dir) => new FVector(dir.X, dir.Y, 0f).Rotation().Yaw & 0xFFFF;

    /// <summary>Floor height under <paramref name="p"/> between two heights, or null.</summary>
    private float? FloorNear(FVector p, float top, float bottom, FVector? extent = null)
    {
        var start = new FVector(p.X, p.Y, top);
        var end = new FVector(p.X, p.Y, bottom);
        FVector probe = extent ?? FloorProbe;
        // A probe that starts inside a tall riser reports its start as a hit. Accepting it would make an unclimbable
        // desk a staircase. Corner sweeps can report a slanted surface without the penetration flag.
        if (!_world.LineCheck(out FCheckResult hit, CollisionProbe, end, start, probe, WorldFlags) ||
            hit.bStartPenetrating || hit.Normal.Z < _profile.MinFloorNormalZ ||
            _world.OverlapMoveShape(out _, CollisionProbe, start, probe, AnyHit))
        {
            return null;
        }

        return hit.Location.Z - FloorProbe.Z;
    }

    /// <summary>The nearest node within <paramref name="radius"/> and 40 uu in height, or -1.</summary>
    private int NearestTo(FVector p, float radius)
    {
        float s = _profile.Spacing;
        int cx = (int)MathF.Round((p.X - _min.X) / s);
        int cy = (int)MathF.Round((p.Y - _min.Y) / s);
        int cells = (int)MathF.Ceiling(radius / s);
        int best = -1;
        float bestD = float.MaxValue;
        for (int dx = -cells; dx <= cells; dx++)
        {
            for (int dy = -cells; dy <= cells; dy++)
            {
                if (!_columns.TryGetValue((cx + dx, cy + dy), out List<int>? column))
                {
                    continue;
                }

                foreach (int n in column)
                {
                    FVector q = _nodes[n].Floor;
                    float d2 = (q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y);
                    if (d2 <= radius * radius && MathF.Abs(q.Z - p.Z) <= 40f && d2 < bestD)
                    {
                        bestD = d2;
                        best = n;
                    }
                }
            }
        }

        return best;
    }

    private NavGraph Finish()
    {
        var starts = new int[_nodes.Count + 1];
        int total = 0;
        for (int n = 0; n < _nodes.Count; n++)
        {
            starts[n] = total;
            total += _edges[n].Count;
        }

        starts[_nodes.Count] = total;
        var to = new int[total];
        var kinds = new NavEdgeKind[total];
        var costs = new float[total];
        var links = new int[total];
        int e = 0;
        for (int n = 0; n < _nodes.Count; n++)
        {
            foreach ((int To, NavEdgeKind Kind, float Cost, int Link) edge in _edges[n])
            {
                to[e] = edge.To;
                kinds[e] = edge.Kind;
                costs[e] = edge.Cost;
                links[e] = edge.Link;
                e++;
            }
        }

        return new NavGraph(_profile, _min, _nodes.ToArray(), starts, to, kinds, costs, links, _links.ToArray());
    }
}
