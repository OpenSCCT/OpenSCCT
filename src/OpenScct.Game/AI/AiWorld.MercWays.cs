using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// How long each merc needs until they could shoot a spy at an objective, and to reach a floor near them. Only spies who
/// are told where the mercs are read it (docs/AI.md, "What the spies are told").
/// </summary>
public sealed partial class AiWorld
{
    /// <summary>A living merc as last reported, and the floor they stood on.</summary>
    internal sealed class MercPlace(SPAWNDEFENSE merc)
    {
        internal readonly NavGraph.CostSweep Sweep = new();
        internal float[] Next = [];
        internal float Begun = -100f, Looked = -100f;

        public SPAWNDEFENSE Merc { get; } = merc;

        /// <summary>Position, movement and view at the time <see cref="Told"/>.</summary>
        public AiObservedPose Pose { get; internal set; }

        public FVector Eye { get; internal set; }

        public float Told { get; internal set; } = -100f;

        /// <summary>The node on the mercs' graph, or -1.</summary>
        public int Node { get; internal set; } = -1;

        /// <summary>The walk (uu) to each floor within <see cref="MercWaysK.Near"/>, measured at the time <see cref="At"/>. Empty before the first sweep.</summary>
        public float[] Near { get; internal set; } = [];

        public float At { get; internal set; } = -100f;
    }

    private readonly List<MercPlace>[] _mercPlaces = [new(), new()];
    private readonly long[] _mercPlacesTick = [-1, -1];
    private SimRandom? _reportRandom;

    /// <summary>The living mercs as they are, or <paramref name="roughly"/>, as an inexact report every few seconds.</summary>
    internal IReadOnlyList<MercPlace> MercPlaces(bool roughly)
    {
        int list = roughly ? 1 : 0;
        List<MercPlace> places = _mercPlaces[list];
        if (_mercPlacesTick[list] == Level.TickCount) return places;
        _mercPlacesTick[list] = Level.TickCount;
        places.RemoveAll(p => p.Merc.bDeleteMe || p.Merc.Health <= 0);
        foreach (SPAWNDEFENSE merc in Level.DynamicActors<SPAWNDEFENSE>())
            if (!merc.bDeleteMe && merc.Health > 0 && !places.Exists(p => ReferenceEquals(p.Merc, merc))) places.Add(new MercPlace(merc));
        foreach (MercPlace place in places)
        {
            if (roughly && Now - place.Told < MercWaysK.ReportSeconds && Now >= place.Told) continue;
            SPAWNDEFENSE merc = place.Merc;
            FVector off = default;
            if (roughly)
            {
                _reportRandom ??= Level.World.CreateRandom(2000, 82);
                const float blur = MercWaysK.ReportBlur;
                off = new FVector(_reportRandom.RandRange(-blur, blur), _reportRandom.RandRange(-blur, blur), 0f);
            }

            place.Pose = AiObservedPose.Capture(merc) with { Position = merc.Location + off };
            (place.Eye, place.Told) = (AiSight.Eye(merc) + off, Now);
            if (Now - place.Looked < MercWaysK.NodeSeconds && Now >= place.Looked) continue;
            place.Looked = Now;
            int node = MercNav.NearestNode(place.Pose.Position, merc.CollisionHeight);
            if (node >= 0) place.Node = node;
        }

        return places;
    }

    /// <summary>Measures <see cref="MercPlace.Near"/> over several ticks.</summary>
    internal void MeasureNear(bool roughly)
    {
        NavGraph graph = MercNav;
        foreach (MercPlace place in MercPlaces(roughly))
        {
            if (!place.Sweep.Running)
            {
                if (place.Node < 0 || Now - place.Begun < MercWaysK.NearSeconds && Now >= place.Begun) continue;
                if (place.Next.Length != graph.NodeCount) place.Next = new float[graph.NodeCount];
                place.Begun = Now;
                graph.BeginCosts(place.Sweep, place.Node, place.Next, MercWaysK.Near, BadLinks(false), BadEdges(false));
            }

            bool done;
            do done = graph.StepCosts(place.Sweep, place.Next, AiK.PlanChunkNodes);
            while (!done && !BudgetSpent);
            if (!done) return;
            (place.Near, place.Next) = (place.Next, place.Near);
            place.At = place.Begun;
        }
    }

