using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Physics;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>
/// A way that a breakable object closes: planks nailed across a window, a door that only gives way to bullets. The
/// stored graphs are built with these objects in place, so the way is missing in them.
/// </summary>
/// <param name="Link">The hop's index in the graph's links, or -1.</param>
/// <param name="Edge">The edge's index in the graph.</param>
/// <param name="Boards">What closes the way, all of it to be broken.</param>
/// <param name="CanBreak">The side has a gun that breaks all of them.</param>
/// <param name="ByEvent">A map event opens it: the object stays and swaps its mesh for a broken one.</param>
public sealed record NavOpening(int Link, int Edge, SGamePlayObject[] Boards, bool CanBreak, bool ByEvent = false)
{
    public bool Closed => Array.Exists(Boards, ByEvent ? Intact : Blocks);

    private static bool Intact(SGamePlayObject wall) => Blocks(wall) && wall.StaticMesh != wall.TriggeredMesh;

    public static bool Blocks(SGamePlayObject board) => !board.bDeleteMe && (board.bBlockPlayers || board.bBlockActors);
}

/// <summary>
/// Finds the ways through a level's breakable objects and adds them to a side's graph in memory (the stored graph is
/// left as it is, so caches and downloaded packs stay good). Spies hop through a boarded window once their Shocker has
/// broken the boards; everybody walks through a doorway once its door is shot away, which only mercs can do. A wall
/// that a map event breaks (Factory's digger) opens for everybody when it falls.
/// </summary>
public static class NavOpenings
{
    /// <summary>A way is only added where the graph has none this short (uu of cost).</summary>
    private const float DetourWorthIt = 1200f;

    /// <summary>What breaking costs a planner, on top of the way itself (uu of cost: 2.5 s of a sneaking spy's walk).</summary>
    private const float BreakCost = 2.5f * AiK.CrouchSpeed;

    private const int MaxWalksPerBoard = 4;

    /// <summary>The graphs with ways added, by the graph they came from: the matches of one map share them.</summary>
    private static readonly ConditionalWeakTable<NavGraph, NavGraph> Widened = new();

    /// <summary>The object leaves the way free when it breaks, and stays broken.</summary>
    public static bool Opens(SGamePlayObject o)
    {
        if (!o.bDamageable || o.HitPoints <= 0 || o.ResetDamageTime > 0 || !NavOpening.Blocks(o)) return false;
        int best = -1;
        for (int i = 0; i < o.DamagedMeshes.Count; i++)
        {
            if (o.DamagedMeshes[i].Percent <= 100 && (best < 0 || o.DamagedMeshes[i].Percent > o.DamagedMeshes[best].Percent)) best = i;
        }

        return best >= 0 && (o.DamagedMeshes[best].bDisableCollision ||
            o.DamagedMeshes[best].StaticMesh.IsNone && o.DamagedMeshes[best].Skin.IsNone);
    }

    /// <summary>The spies' Shocker, or the mercs' rifle, damages the object.</summary>
    public static bool BrokenBy(SGamePlayObject o, bool spy) => o.TakeDamageTypes.Count == 0 ||
        o.TakeDamageTypes.Contains(spy ? SDamageType.SDTStickyShocker : SDamageType.SDTBase);

    /// <summary>
    /// The side's graph with the ways through <paramref name="level"/>'s breakable objects, or
    /// <paramref name="graph"/> itself when there are none.
    /// </summary>
    public static NavGraph Add(NavGraph graph, Level level, ICollisionWorld collision, IReadOnlyList<GERecord> ges, byte mask, bool spy,
        List<NavOpening> openings)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(openings);
        openings.Clear();
        var boards = new List<SGamePlayObject>();
        foreach (SGamePlayObject o in level.AllActors<SGamePlayObject>())
        {
            if (Opens(o) && (BrokenBy(o, spy) || BrokenBy(o, spy: false))) boards.Add(o);
        }

        if (graph.NodeCount == 0) return graph;

        List<NavBuilder.Way> ways = [];
        if (boards.Count > 0)
        {
            var see = new WithoutBoards(collision, new HashSet<Actor>(boards));
            ways = NavBuilder.WaysThrough(graph, see, boards, ges, mask, MaxWalksPerBoard, DetourWorthIt);
        }

        int breakable = ways.Count;
        if (collision is CollisionWorld shapes)
        {
            ways.AddRange(EventWays(graph, level, shapes, boards));
        }

        if (ways.Count == 0) return graph;

        var links = new List<NavLink>();
        var edges = new List<(int From, int To, NavEdgeKind Kind, float Cost, int Link)>();
        foreach (NavBuilder.Way way in ways)
        {
            int link = way.Link is { } l ? graph.Links.Count + links.Count : -1;
            if (way.Link is { } hop) links.Add(hop);
            edges.Add((way.From, way.To, way.Kind, way.Cost + BreakCost, link));
        }

