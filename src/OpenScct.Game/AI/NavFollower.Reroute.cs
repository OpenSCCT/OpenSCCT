using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Planning a new route while walking the old one, and the record of earlier failures.</summary>
public sealed partial class NavFollower
{
    /// <summary>How many steps ahead on the path to look for danger.</summary>
    private const int DangerSteps = 40;

    /// <summary>A goal this far from where the failures began counts as a new goal (uu).</summary>
    private const float SameGoalReach = 300f;

    /// <summary>A walker this far from its last new plan has made progress (uu).</summary>
    private const float ForgiveReach = 300f;

    /// <summary>A steered walker that stays within <see cref="StandReach"/> uu this long is stuck (s).</summary>
    private const float StandSeconds = 3f, StandReach = 40f;

    /// <summary>Most new plans in a row, and in total for one goal, before giving up.</summary>
    private const int MostReplans = 6, MostReplansInAll = 20;

    private bool _keepsPath;
    private bool _goalMoved;
    private readonly List<float> _stepDanger = new();
    private FVector _troubleAt;
    private int _replansInAll;
    private FVector _goalOrigin;
    private FVector _stand;
    private float _standAt = -1f;
    private SBase.SBasePawn? _dropOver;

    /// <summary>True while a search runs, with or without a path to walk meanwhile (<see cref="Planning"/>).</summary>
    public bool Searching => _pending is not null;

    /// <summary>True when the goal has not moved far, so the old path still helps.</summary>
    public bool CanKeepPath(FVector floor) => _hasGoal && !Failed && !Arrived && !_partial && _phase == TPhase.None && !Planning && !WantsPlan &&
        _next < _path.Count && Horizontal(_goal - floor) < 2f * SameGoalReach && MathF.Abs(_goal.Z - floor.Z) < 120f;

