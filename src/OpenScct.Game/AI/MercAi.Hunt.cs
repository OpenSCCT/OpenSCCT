using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// Two traps mercs set together or alone. With one on a fleeing spy's heels the other goes to the way out the spy is
/// likely to take and waits there. After a search that found nothing a merc sometimes walks off for all to hear, then
/// comes back quietly to where he sees the places he did not get to look at. Both go by what he saw, heard or was told.
/// </summary>
public sealed partial class MercAi
{
    public const int GCutOff = 8;
    public const int GFeint = 9;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the ways out are taken this far along the floors from where the spy was, and looked at this much farther")]
    private const float ExitNear = 700f, ExitFar = 1150f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how long he waits at the way out")]
    private const float CutOffWait = 6f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: one roll per spy in this time")]
    private const float CutOffRollSeconds = 12f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the pause between two feints")]
    private const float FeintAgainSeconds = 45f;

    private AiContact? _runner;
    private FVector _runnerWas, _exit, _exitPost;
    private float _cutRollUntil = -100f, _cutUntil = -100f;
    private Pawn? _cutRolledFor;
    private bool _cutRollOk, _cutArrived;

    private int _feintPhase;
    private float _feintAt, _feintNext = -100f, _feintJudged = -100f;
    private FVector _feintSpot, _feintOrigin;
    private readonly List<FVector> _unsearched = new();
    private readonly Dictionary<int, int> _exitCount = new();

    /// <summary>Ways out he went to stand at, and feints begun (diagnostics).</summary>
    public int CutOffs { get; private set; }

    public int Feints { get; private set; }

    /// <summary>Where he waits for the spy (tests).</summary>
    internal FVector ExitPost => _exitPost;

    // ---- cutting off -----------------------------------------------------------------------------------------

    /// <summary>
    /// The spy a mate is after and this merc can head off, or null. The plan holds until its time is over, the spy turns
    /// up elsewhere, or the mate is gone.
    /// </summary>
    private AiContact? CutOff(float now)
    {
        if (Goal == GCutOff && _runner is { Visible: false } held && now < _cutUntil && (held.Position - _runnerWas).Size() < ExitNear) return held;
        _runner = null;
        if (World.FreeForAll || Bot.PlaysAlone(now) || LastLife) return null;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            float away = (c.Position - Pawn.Location).Size();
            if (c.Visible || now - c.Time > 4f || c.Confidence < 0.35f || away is < 500f or > 3200f || !MateChases(c, away)) continue;
            if (!ReferenceEquals(_cutRolledFor, c.Pawn) || now >= _cutRollUntil)
            {
                _cutRolledFor = c.Pawn;
                _cutRollUntil = now + CutOffRollSeconds;
                _cutRollOk = Bot.Random.FRand() < Difficulty.Teamwork * (0.25f + (0.2f * (int)Difficulty.Skill)) * Traits.Factor(AiTrait.Hunting);
            }

            if (!_cutRollOk || World.BudgetSpent || WholeGraphCosts() is not { } costs) continue;
            _cutRollOk = false; // One look for a way out a roll.
            if (!FindExit(c, costs, now)) continue;
            _runner = c;
            _runnerWas = c.Position;
            _cutArrived = false;
            _cutUntil = now + (costs[Follower.Graph.NearestNode(_exitPost, 0f)] / AiK.RunSpeed) + CutOffWait;
            CutOffs++;
            return c;
        }

