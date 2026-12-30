using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>
/// A stolen PS2 vial (docs/PS2-OBJECTIVES.md, "Bots"). One merc holds the drop zone. The others cut the carrier off on the
/// way he is likely to take and come back along it. They go by the theft everybody is told of, the place the vial was
/// last seen at and the map, never by where the carrier is.
/// </summary>
public sealed partial class MercAi
{
    public const int GVial = 12;

    /// <summary>A spy with the vial makes about this much way (uu/s): he runs and sneaks by turns.</summary>
    private const float CarrierPace = 230f;

    private const float VialMargin = 1f, VialSearchSeconds = 20f, VialStep = 500f, VialScore = 1.35f;

    private readonly List<FVector> _vialWay = new();
    private AiWorld.VialRun? _vial;
    private float _vialSignAt = -1f, _vialSearchAt = -1f;
    private bool _vialPlanned, _vialDone;
    private AiSearch? _vialSearch;
    private AiContact? _vialTrail;

    /// <summary>The next place he goes to for a stolen vial.</summary>
    internal FVector? VialGoal => _vialWay.Count > 0 ? _vialWay[0] : null;

    /// <summary>The score of going for a vial that lies about or for its carrier, or 0.</summary>
    private float VialOption(float now)
    {
        if (World.FreeForAll) return 0f;
        foreach (AiWorld.VialRun run in World.Vials)
        {
            if (run.Lies)
            {
                if (MateNearerTo(run.Flag.Location)) continue;
                _vial = run;
                return VialScore;
            }

            if (!run.Carried || now - run.TakenAt < Bot.ReactionTime + AlarmK.SetOffSeconds) continue;
            // The theft, or the last time he or a mate made the carrier out, whichever is later.
            float sign = run.TakenAt;
            FVector from = run.From;
            if (run.Flag.FlagCarrier is { } carrier && Bot.Memory.Find(carrier) is { Visible: false } seen && seen.LastConfirmedAt > sign)
                (sign, from) = (seen.LastConfirmedAt, seen.Position);
            if (!ReferenceEquals(run, _vial) || sign > _vialSignAt + 4f)
            {
                DropVial();
                (_vial, _vialSignAt, _vialDone) = (run, sign, false);
            }

            if (_vialDone || HoldsZone(run)) continue;
            if (!_vialPlanned && !PlanCutOff(run, from, sign, now)) continue;
            if (_vialWay.Count > 0 || _vialSearchAt >= 0f) return VialScore;
        }

        return 0f;
    }

    /// <summary>The living merc nearest to the drop zone when the vial goes, bot or person, stays there.</summary>
    private bool HoldsZone(AiWorld.VialRun run)
    {
        if (run.Holder is not { bDeleteMe: false, Health: > 0 })
        {
            run.Holder = null;
            float best = float.MaxValue;
            foreach (Actor? at in run.Flag.DropZone)
            {
                if (at is not SFlagDropZone zone || AiWorld.ZoneNode(World.MercNav, zone) < 0) continue;
                foreach (SPAWNDEFENSE merc in World.Level.DynamicActors<SPAWNDEFENSE>())
                {
                    float d = (merc.Location - zone.Location).Size();
                    if (merc.bDeleteMe || merc.Health <= 0 || d >= best) continue;
                    best = d;
                    run.Holder = merc;
                }
            }
        }

        return ReferenceEquals(run.Holder, Pawn);
    }

    /// <summary>
    /// The way from the last sign to the nearest zone, and on it the first place he reaches before the carrier can. From
    /// there he goes back along it. False while the walks are being measured.
    /// </summary>
    private bool PlanCutOff(AiWorld.VialRun run, FVector from, float sign, float now)
    {
        if (WholeGraphCosts() is not { } mine) return false;
        NavGraph graph = Follower.Graph;
        int node = graph.NearestNode(from, 0f, 300f);
        float[]? way = null;
        if (node >= 0)
        {
            foreach (Actor? at in run.Flag.DropZone)
            {
                if (at is not SFlagDropZone zone) continue;
                if (World.WayToZone(zone) is not { } costs) return false;
                if (float.IsFinite(costs[node]) && (way is null || costs[node] < way[node])) way = costs;
            }
        }

        _vialPlanned = true;
        _vialWay.Clear();
        if (way is not null)
        {
            float whole = way[node], gone = (now - sign) * CarrierPace, last = 0f;
            for (int n = node, steps = 0; steps < 4000 && way[n] > 0f; steps++)
            {
                float done = whole - way[n];
                if (steps == 0 || done - last >= VialStep)
                {
                    last = done;
                    if (float.IsFinite(mine[n])) _vialWay.Insert(0, graph.Node(n).Floor);
                    if (steps > 0 && (mine[n] / AiK.RunSpeed) + VialMargin < (done - gone) / CarrierPace) break;
                }

                int next = n;
                foreach ((int to, _, _, _) in graph.EdgesOf(n))
                    if (way[to] < way[next]) next = to;
                if (next == n) break;
                n = next;
            }
        }

        if (_vialWay.Count == 0 && node >= 0 && float.IsFinite(mine[node])) _vialWay.Add(graph.Node(node).Floor);
        _vialDone = _vialWay.Count == 0;
        return !_vialDone;
    }

    private void HuntVial(float now, ref AiPlan plan)
    {
        if (_vial is not { } run) return;
        if (run.Lies)
        {
            FVector lies = run.Flag.Location;
            if (NavFollower.Horizontal(lies - Feet) < 90f && MathF.Abs(lies.Z - Feet.Z) < 80f)
            {
                LookAt(lies, ref plan);
                plan.Keys.BT_Up = 1;
                plan.MoveYaw = NavFollower.YawTo(Pawn.Location, lies);
                return;
            }

            int node = Follower.Graph.NearestNode(lies, 0f, 200f);
            if (node >= 0) MoveTo(Follower.Graph.Node(node).Floor, now, ref plan, sneak: false);
            return;
        }

        if (_vialWay.Count > 0)
        {
            bool going = MoveTo(_vialWay[0], now, ref plan, sneak: false);
            if (OpeningWay || (Feet - _vialWay[0]).Size() > 90f && !Follower.Arrived && (going || !Follower.Failed)) return;
            _vialTrail = new AiContact(Pawn) { Position = _vialWay[0], Time = now, Confidence = 1f };
            _vialWay.RemoveAt(0);
            if (_vialWay.Count > 0) return;
            _vialSearchAt = now;
            _investigateArrived = -1f;
            (_vialSearch ??= new AiSearch(World, Bot, 1)).Reset();
            return;
        }

        if (_vialSearchAt >= 0f && now - _vialSearchAt < VialSearchSeconds && SearchRound(_vialSearch!, _vialTrail!, now, ref plan)) return;
        EndVialSearch();
        _vialDone = true;
    }

    private void EndVialSearch()
    {
        if (_vialSearchAt >= 0f) World.Teams[1].ReleaseSearch(Bot);
        _vialSearchAt = -1f;
    }

    private void DropVial()
    {
        EndVialSearch();
        _vial = null;
        _vialWay.Clear();
        _vialPlanned = _vialDone = false;
        _vialSignAt = -1f;
    }
}