        int[] at;
        NavGraph wide;
        lock (Widened)
        {
            wide = graph.With(edges, links, out at);
            if (Widened.TryGetValue(graph, out NavGraph? known) && known.SameEdges(wide)) wide = known;
            else Widened.AddOrUpdate(graph, wide);
        }

        for (int i = 0; i < ways.Count; i++)
        {
            SGamePlayObject[] closing = ways[i].Boards;
            bool byEvent = i >= breakable;
            openings.Add(new NavOpening(edges[i].Link, at[i], closing, !byEvent && Array.TrueForAll(closing, b => BrokenBy(b, spy)), byEvent));
        }

        return wide;
    }

    /// <summary>The ways through a map's event walls, by the graph they were looked for in: the walls by place, as each match has its own.</summary>
    private static readonly ConditionalWeakTable<NavGraph, List<(NavBuilder.Way Way, FVector Wall)>> KnownEvents = new();

    private static List<NavBuilder.Way> EventWays(NavGraph graph, Level level, CollisionWorld shapes, List<SGamePlayObject> boards)
    {
        var walls = new List<SGamePlayObject>();
        foreach (SGamePlayObject o in level.AllActors<SGamePlayObject>())
        {
            if (NavOpening.Blocks(o) && !o.TriggeredMesh.IsNone && o.StaticMesh != o.TriggeredMesh && !boards.Contains(o)) walls.Add(o);
        }

        List<(NavBuilder.Way Way, FVector Wall)>? known;
        lock (KnownEvents) KnownEvents.TryGetValue(graph, out known);
        if (known is null)
        {
            known = NavBuilder.WaysThroughEvents(graph, shapes, walls, DetourWorthIt).ConvertAll(way => (way with { Boards = [] }, way.Boards[0].Location));
            lock (KnownEvents) KnownEvents.AddOrUpdate(graph, known);
        }

        var ways = new List<NavBuilder.Way>(known.Count);
        foreach ((NavBuilder.Way way, FVector place) in known)
        {
            if (walls.Find(w => w.Location == place) is { } wall) ways.Add(way with { Boards = [wall] });
        }

        return ways;
    }

    /// <summary>The level's collision as it is once every breakable object is gone.</summary>
    private sealed class WithoutBoards(ICollisionWorld inner, HashSet<Actor> boards) : ICollisionWorld
    {
        private readonly List<FCheckResult> _hits = new();

        public bool LineCheck(out FCheckResult Hit, Actor? SourceActor, FVector End, FVector Start, FVector Extent, ETraceFlags TraceFlags)
        {
            if (!inner.LineCheck(out Hit, SourceActor, End, Start, Extent, TraceFlags)) return false;
            if (Hit.Actor is not { } first || !boards.Contains(first)) return true;

            inner.MultiLineCheck(_hits, SourceActor, End, Start, Extent, TraceFlags);
            foreach (FCheckResult hit in _hits)
            {
                if (hit.Actor is { } actor && boards.Contains(actor)) continue;
                Hit = hit;
                return true;
            }

            Hit = default;
            return false;
        }

        public int MultiLineCheck(List<FCheckResult> Hits, Actor? SourceActor, FVector End, FVector Start, FVector Extent, ETraceFlags TraceFlags) =>
            inner.MultiLineCheck(Hits, SourceActor, End, Start, Extent, TraceFlags);

        public bool PointCheck(out FCheckResult Hit, Actor? SourceActor, FVector Location, FVector Extent, ETraceFlags TraceFlags) =>
            inner.PointCheck(out Hit, SourceActor, Location, Extent, TraceFlags) && !OnlyBoards(ref Hit, SourceActor, Location, Extent, TraceFlags);

        public bool OverlapMoveShape(out FCheckResult hit, Actor? source, FVector location, FVector extent, ETraceFlags flags) =>
            inner.OverlapMoveShape(out hit, source, location, extent, flags) && !OnlyBoards(ref hit, source, location, extent, flags);

        /// <summary>
        /// An overlap names one thing it met. When that is a board, a trace of a hair's length lists the others.
        /// </summary>
        private bool OnlyBoards(ref FCheckResult hit, Actor? source, FVector at, FVector extent, ETraceFlags flags)
        {
            if (hit.Actor is not { } first || !boards.Contains(first)) return false;
            if (!LineCheck(out FCheckResult other, source, at + new FVector(0f, 0f, 0.1f), at, extent, flags)) return true;
            hit = other;
            return false;
        }

        public bool FastTrace(FVector End, FVector Start) => inner.FastTrace(End, Start);

        public int GetZoneIndex(FVector Location) => inner.GetZoneIndex(Location);

        public ZoneInfo? GetZoneInfo(FVector Location) => inner.GetZoneInfo(Location);
    }
}