    /// <summary>Starts a new search for the same goal while the old path is walked. False if it cannot.</summary>
    public bool BeginReroute(Pawn pawn, NavGraph.PathSearch search, Func<int, float>? penalty)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        ArgumentNullException.ThrowIfNull(search);
        if (!CanKeepPath(_goal)) return false;
        _penalty = penalty;
        _goalMoved = false;
        if (PlanBegin(pawn, search, keepPath: true)) return true;
        Failed = false;
        return false;
    }

    /// <summary>Extra cost of the next steps since planning (uu): danger, a fan or a closed door.</summary>
    public float NewDanger(Func<int, float>? penalty)
    {
        _world.RefreshWayCosts(_spy);
        float more = 0f;
        int last = Math.Min(Math.Min(_path.Count, _stepDanger.Count), _next + DangerSteps);
        for (int k = _next; k < last; k++)
        {
            int n = _path[k].Node;
            more += MathF.Max(0f, _world.WayCost(_spy, n) + (penalty?.Invoke(n) ?? 0f) - _stepDanger[k]);
        }

        return more;
    }

    private Func<int, float>? Weighed(Func<int, float>? penalty)
    {
        if (!_world.RefreshWayCosts(_spy)) return penalty;
        AiWorld world = _world;
        bool spy = _spy;
        return penalty is null ? n => world.WayCost(spy, n) : n => penalty(n) + world.WayCost(spy, n);
    }

    /// <summary>True when the new path replaces the old one.</summary>
    private bool TakesOver(Pawn pawn, NavGraph.PathSearch search)
    {
        bool late = _phase != TPhase.None || _pendingFrom < 0 || Horizontal(Graph.Node(_pendingFrom).Floor - pawn.Location) > ForgiveReach;
        if (!late && (search.Found || _goalMoved)) return true;
        if (_goalMoved && _phase == TPhase.None) PlanAgain(pawn);
        return false;
    }

    /// <summary>Skips the steps the walker passed while the search ran.</summary>
    private void SkipPassed(Pawn pawn)
    {
        FVector feet = Feet(pawn);
        for (int k = 0; k < 6 && _next < _path.Count - 1; k++)
        {
            NavStep a = _path[_next], b = _path[_next + 1];
            if (a.Link >= 0 || b.Link >= 0 || a.Kind != NavEdgeKind.Walk || b.Kind != NavEdgeKind.Walk || !Clear(feet, b.Point, pawn.bIsCrouched)) return;
            _next++;
        }
    }

    /// <summary>Walking cost to each node, without some edges. Uses the shared storage.</summary>
    internal float[] CostsAround(Pawn pawn, float maxCost, IReadOnlySet<int>? without = null)
    {
        float[] costs = _world.SweepRoom(_spy);
        Graph.CostsFrom(Graph.NearestNode(pawn.Location, pawn.CollisionHeight), costs, maxCost, BlockedLinks(), With(BlockedEdges(), without));
        return costs;
    }

    // ---- troubles --------------------------------------------------------------------------------------------

    /// <summary>Counts one more plan for this goal. True when there have been too many.</summary>
    private bool TriedEnough(Pawn pawn)
    {
        _troubleAt = pawn.Location;
        return ++_replans > MostReplans | ++_replansInAll > MostReplansInAll;
    }

    /// <summary>Clears earlier failures once the walker has made progress.</summary>
    private void Forgive(FVector at)
    {
        if (_replans > 0 && Horizontal(at - _troubleAt) > ForgiveReach) _replans = 0;
    }

    /// <summary>Sets the goal. Keeps failures for a goal near the last one, as a chased target moves.</summary>
    private void RememberGoal(FVector goal)
    {
        bool other = !_hasGoalBefore || Horizontal(_goalOrigin - goal) > SameGoalReach || MathF.Abs(_goalOrigin.Z - goal.Z) > 120f;
        if (other)
        {
            _avoid.Clear();
            _interrupted.Clear();
            _goalOrigin = goal;
        }

        _dropOver = null;

        if (other || Failed || Arrived || !_hasGoal)
        {
            _replans = 0;
            _replansInAll = 0;
            _standAt = -1f;
        }

        _hasGoalBefore = true;
    }

    private void Avoid(int node, float seconds) => _avoid[node] = MathF.Max(_avoid.GetValueOrDefault(node), _world.Now + seconds);

    /// <summary>Leaves the next place on the path out of this bot's plans for a while.</summary>
    internal void AvoidAhead()
    {
        if (_next >= _path.Count) return;
        Avoid(_path[_next].Node, AiK.BlockedEdgeSeconds);
        Graph.NodesNear(_path[_next].Point, AiK.StuckAvoidRadius, _avoidScratch);
        foreach (int near in _avoidScratch) Avoid(near, AiK.BlockedEdgeSeconds);
    }

    private bool Avoided(int node) => _avoid.TryGetValue(node, out float until) && _world.Now < until;

    /// <summary>How long a walker stays low after hitting a beam (s), and how far ahead it checks (uu).</summary>
    private const float DuckSeconds = 1f, DuckReach = 24f;

    private float _duckUntil = -100f;

    /// <summary>Crouches when something at head height stops the walk, as a low beam over stairs does.</summary>
    private bool Ducks(SBasePawn pawn, FVector target, float now)
    {
        if (now < _duckUntil && now > _duckUntil - 2f * DuckSeconds) return true;
        if (pawn.bIsCrouched || pawn.Physics != EPhysics.PHYS_Walking || pawn.Velocity.SizeSquared2D() > 30f * 30f) return false;
        FVector feet = Feet(pawn), way = target - feet;
        way.Z = 0f;
        if (way.SizeSquared2D() < 1f || !HeadBlocked(feet, way.SafeNormal() * DuckReach)) return false;
        _duckUntil = now + DuckSeconds;
        return true;
    }

    /// <summary>True when <paramref name="step"/> stops a standing body and not a crouched one.</summary>
    private bool HeadBlocked(FVector feet, FVector step)
    {
        NavProfile p = Graph.Profile;
        return Hits(p.StandingHeight) && !Hits(p.CrouchHeight);

        bool Hits(float height)
        {
            // Both can step up, so test from there.
            var body = new FVector(p.Radius, p.Radius, height - p.StepUp * 0.5f);
            FVector from = feet + new FVector(0f, 0f, height + p.StepUp * 0.5f);
            return _world.Collision.LineCheck(out _, NavBuilder.CollisionProbe, from + step, from, body, WorldFlags);
        }
    }

    /// <summary>Resets the stuck clock.</summary>
    private void ResetClock()
    {
        _progressAt = -1f;
        _standAt = -1f;
        _haltSince = -1f;
    }

    /// <summary>A running spy that does not move this long is blocked (s). Longer than a stance change.</summary>
    private const float HaltSeconds = 0.7f, HaltSpeed = 20f;

    /// <summary>A side-step around a teammate without progress for this long changes side (s).</summary>
    private const float SidestepHaltSeconds = 0.35f;

    /// <summary>Height of another floor (uu), and the shortest time between two plans for it (s).</summary>
    private const float OtherFloor = 90f, OtherFloorSeconds = 1f;

    private static readonly Name NameWalking = new("s_PlayerWalking");
    private float _haltSince = -1f, _otherFloorAt = -100f;

    /// <summary>True when the keys move the pawn: not knocked down, hit, grabbed or in a menu.</summary>
    internal static bool OnHisFeet(Pawn pawn) => pawn.Physics == EPhysics.PHYS_Walking &&
        pawn is SBasePawn { bLyingOnGround: false, Controller: SPlayerController pc } && pc.IsInState(NameWalking);

    private bool Halted(Pawn pawn, float now, bool paused)
    {
        bool pushes = _spy && !paused && pawn.Velocity.SizeSquared2D() < HaltSpeed * HaltSpeed && OnHisFeet(pawn) &&
            pawn.Controller is SPlayerController pc && (pc.BT_Up != 0 || pc.BT_Down != 0 || pc.BT_Left != 0 || pc.BT_Right != 0);
        if (!pushes || now < _haltSince) _haltSince = -1f;
        else if (_haltSince < 0f) _haltSince = now;
        return pushes && now - _haltSince > HaltSeconds;
    }

    /// <summary>True when a spy is on another floor than the next step, after a slip, a hit or a short drop.</summary>
    private bool OffTheFloor(Pawn pawn, float now)
    {
        if (!_spy || _phase != TPhase.None || _next >= _path.Count || !OnHisFeet(pawn) ||
            now >= _otherFloorAt && now - _otherFloorAt < OtherFloorSeconds) return false;
        float feet = Feet(pawn).Z;
        NavStep step = _path[_next];
        bool walks = step.Link < 0 && step.Kind is NavEdgeKind.Walk or NavEdgeKind.Crouch;
        if (!walks && _next == 0 || MathF.Abs(step.Point.Z - feet) < OtherFloor ||
            !walks && MathF.Abs(_path[_next - 1].Point.Z - feet) < OtherFloor) return false;
        _otherFloorAt = now;
        Trace?.Invoke($"off the way at {pawn.Location}: plans again from this floor");
        return true;
    }

    /// <summary>True when a steered walker has stood in one place longer than any normal stop.</summary>
    private bool Stands(FVector at, float now, bool paused)
    {
        if (_standAt < 0f || paused || Horizontal(at - _stand) > StandReach || MathF.Abs(at.Z - _stand.Z) > 60f)
        {
            _stand = at;
            _standAt = now;
        }

        return now - _standAt > StandSeconds;
    }
}
