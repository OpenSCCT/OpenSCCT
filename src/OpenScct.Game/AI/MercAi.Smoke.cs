using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// The merc and smoke. Inside a cloud he sees nothing and faints after a few seconds without his mask: he walks out,
/// by a way that keeps off the last place he saw the spy. With a cloud between him and the spy he fires a short burst
/// where the spy was, then moves to where he sees the cloud's edges and watches them until it thins. He does not walk
/// into a cloud, except to a bomb, a downed spy or a terminal being hacked.
/// </summary>
public sealed partial class MercAi
{
    private const float SmokeEdge = 70f;
    private const float WatchNear = 380f, WatchFar = 1000f, WatchWalk = 1100f;

    private readonly PriorityQueue<int, (float Cost, int Node)> _nearQueue = new();
    private readonly Dictionary<int, float> _nearCost = new();
    private readonly Dictionary<int, int> _nearFrom = new();
    private readonly HashSet<int> _nearOpen = new();
    private readonly List<FVector> _smokeRim = new();
    private float _inSmokeSince = -1f;
    private FVector _smokeExit;
    private float _smokeExitUntil = -100f, _smokeSearchNext = -100f;
    private FVector _watchCloud, _watchSpot;
    private float _watchPickedAt = -100f, _rimAt = -100f;
    private int _rim;

    /// <summary>Searches of the floors round him (tests: a search costs up to 500 nodes).</summary>
    internal int FloorSearches { get; private set; }

    /// <summary>
    /// The floor nearest on foot for which <paramref name="score"/> gives a number, lowest walk plus score first; null
    /// when there is none within <paramref name="reach"/>. Walking and crouching only, not through a closed
    /// door, at most 500 nodes.
    /// </summary>
    private FVector? NearFloor(float reach, Func<FVector, float?> score)
    {
        FloorSearches++;
        NavGraph graph = Follower.Graph;
        int start = graph.NearestNode(Pawn.Location, Pawn.CollisionHeight);
        if (start < 0) return null;
        _nearQueue.Clear();
        _nearCost.Clear();
        _nearFrom.Clear();
        _nearOpen.Clear();
        _nearCost[start] = 0f;
        _nearQueue.Enqueue(start, (0f, start));
        IReadOnlySet<int> bad = World.BadLinks(false);
        FVector? best = null;
        float bestScore = float.MaxValue;
        int expanded = 0;
        while (expanded < 500 && _nearQueue.TryDequeue(out int node, out (float Cost, int Node) at))
        {
            if (!_nearCost.TryGetValue(node, out float known) || at.Cost > known) continue;
            if (at.Cost >= bestScore) break;
            expanded++;
            FVector floor = graph.Node(node).Floor;
            if (_nearFrom.TryGetValue(node, out int before) &&
                !World.BodyFits(graph.Node(before).Floor, floor))
            {
                // Another way may still lead there.
                _nearCost.Remove(node);
                continue;
            }

            _nearOpen.Add(node);
            if (graph.Node(node).Standing && score(floor) is { } extra && at.Cost + extra < bestScore)
            {
                bestScore = at.Cost + extra;
                best = floor;
            }

            foreach ((int to, NavEdgeKind kind, float cost, int link) in graph.EdgesOf(node))
            {
                float total = at.Cost + cost;
                if (total > reach || kind is not (NavEdgeKind.Walk or NavEdgeKind.Crouch) || bad.Contains(link) ||
                    _nearCost.TryGetValue(to, out float old) && old <= total) continue;
                _nearCost[to] = total;
                _nearFrom[to] = node;
                _nearQueue.Enqueue(to, (total, to));
            }
        }

        World.ChargeWork(expanded * 3);
        return best;
    }

    /// <summary>
    /// The cost that keeps the route to a floor of <see cref="NearFloor"/> on the floors that search found open: the
    /// planner knows a shorter way through a door, and there is no time to open one.
    /// </summary>
    private float KeepToNear(int node) => _nearOpen.Contains(node) ? 0f : 1500f;

    /// <summary>Goals that go into a cloud for a moment: the thing he goes for is inside.</summary>
    private bool SmokeWorthEntering => Goal is GDefuse or GFinish || Goal == GRespond && !_responseCover;

    /// <summary>In a cloud: out of it. True while that has the keys.</summary>
    private bool LeaveSmoke(float now, ref AiPlan plan)
    {
        if (!World.InSmoke(AiSight.Eye(Pawn)) && !World.InSmoke(Pawn.Location))
        {
            _inSmokeSince = -1f;
            if (now >= _smokeExitUntil) return false;
            // A few steps more: the edge is no place to stop.
        }
        else
        {
            if (_inSmokeSince < 0f) _inSmokeSince = now;

            // With the mask on, or for a couple of breaths, he may go for what is inside.
            if (now - _inSmokeSince < Bot.ReactionTime || SmokeWorthEntering && (Pawn.bGasMask || now - _inSmokeSince < 2.5f)) return false;
        }

        bool noExit = now >= _smokeExitUntil;
        if (noExit && now < _smokeSearchNext) return false;
        if (noExit || now >= _smokeSearchNext && World.InSmoke(_smokeExit + new FVector(0f, 0f, 90f), 20f))
        {
            _smokeSearchNext = now + NoFloorSeconds;
            AiContact? near = _target ?? _investigating;
            FVector? out_ = NearFloor(1400f, floor => World.InSmoke(floor + new FVector(0f, 0f, 90f), SmokeEdge) ? null
                : near is not null && (floor - near.Position).Size() < 350f ? 400f : 0f);
            if (out_ is not { } exit)
            {
                _smokeExitUntil = -100f;
                return false;
            }

            _smokeExit = exit;
            _smokeExitUntil = now + 2.5f;
        }

        if ((Feet - _smokeExit).Size() < 70f)
        {
            _smokeExitUntil = -100f;
            return false;
        }

        MoveTo(_smokeExit, now, ref plan, sneak: false, penalty: KeepToNear);
        if (OpeningWay) return true;
        if ((_target ?? _investigating) is { } seen &&
            MercSmokeTactics.LastSeenShot(World, AiSight.Eye(Pawn), seen, now, out FVector remembered))
        {
            float spread = Spread(now, 3f);
            Aim(remembered, ref plan);
            Shoot(now, remembered, spread, ref plan);
        }

        return true;
    }