        return null;
    }

    /// <summary>A mate is nearer to the spy by a good stretch, and on him: a bot in a fight or a search, or a player close to the place.</summary>
    private bool MateChases(AiContact c, float mine)
    {
        foreach (SPAWNDEFENSE mate in World.Level.DynamicActors<SPAWNDEFENSE>())
        {
            if (ReferenceEquals(mate, Pawn) || mate is not { bDeleteMe: false, Health: > 0, bSleeping: false, bLyingOnGround: false }) continue;
            float his = (c.Position - mate.Location).Size();
            if (his + 200f > mine) continue;
            MercAi? brain = null;
            foreach (AiController other in World.Bots)
            {
                if (ReferenceEquals(other.Pawn, mate)) brain = other.Brain as MercAi;
            }

            if (brain is null ? his < 1200f : brain.Goal is GEngage or GInvestigate or GAlarm) return true;
        }

        return false;
    }

    /// <summary>
    /// The way out of the area round <paramref name="c"/> most floors beyond lie behind, that he was heading for and the
    /// mate is not standing in, and a floor beyond it that this merc reaches first.
    /// </summary>
    private bool FindExit(AiContact c, float[] costs, float now)
    {
        NavGraph graph = Follower.Graph;
        int start = graph.NearestNode(c.Position, 0f, 300f);
        if (start < 0) return false;
        _nearQueue.Clear();
        _nearCost.Clear();
        _nearFrom.Clear();
        _exitCount.Clear();
        _nearCost[start] = 0f;
        _nearQueue.Enqueue(start, (0f, start));
        IReadOnlySet<int> bad = World.BadLinks(false);
        int expanded = 0, beyond = 0;
        while (expanded < 4096 && _nearQueue.TryDequeue(out int node, out (float Cost, int Node) at))
        {
            if (at.Cost > _nearCost[node]) continue;
            expanded++;
            if (at.Cost > ExitNear)
            {
                // The floor the way here left the area by.
                int door = node;
                while (_nearFrom.TryGetValue(door, out int before) && _nearCost[before] > ExitNear) door = before;
                _exitCount[door] = _exitCount.GetValueOrDefault(door) + 1;
                beyond++;
            }

            foreach ((int to, NavEdgeKind _, float cost, int link) in graph.EdgesOf(node))
            {
                float total = at.Cost + cost;
                if (total > ExitFar || bad.Contains(link) || _nearCost.TryGetValue(to, out float old) && old <= total) continue;
                _nearCost[to] = total;
                _nearFrom[to] = node;
                _nearQueue.Enqueue(to, (total, to));
            }
        }

        World.ChargeWork(expanded * 2);
        if (beyond == 0) return false;
        FVector mate = NearestMate(c.Position), heading = new FVector(c.Velocity.X, c.Velocity.Y, 0f).SafeNormal();
        FVector chase = new FVector(mate.X - c.Position.X, mate.Y - c.Position.Y, 0f).SafeNormal();
        float head = ExitNear / AiK.RunSpeed - (now - c.Time);
        int best = -1;
        float bestScore = float.MinValue;
        foreach ((int door, int count) in _exitCount)
        {
            float mine = costs[door] / AiK.RunSpeed;
            if (!float.IsFinite(mine) || mine > head + 2.5f) continue;
            FVector to = graph.Node(door).Floor - c.Position;
            to = new FVector(to.X, to.Y, 0f).SafeNormal();
            float score = ((float)count / beyond) + (0.5f * (to | heading)) - (0.6f * (to | chase)) - (0.08f * mine);
            // The order of a dictionary is no order: the node number settles a tie.
            if (score < bestScore || score == bestScore && door > best) continue;
            bestScore = score;
            best = door;
        }

        if (best < 0) return false;
        _exit = graph.Node(best).Floor;
        _exitPost = _exit;
        float nearest = float.MaxValue;
        FVector eye = new(0f, 0f, 150f);
        int tested = 0;
        foreach (int node in NodesAround(_exit, 550f))
        {
            FVector floor = graph.Node(node).Floor;
            // Beyond the way out, off it, with the eyes on it.
            if (!_nearCost.TryGetValue(node, out float from) || from < ExitNear + 100f || (floor - _exit).Size() < 220f || !graph.Node(node).Standing ||
                costs[node] >= nearest || ++tested > 60 || !World.LineOpen(floor + eye, _exit + new FVector(0f, 0f, 60f))) continue;
            nearest = costs[node];
            _exitPost = floor;
        }

        World.ChargeWork(tested * AiK.TraceWork);
        return true;
    }

    private FVector NearestMate(FVector place)
    {
        FVector best = place;
        float distance = float.MaxValue;
        foreach (SPAWNDEFENSE mate in World.Level.DynamicActors<SPAWNDEFENSE>())
        {
            float d = (mate.Location - place).SizeSquared();
            if (ReferenceEquals(mate, Pawn) || mate.bDeleteMe || mate.Health <= 0 || d >= distance) continue;
            distance = d;
            best = mate.Location;
        }

        return best;
    }

    private void HeadOff(float now, ref AiPlan plan)
    {
        if (!_cutArrived && (Follower.Arrived && Follower.HasGoal || (Feet - _exitPost).Size() < 70f))
        {
            _cutArrived = true;
            _cutUntil = now + CutOffWait * (0.8f + (0.4f * Bot.Random.FRand()));
        }

        if (!_cutArrived)
        {
            if (!MoveTo(_exitPost, now, ref plan, sneak: false)) _cutUntil = now;
            if (OpeningWay) return;
        }

        FVector watch = _exit + new FVector(0f, 0f, 60f);
        if (_cutArrived || World.LineOpen(AiSight.Eye(Pawn), watch)) LookAtPlace(watch, ref plan);
    }

    // ---- the feint -------------------------------------------------------------------------------------------

    /// <summary>
    /// A search just ended with nobody found and places left that he could not see into: now and then, more often with
    /// skill, he makes as if he gave up. True while the feint is on.
    /// </summary>
    private bool Feinting(float now)
    {
        if (_feintPhase > 0 && now - _feintAt < 14f) return true;
        _feintPhase = 0;
        if (Search.FinishedAt <= _feintJudged) return false;
        _feintJudged = Search.FinishedAt;
        if (now < _feintNext || now - Search.FinishedAt > 1f || (Search.Origin - Feet).Size() > 900f ||
            Bot.Random.FRand() >= (0.08f + (0.14f * (int)Difficulty.Skill)) * SvmMath.Min(1.2f, Bot.Personality.Curiosity)) return false;
        Search.Unsearched(_unsearched);
        if (_unsearched.Count == 0) return false;
        _feintOrigin = Search.Origin;
        if (NearFloor(1300f, floor => (floor - _feintOrigin).Size() < 600f ? null
                : World.LineOpen(_feintOrigin + new FVector(0f, 0f, 60f), floor + new FVector(0f, 0f, 120f)) ? 600f : 0f) is not { } away) return false;
        _feintSpot = away;
        _feintPhase = 1;
        _feintAt = now;
        _feintNext = now + FeintAgainSeconds;
        Feints++;
        return true;
    }

    private void Feint(float now, ref AiPlan plan)
    {
        switch (_feintPhase)
        {
            case 1:
                // Off at a run, for all to hear.
                if ((Feet - _feintSpot).Size() > 70f && MoveTo(_feintSpot, now, ref plan, sneak: false)) return;
                Next(2);
                _lookAt = now + 0.8f + (1.4f * Bot.Random.FRand());
                return;
            case 2:
                if (now < _lookAt) return;
                if (WatchOver() is not { } post)
                {
                    _feintPhase = 0;
                    return;
                }

                _feintSpot = post;
                Next(3);
                return;
            case 3:
                // Back again crouched, which makes no sound, once he is near enough to be heard.
                if ((Feet - _feintSpot).Size() > 60f && MoveTo(_feintSpot, now, ref plan, sneak: false))
                {
                    plan.Crouched = (Feet - _feintOrigin).Size() < 800f;
                    return;
                }

                Next(4);
                _lookAt = now;
                return;
            default:
                if (now - _feintAt > 7f || _unsearched.Count == 0)
                {
                    _feintPhase = 0;
                    return;
                }

                plan.Crouched = true;
                if (now >= _lookAt)
                {
                    _lookAt = now + (1.5f * Bot.Personality.Tempo);
                    _watchIndex++;
                }

                LookAtPlace(_unsearched[_watchIndex % _unsearched.Count] + new FVector(0f, 0f, AiK.SpyCrouchHeight), ref plan);
                return;
        }

        void Next(int phase)
        {
            _feintPhase = phase;
            _feintAt = now;
            Follower.Clear();
        }
    }

    /// <summary>A floor near the place that sees at least one of the spots he did not get to look at, the more the better.</summary>
    private FVector? WatchOver()
    {
        int tested = 0;
        FVector? found = NearFloor(1500f, floor =>
        {
            if ((floor - _feintOrigin).Size() is < 250f or > 900f || ++tested > 120) return null;
            int sees = 0;
            foreach (FVector spot in _unsearched)
            {
                float d = (spot - floor).Size();
                if (d is > 200f and < 900f && World.LineOpen(floor + new FVector(0f, 0f, 100f), spot + new FVector(0f, 0f, AiK.SpyCrouchHeight))) sees++;
            }

            return sees == 0 ? null : 150f * (_unsearched.Count - sees);
        });
        World.ChargeWork(tested * AiK.TraceWork);
        return found;
    }
}