    private sealed class ShotWalks
    {
        public readonly List<int> Floors = new();
        public readonly NavGraph.CostSweep Sweep = new();
        public List<int>? ToLook = new();
        public int Looked;
        public float[]? Walk;
        public bool Ready;
    }

    private readonly Dictionary<Actor, ShotWalks> _shotWalks = new(ReferenceEqualityComparer.Instance);
    private NavGraph? _mercNavBack;

    /// <summary>
    /// The walk (uu) from every floor of the mercs' graph to the nearest one with a shot at a spy who uses
    /// <paramref name="objective"/> with their body at <paramref name="body"/>. Measured once a match over several ticks,
    /// null until then.
    /// </summary>
    internal float[]? WalkToShot(Actor objective, FVector body)
    {
        NavGraph graph = MercNav;
        if (!_shotWalks.TryGetValue(objective, out ShotWalks? walks))
        {
            _shotWalks[objective] = walks = new ShotWalks();
            var blocks = new HashSet<(int, int, int)>();
            for (int n = 0; n < graph.NodeCount; n++)
            {
                FVector at = graph.Node(n).Floor, off = at - body;
                if (MathF.Abs(off.Z) > MercWaysK.ShotHeight || off.SizeSquared() > MercWaysK.ShotRange * MercWaysK.ShotRange) continue;
                if (blocks.Add(((int)MathF.Floor(at.X / MercWaysK.ShotBlock), (int)MathF.Floor(at.Y / MercWaysK.ShotBlock), (int)MathF.Floor(at.Z / MercWaysK.ShotBlock))))
                    walks.ToLook!.Add(n);
            }
        }

        if (walks.Ready) return walks.Walk;
        if (walks.ToLook is { } look)
        {
            while (walks.Looked < look.Count && !BudgetSpent)
            {
                int n = look[walks.Looked++];
                ChargeWork(AiK.TraceWork);
                if (LineOpen(graph.Node(n).Floor + new FVector(0f, 0f, AiK.StandingHeight + AiK.EyeHeightStanding), body)) walks.Floors.Add(n);
            }

            if (walks.Looked < look.Count) return null;
            walks.ToLook = null;
            walks.Walk = new float[graph.NodeCount];
            _mercNavBack ??= graph.Reversed();
            _mercNavBack.BeginCosts(walks.Sweep, walks.Floors, walks.Walk);
        }

        bool done;
        do done = _mercNavBack!.StepCosts(walks.Sweep, walks.Walk!, AiK.PlanChunkNodes);
        while (!done && !BudgetSpent);
        walks.Ready = done;
        return done ? walks.Walk : null;
    }

    private int[]? _mercNodeOf;

    /// <summary>The mercs' node at a node of the spies' graph, or -1 where no merc can walk.</summary>
    internal int MercNodeAt(int spyNode)
    {
        if (_mercNodeOf is null)
        {
            _mercNodeOf = new int[SpyNav.NodeCount];
            Array.Fill(_mercNodeOf, -2);
        }

        ref int known = ref _mercNodeOf[spyNode];
        if (known == -2) known = BeyondMercs(spyNode) ? -1 : MercNav.NearestNode(SpyNav.Node(spyNode).Floor);
        return known;
    }
}

/// <summary>Constants of the mercs' walks (play choices).</summary>
public static class MercWaysK
{
    /// <summary>Seconds between two looks for the floor a merc stands on.</summary>
    public const float NodeSeconds = 0.2f;

    /// <summary>Seconds between two rough reports, and their largest error along each axis (uu).</summary>
    public const float ReportSeconds = 2f, ReportBlur = 200f;

    /// <summary>Reach (uu) of the sweep round a merc, and seconds between two sweeps.</summary>
    public const float Near = 2400f, NearSeconds = 0.7f;

    /// <summary>A merc is expected to shoot from within this distance and height difference (uu).</summary>
    public const float ShotRange = 1800f, ShotHeight = 700f;

    /// <summary>One floor is traced for each block of this size (uu).</summary>
    public const float ShotBlock = 112f;
}
