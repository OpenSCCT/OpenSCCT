using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// How a merc handles smoke, which blinds and, without a mask, knocks out after a few seconds. Enters it only for a
/// spy, a bomb or a terminal being hacked.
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
    private FVector _smokeExit, _smokeToward;
    private float _smokeExitUntil = -100f, _smokeSearchNext = -100f;
    private FVector _watchCloud, _watchSpot;
    private float _watchPickedAt = -100f, _rimAt = -100f;
    private int _rim;

    /// <summary>Number of floor searches. Each costs up to 500 nodes (tests).</summary>
    internal int FloorSearches { get; private set; }

    /// <summary>The floor with the lowest walk plus score, or null. Searches at most 500 nodes.</summary>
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

    /// <summary>Extra cost that keeps the route on the floors that <see cref="NearFloor"/> found open.</summary>
    private float KeepToNear(int node) => _nearOpen.Contains(node) ? 0f : 1500f;

    /// <summary>True for goals inside a cloud that are worth entering it for.</summary>
    private bool SmokeWorthEntering => Goal is GDefuse or GFinish || Goal == GRespond && !_responseCover;

    /// <summary>Breath kept for the last steps (s), and the time before a merc who does not cough faints (s).</summary>
    private const float BreathKept = 1f, BreathFull = 6f;

    /// <summary>How far past the spy's last place to run (uu), and the speed that counts as standing (uu/s).</summary>
    private const float ChasePast = 450f, ChaseRunning = 60f, ChaseSeconds = 10f, ChaseBurstSeconds = 2.5f;

    /// <summary>Seconds the merc can still stay in a cloud before fainting.</summary>
    private float Breath(float now) => Pawn.bGasMask ? 1000f
        : (Pc.bInSmoke ? MathF.Min(BreathFull, Pc.fSmoke_FallDate - now) : BreathFull) - BreathKept;

    /// <summary>The recently seen spy being chased, or null.</summary>
    private AiContact? Chased(float now) => Goal is GEngage or GInvestigate or GCutOff && (_target ?? _investigating) is { } c &&
        now - c.LastConfirmedAt < ChaseSeconds && c.Pose is not { Alive: false } ? c : null;

    /// <summary>Where the spy was heading when last seen.</summary>
    private FVector Ahead(AiContact c)
    {
        var way = new FVector(c.Velocity.X, c.Velocity.Y, 0f);
        if (way.Size() < ChaseRunning) way = new FVector(c.Position.X - Pawn.Location.X, c.Position.Y - Pawn.Location.Y, 0f);
        FVector ahead = c.Position + (way.SafeNormal() * ChasePast);
        return World.LineOpen(c.Position, ahead) ? ahead : c.Position;
    }

    /// <summary>True when the merc chases a spy and has enough breath to get through the nearby clouds.</summary>
    private bool PushesThrough(float now)
    {
        if (Chased(now) is not { } c) return false;
        float across = 0f;
        foreach (SSmokeEmitter smoke in World.Smokes)
            if (!smoke.bDeleteMe && MathF.Min((smoke.Location - Pawn.Location).Size(), (smoke.Location - c.Position).Size()) < smoke.RadiusEffect + 250f)
                across += 2f * smoke.RadiusEffect;
        return across / AiK.RunSpeed < Breath(now);
    }

    private FVector _pushFor, _pushTo;
    private float _pushAt = -100f;

    /// <summary>Follows the spy through the cloud, firing at the last place while that makes sense.</summary>
    private void PushOn(AiContact c, float now, ref AiPlan plan)
    {
        if (now - _pushAt > 3f || (_pushFor - c.Position).SizeSquared() > 150f * 150f)
        {
            _pushAt = now;
            _pushFor = c.Position;
            int node = Follower.Graph.NearestNode(Ahead(c), 0f, 300f);
            if (node < 0) node = Follower.Graph.NearestNode(c.Position, 0f, 300f);
            _pushTo = node < 0 ? c.Position : Follower.Graph.Node(node).Floor;
        }

        MoveTo(_pushTo, now, ref plan, sneak: false);
        if (OpeningWay || !SmokeShot(c, now, out FVector remembered)) return;
        float spread = Spread(now, 3f);
        Aim(remembered, ref plan);
        Shoot(now, remembered, spread, ref plan);
    }

    /// <summary>Leaves a cloud. True while it owns the keys.</summary>
    private bool LeaveSmoke(float now, ref AiPlan plan)
    {
        if (!World.InSmoke(AiSight.Eye(Pawn)) && !World.InSmoke(Pawn.Location))
        {
            _inSmokeSince = -1f;
            if (now >= _smokeExitUntil) return false;
            // Go a few steps past the edge.
        }
        else
        {
            if (_inSmokeSince < 0f)
            {
                _inSmokeSince = now;
                // What the merc was doing when the cloud closed in.
                _smokeToward = Goal == GGuard && _post is not null ? _postFloor : Follower.HasGoal ? Follower.Goal : Feet;
            }

            // With a mask or enough breath the merc may go for what is inside.
            if (now - _inSmokeSince < Bot.ReactionTime || SmokeWorthEntering && Breath(now) > 0.5f) return false;
        }

        bool noExit = now >= _smokeExitUntil;
        if (noExit && now < _smokeSearchNext) return false;
        if (noExit || now >= _smokeSearchNext && World.InSmoke(_smokeExit + new FVector(0f, 0f, 90f), 20f))
        {
            _smokeSearchNext = now + NoFloorSeconds;
            // No farther than the breath lasts. Without such a floor take the nearest.
            float reach = MathF.Max(0f, Breath(now)) * AiK.RunSpeed * 0.8f;
            AiContact? chased = Chased(now);
            FVector toward = chased is not null ? Ahead(chased) : _smokeToward;
            float pull = chased is not null ? 1.5f : 0.6f;
            FVector feet = Feet;
            FVector? out_ = NearFloor(1400f, floor => World.InSmoke(floor + new FVector(0f, 0f, 90f), SmokeEdge) ? null
                : (floor - feet).Size() > reach ? 20000f : (floor - toward).Size() * pull);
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
            SmokeShot(seen, now, out FVector remembered))
        {
            float spread = Spread(now, 3f);
            Aim(remembered, ref plan);
            Shoot(now, remembered, spread, ref plan);
        }

        return true;
    }

    /// <summary>True when the contact's last place is in or near a cloud the merc cannot see past.</summary>
    private bool BehindSmoke(AiContact c) => World.SmokeBetween(AiSight.Eye(Pawn), c.Position) && World.InSmoke(c.Position, 200f);

    /// <summary>Spy behind a cloud: fires a short burst, then watches the cloud's edges in turn.</summary>
    private void WatchSmoke(AiContact c, float now, ref AiPlan plan)
    {
        // Follow a running spy at once, a standing one after the burst.
        if ((c.Velocity.Size() > ChaseRunning || now - c.LastConfirmedAt > ChaseBurstSeconds) && PushesThrough(now))
        {
            PushOn(c, now, ref plan);
            return;
        }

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

        if (SmokeShot(c, now, out FVector remembered))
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

    /// <summary>Picks a nearby floor outside the smoke that sees as much of its edge as possible.</summary>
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
            // Not where the merc fired from: the spy knows that place.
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

    /// <summary>Waits and watches at the edge when the next step would enter a cloud or a blast.</summary>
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
            World.InSmoke(AiSight.Eye(Pawn)) || PushesThrough(World.Now)) return false;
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