    /// <summary>The contact's last place is in a cloud (or at its edge) that he cannot see past.</summary>
    private bool BehindSmoke(AiContact c) => World.SmokeBetween(AiSight.Eye(Pawn), c.Position) && World.InSmoke(c.Position, 200f);

    /// <summary>
    /// The spy is behind a cloud: a short burst where he was seen last, then a place from where the cloud's edges show,
    /// watching the place he was in and the edges in turn. Nothing of an unseen spy is followed.
    /// </summary>
    private void WatchSmoke(AiContact c, float now, ref AiPlan plan)
    {
        FVector eye = AiSight.Eye(Pawn);
        if ((_watchCloud - c.Position).SizeSquared() > 250f * 250f || now - _watchPickedAt > 12f)
        {
            _watchCloud = c.Position;
            _watchPickedAt = now;
            _rimAt = -100f;
            PickWatchSpot(c.Position);
        }

        if ((Feet - _watchSpot).Size() > 60f)
        {
            MoveTo(_watchSpot, now, ref plan, sneak: false);
            if (OpeningWay) return;
        }

        if (MercSmokeTactics.LastSeenShot(World, eye, c, now, out FVector remembered))
        {
            float spread = Spread(now, 3f);
            Aim(remembered, ref plan);
            Shoot(now, remembered, spread, ref plan);
            return;
        }

        if (now >= _rimAt)
        {
            _rimAt = now + (1f + Bot.Random.FRand()) * Bot.Personality.Tempo;
            _rim = _smokeRim.Count == 0 ? -1 : Bot.Random.Rand(_smokeRim.Count + 1) - 1;
        }

        LookAtPlace(_rim >= 0 && _rim < _smokeRim.Count ? _smokeRim[_rim] : c.Position, ref plan);
    }

    /// <summary>A near floor out of the smoke, not too close to it, that sees as much of its edge as may be.</summary>
    private void PickWatchSpot(FVector center)
    {
        _smokeRim.Clear();
        Span<FVector> rim = stackalloc FVector[8];
        int n = 0;
        for (int i = 0; i < 8; i++)
        {
            FVector ray = new FRotator(0, i * 8192, 0).Vector();
            FVector at = center + (ray * 280f);
            while (World.InSmoke(at, 30f) && (at - center).Size() < 900f) at += ray * 60f;
            if (World.LineOpen(center, at)) rim[n++] = at;
        }

        FVector[] edges = rim[..n].ToArray();
        _watchSpot = Feet;
        int tested = 0;
        FVector? spot = edges.Length == 0 ? null : NearFloor(WatchWalk, floor =>
        {
            FVector head = floor + new FVector(0f, 0f, 150f);
            float away = (floor - center).Size();
            if (away is < WatchNear or > WatchFar || World.InSmoke(head, SmokeEdge) || ++tested % 3 != 1 || tested > 150) return null;
            int sees = 0;
            foreach (FVector edge in edges)
            {
                if (!World.SmokeBetween(head, edge) && World.LineOpen(head, edge)) sees++;
            }

            if (sees == 0) return null;
            // Not where he fired from: the spy knows that place.
            return (260f * (edges.Length - sees)) + ((floor - Feet).Size() < 200f ? 900f : 0f);
        });
        World.ChargeWork(tested * 2);
        if (spot is { } chosen) _watchSpot = chosen;
        FVector from = _watchSpot + new FVector(0f, 0f, 150f);
        foreach (FVector edge in edges)
        {
            if (!World.SmokeBetween(from, edge) && World.LineOpen(from, edge)) _smokeRim.Add(edge);
        }
    }

    /// <summary>The next step of a walk would go into a cloud or a blast: he waits at its edge and watches it instead.</summary>
    protected override bool WaitOnWay(ref AiPlan plan)
    {
        if (_fleeing) return false;
        if (_blasts.Count > 0 && Pawn.Physics == EPhysics.PHYS_Walking && !OpeningWay && !InBlast(Feet, 0f))
        {
            for (int i = Follower.NextIndex; i < Follower.Path.Count && i < Follower.NextIndex + 4; i++)
            {
                FVector at = Follower.Path[i].Point;
                if ((at - Feet).Size() > 250f) break;
                if (InBlast(at)) return true;
            }
        }

        if (World.Smokes.Count == 0 || SmokeWorthEntering || OpeningWay || Pawn.Physics != EPhysics.PHYS_Walking || World.InSmoke(Pawn.Location) ||
            World.InSmoke(AiSight.Eye(Pawn))) return false;
        for (int i = Follower.NextIndex; i < Follower.Path.Count && i < Follower.NextIndex + 3; i++)
        {
            FVector at = Follower.Path[i].Point;
            if ((at - Feet).Size() > 220f) return false;
            if (!World.InSmoke(at + new FVector(0f, 0f, 90f), 20f)) continue;
            LookAt(at + new FVector(0f, 0f, 90f), ref plan);
            return true;
        }

        return false;
    }
}
