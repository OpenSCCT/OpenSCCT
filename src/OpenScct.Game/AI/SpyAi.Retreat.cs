using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>How a spy who is told where the mercs are gets away from them (docs/AI.md, "What the spies are told").</summary>
public sealed partial class SpyAi
{
    /// <summary>The exposure of a spy who knows where the mercs are. It includes mercs behind them.</summary>
    private float LiveExposure(float now, out Pawn? threat, out float distance, out bool facing)
    {
        (threat, distance, facing) = (null, float.MaxValue, false);
        float best = 0f;
        FVector body = AiSight.BodyCenter(Pawn);
        foreach (AiWorld.MercPlace place in Mercs)
        {
            SPAWNDEFENSE merc = place.Merc;
            MercView view = ViewOf(place);
            FVector eye = view.Eye, to = body - eye;
            float d = to.Size();
            if (d > 2500f || merc.bStickyShocking || DisabledFor(merc, now) > 0.5f || SuitHidesFrom(eye) && !WatchedInEmf() || !World.LineOpen(eye, body)) continue;
            bool faces = d < 1f || (to | view.Look.Vector()) / d > 0.6f;
            float shows = d < 250f ? 1f : AiSight.LitStrength(World.LightOn(Pawn, eye), d, Difficulty);
            float e = (faces ? 1f : 0.3f) * shows * (1f - (d / 2500f));
            if (e <= best) continue;
            (best, threat, distance, facing) = (e, merc, d, faces);
        }

        return best;
    }

    /// <summary>True when a merc who can act looks this way with an open line, whatever the height.</summary>
    private bool InAMercsView(float now)
    {
        FVector body = AiSight.BodyCenter(Pawn);
        foreach (AiWorld.MercPlace place in Mercs)
        {
            MercView merc = ViewOf(place);
            if (DisabledFor(place.Merc, now) <= 0.5f && (merc.At - Pawn.Location).SizeSquared() < SpyAiK.DrawWatchedRange * SpyAiK.DrawWatchedRange &&
                merc.Faces(Pawn.Location, 0.5f) && World.LineOpen(merc.Eye, body)) return true;
        }

        return false;
    }

    protected override bool MustKeepMoving(float now) => KnowsMercs && InAMercsView(now);

    /// <summary>Seconds until a merc could stand at this spy node, or infinity where none can walk or all are far.</summary>
    private float MercAt(int node, float now)
    {
        int at = World.MercNodeAt(node);
        if (at < 0) return float.PositiveInfinity;
        float least = float.PositiveInfinity;
        foreach (AiWorld.MercPlace place in Mercs)
        {
            if (place.Near.Length == 0) continue;
            least = MathF.Min(least, DisabledFor(place.Merc, now) + (place.Near[at] / SpyAiK.MercPace));
        }

        return least;
    }

    /// <summary>
    /// The best place within a short run: the spy is there well before any merc, no merc has a line to it, and it is dark and
    /// no dead end. Null while the sweeps it reads are still running.
    /// </summary>
    private FVector? FindRetreat(FVector threatEye, bool hunted, bool found, float now)
    {
        NavGraph g = Follower.Graph;
        World.MeasureNear(!KnowsLive);
        if (WholeGraphCosts() is not { } reach) return null;
        List<int> nodes = HideNodes(reach);
        if (nodes.Count == 0) return null;
        FVector? best = null;
        float bestScore = float.MaxValue;
        bool bestSafe = false, blocked = now < _blockedUntil;
        IReadOnlyList<AiWorld.MercPlace> mercs = Mercs;
        int stride = Math.Max(1, nodes.Count / (hunted ? 160 : 80));
        // Start one node further each time, so several looks cover all of them.
        _retreatPhase = (_retreatPhase + 1) % stride;
        for (int i = _retreatPhase; i < nodes.Count; i += stride)
        {
            int n = nodes[i];
            FVector floor = g.Node(n).Floor, step = floor - Feet;
            if (found && step.SizeSquared() < 200f * 200f || FragLive && BlastReaches(floor)) continue;
            float mine = reach[n] / AiK.RunSpeed;
            float lead = MathF.Min(MercAt(n, now) - mine, 6f);
            bool safe = World.BeyondMercs(n);
            float light = (g.HasLight ? SvmMath.Max(0f, g.LightOf(n)) : 0.3f) + World.FlareLight(floor);
            float score = (-SpyAiK.RetreatLead * lead) + (mine * 0.35f) + light - (safe ? 1f : 0f);
            if (blocked && (step.SafeNormal() | _blockedWay) > 0.5f) score += 1.5f;
            if (score >= bestScore) continue;
            var body = floor + new FVector(0f, 0f, 60f);
            foreach (AiWorld.MercPlace place in mercs)
            {
                FVector eye = ViewOf(place).Eye;
                if ((eye - body).SizeSquared() > 3000f * 3000f || DisabledFor(place.Merc, now) > mine + 1f) continue;
                if (World.LineOpen(eye, body)) score += 2.5f;
                else if (CoverEnds(eye, body)) score += 0.8f;
                if (score >= bestScore) break;
            }

            if (score < bestScore) score += Security.Penalty(Bot, floor) * 0.001f;
            if (score < bestScore && !safe && DeadEnd(body)) score += SpyAiK.DeadEndCost;
            if (score < bestScore) score += WayPastThreat(g, reach, n, threatEye);
            if (score >= bestScore) continue;
            (bestScore, best, bestSafe) = (score, floor, safe);
        }

        _hideSpotSafe = bestSafe;
        return best;
    }

    private int _retreatPhase;

    private SimRandom? _weaveRandom;
    private float _weaveUntil = -100f;
    private int _weave;

    /// <summary>
    /// Runs in short slants left and right of the way, at no fixed beat, while a merc has a line. A straight run is easy to lead.
    /// </summary>
    private void Weave(float now, ref AiPlan plan)
    {
        if (Pawn.Physics != EPhysics.PHYS_Walking || plan.Keys.BT_Up == 0 || !plan.Keys.FastSpeed || Follower.ActiveLink >= 0 || _exposure <= 0.25f ||
            (plan.MoveYaw ?? plan.Yaw) is not { } way) return;
        if (now >= _weaveUntil || _weaveUntil > now + 2f)
        {
            _weaveRandom ??= World.Level.World.CreateRandom(1000 + Bot.Index, 86);
            _weaveUntil = now + _weaveRandom.RandRange(0.3f, 0.65f);
            _weave = (_weave > 0 ? -1 : 1) * (int)(_weaveRandom.RandRange(0.7f, 1.2f) * SpyAiK.WeaveDegrees * (65536f / 360f));
        }

        int turned = (way + _weave) & 0xFFFF;
        FVector to = Feet + (new FRotator(0, turned, 0).Vector() * 110f);
        if (Follower.Clear(Feet, to, crouched: false)) plan.MoveYaw = turned;
    }

    private readonly Dictionary<Pawn, (float Walk, float At)> _closing = new(ReferenceEqualityComparer.Instance);

    /// <summary>True when a merc is near by the way to walk and comes nearer.</summary>
    private bool MercClosesIn(float now)
    {
        World.MeasureNear(!KnowsLive);
        int node = Follower.Graph.NearestNode(Feet);
        int at = node < 0 ? -1 : World.MercNodeAt(node);
        if (at < 0) return false;
        bool closes = false;
        foreach (AiWorld.MercPlace place in Mercs)
        {
            if (place.Near.Length == 0 || DisabledFor(place.Merc, now) > 1f) continue;
            float walk = place.Near[at];
            if (!_closing.TryGetValue(place.Merc, out (float Walk, float At) was) || place.At > was.At + 2f || place.At < was.At)
                _closing[place.Merc] = was = (walk, place.At);
            closes |= walk < SpyAiK.ClosesRange && walk < was.Walk - 40f;
            if (place.At > was.At) _closing[place.Merc] = (walk, place.At);
        }

        return closes;
    }
}
