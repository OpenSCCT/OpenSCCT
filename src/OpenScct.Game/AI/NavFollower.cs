using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Conveyors;

namespace OpenScct.Game.AI;

/// <summary>What the follower wants this tick: yaw, keys and stance.</summary>
public struct NavCommand
{
    /// <summary>The yaw (65536 a turn) the view should turn to, or null to leave it.</summary>
    public int? Yaw;

    /// <summary>Largest yaw error (65536 a turn) at which the movement keys still apply.</summary>
    public int Tolerance;

    public AiInput Keys;

    /// <summary>The stance wanted (true crouched), or null for the caller's choice.</summary>
    public bool? Crouched;

    /// <summary>True during a traversal move. The brain should not take over the input.</summary>
    public bool Busy;
}

/// <summary>
/// Walks a pawn along a <see cref="NavGraph"/> path with a player's keys, traversal links as in
/// docs/spikes/R4-traversal.md. Plans around failed links and places where it got stuck (docs/AI.md, "Navigation").
/// </summary>
public sealed partial class NavFollower
{
    private const ETraceFlags WorldFlags = ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry |
        ETraceFlags.TRACE_Volumes | ETraceFlags.TRACE_Others;

    /// <summary>What can block a way at run time: the world and movers (doors).</summary>
    private const ETraceFlags BarrierFlags = WorldFlags | ETraceFlags.TRACE_Movers;

    private readonly AiWorld _world;
    private readonly bool _spy;
    private readonly List<NavStep> _path = new();
    private readonly List<int> _goalNodes = new();
    private readonly Dictionary<int, float> _avoid = new();
    private bool _hasGoalBefore;
    private int _next;
    private FVector _goal;
    private bool _hasGoal;
    private bool _partial;
    private float _stealth;
    private Func<int, float>? _penalty;
    private float _progressAt = -1f;
    private float _steeredAt = -100f;
    private int _ladderWay;
    private float _ladderHeldAt = -1f;
    private float _ladderHeldZ;
    private int _ladderTurns;
    private float _pipeDescentAt = -1f;
    private float _pipeDescentZ;
    private int _calmHealth = int.MaxValue;
    private readonly Dictionary<int, int> _interrupted = new();
    private readonly List<int> _avoidScratch = new();
    private readonly Dictionary<int, float> _deferredLinks = new();
    private float _bestRemaining;
    private int _replans;

    private enum TPhase : byte
    {
        None,
        Approach,
        Face,
        Press,
        Settle,
        RunUp,
        Air,
        Hang,
        Climb,
        Ride,
        Bar,
    }

    private TPhase _phase;
    private float _phaseAt;
    private int _tries;
    private float _slowSince = -1f;

    public NavFollower(AiWorld world, bool spy)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _spy = spy;
    }

    public NavGraph Graph => _world.NavFor(_spy);

    public bool HasGoal => _hasGoal;

    public bool Arrived { get; private set; }

    /// <summary>True when the goal could not be reached: no path, or still stuck after new plans.</summary>
    public bool Failed { get; private set; }

    public FVector Goal => _goal;

    public IReadOnlyList<NavStep> Path => _path;

    public int NextIndex => _next;

    /// <summary>Traversal links completed and failed (diagnostics).</summary>
    public int LinksDone { get; private set; }

    public int LinksFailed { get; private set; }

    public int Plans { get; private set; }

    /// <summary>Receives failures (a failed link, a stuck walk) for the bot's event log.</summary>
    public Action<string>? Trace { get; set; }

    /// <summary>True when a traversal is unsafe to start now. Only this follower avoids it, and only briefly.</summary>
    internal Func<NavLink, float, bool>? DeferLink { get; set; }

    /// <summary>The traversal link in progress, or -1.</summary>
    public int ActiveLink => _phase != TPhase.None && _next < _path.Count ? _path[_next].Link : -1;

    /// <summary>True while the pawn grabs, climbs or crosses a fence, including the root-motion transition.</summary>
    public static bool OnFence(Pawn pawn) => pawn.Physics == EPhysics.PHYS_OnVerticalPlane ||
        InState(pawn, "GrabFence") || InState(pawn, "OnTopFence") || InState(pawn, "BackFromTopFence");

    /// <summary>The kind of the step being walked.</summary>
    public NavEdgeKind? CurrentKind => _next < _path.Count ? _path[_next].Kind : null;

    /// <summary>Horizontal length of the path still to go.</summary>
    public float Remaining(FVector at)
    {
        if (_next >= _path.Count)
        {
            return Horizontal(_goal - at);
        }

        float length = Horizontal(_path[_next].Point - at);
        for (int k = _next + 1; k < _path.Count; k++)
        {
            length += Horizontal(_path[k].Point - _path[k - 1].Point);
        }

        return length;
    }

    /// <summary>Plans from the pawn to <paramref name="goalFloor"/>. False when it cannot be reached.</summary>
    public bool SetGoal(Pawn pawn, FVector goalFloor, float stealth = 0f, Func<int, float>? penalty = null)
    {
        _deferPlans = false;
        return TakeGoal(pawn, goalFloor, stealth, penalty) || Plan(pawn);
    }

    /// <summary>
    /// <see cref="SetGoal"/> spread over ticks with <see cref="ContinuePlan"/>. False when the goal has no node. With
    /// <paramref name="keepPath"/> the old path is walked meanwhile.
    /// </summary>
    public bool BeginGoal(Pawn pawn, FVector goalFloor, NavGraph.PathSearch search, float stealth = 0f, Func<int, float>? penalty = null,
        bool keepPath = false)
    {
        ArgumentNullException.ThrowIfNull(search);
        _deferPlans = true;
        _goalMoved = true;
        return TakeGoal(pawn, goalFloor, stealth, penalty) || PlanBegin(pawn, search, keepPath);
    }

    /// <summary>True when a goal set with <see cref="BeginGoal"/> needs a new plan from the owner.</summary>
    public bool WantsPlan { get; private set; }

    /// <summary>Starts the search that <see cref="WantsPlan"/> asks for.</summary>
    public bool BeginReplan(Pawn pawn, NavGraph.PathSearch search)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        ArgumentNullException.ThrowIfNull(search);
        return PlanBegin(pawn, search);
    }

    private bool _deferPlans;

    /// <summary>
    /// Plans again from the pawn's place. A goal from <see cref="SetGoal"/> is searched now. One from
    /// <see cref="BeginGoal"/> drops its path and asks the owner (<see cref="WantsPlan"/>).
    /// </summary>
    private bool PlanAgain(Pawn pawn)
    {
        if (!_deferPlans)
        {
            return Plan(pawn);
        }

        _pending = null;
        _path.Clear();
        _next = 0;
        _phase = TPhase.None;
        _progressAt = -1f;
        _partial = false;
        WantsPlan = true;
        return true;
    }

    /// <summary>True while a search from <see cref="BeginGoal"/> runs and there is no path to follow yet.</summary>
    public bool Planning => _pending is not null && !_keepsPath;

    /// <summary>Expands some nodes of the current search. True when it is over.</summary>
    public bool ContinuePlan(Pawn pawn, int maxExpansions)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        if (_pending is not { } search)
        {
            return true;
        }

        if (!Graph.StepPath(search, maxExpansions))
        {
            return false;
        }

        _pending = null;
        if (!_keepsPath)
        {
            PlanEnd(pawn, search);
        }
        else if (TakesOver(pawn, search) && PlanEnd(pawn, search))
        {
            // Restart the progress count. Compared with the end of the old path, a longer new one would look like no
            // progress.
            _progressAt = -1f;
            SkipPassed(pawn);
        }

        _keepsPath = false;
        return true;
    }

    /// <summary>Drops the current search. The goal stays, without a plan.</summary>
    public void CancelPlan() => _pending = null;

    private NavGraph.PathSearch? _pending;
    private int _pendingFrom;
    private int _pendingTo;

    /// <summary>Sets the goal. True when no plan is needed yet, because the pawn is on a ladder or a fence.</summary>
    private bool TakeGoal(Pawn pawn, FVector goalFloor, float stealth, Func<int, float>? penalty)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        _pending = null;
        WantsPlan = false;
        RememberGoal(goalFloor);
        _goal = goalFloor;
        _hasGoal = true;
        _stealth = stealth;
        _penalty = penalty;
        Arrived = false;
        Failed = false;
        if (pawn.Physics is EPhysics.PHYS_OnLadder or EPhysics.PHYS_OnPipe || OnFence(pawn))
        {
            // A pawn can grab a ladder or fence by itself or lose its path there. It has no floor node partway up, so
            // finish the climb before planning.
            _path.Clear();
            _next = 0;
            _phase = TPhase.None;
            return true;
        }

        return false;
    }

    private void Fail([System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        Failed = true;
        Trace?.Invoke($"no way on to {_goal} (line {line})");
    }

    public void Clear()
    {
        _pending = null;
        WantsPlan = false;
        _hasGoal = false;
        _path.Clear();
        _next = 0;
        _phase = TPhase.None;
        Arrived = false;
        Failed = false;
    }

    private FVector _shunned;
    private float _shunUntil = -100f;

    /// <summary>Makes plans avoid <paramref name="at"/> for a while, for an obstacle the graph lacks.</summary>
    public void Shun(FVector at, float until)
    {
        _shunned = at;
        _shunUntil = until;
    }

    /// <summary>Plans to the goal with the whole search in this call.</summary>
    private bool Plan(Pawn pawn)
    {
        NavGraph.PathSearch search = Graph.SharedSearch;
        if (!PlanBegin(pawn, search))
        {
            return false;
        }

        _pending = null;
        Graph.StepPath(search, int.MaxValue);
        return PlanEnd(pawn, search);
    }

    private bool PlanBegin(Pawn pawn, NavGraph.PathSearch search, bool keepPath = false)
    {
        _pending = null;
        WantsPlan = false;
        _keepsPath = keepPath;
        if (!keepPath)
        {
            _path.Clear();
            _next = 0;
            _phase = TPhase.None;
            _progressAt = -1f;
            _partial = false;
        }

        NavGraph g = Graph;
        int from = g.NearestNode(pawn.Location, pawn.CollisionHeight);
        int to = GoalNode();
        if (to < 0)
        {
            Fail();
            return false;
        }
        Func<int, float>? penalty = Weighed(_penalty);
        if (_avoid.Count > 0)
        {
            Func<int, float>? inner = penalty;
            penalty = n => (Avoided(n) ? 5000f : 0f) + (inner?.Invoke(n) ?? 0f);
        }

        if (_world.Now < _shunUntil)
        {
            Func<int, float>? inner = penalty;
            FVector shunned = _shunned;
            penalty = n => (Horizontal(g.Node(n).Floor - shunned) < AiK.ShunRadius && MathF.Abs(g.Node(n).Floor.Z - shunned.Z) < 200f ? 5000f : 0f) +
                (inner?.Invoke(n) ?? 0f);
        }

        if (!g.BeginPath(search, from, to, _stealth, penalty, BlockedLinks(), float.MaxValue, BlockedEdges(), allowPartial: true,
                BeltCost(g)))
        {
            Fail();
            return false;
        }

        _pending = search;
        _pendingFrom = from;
        _pendingTo = to;
        return true;
    }

    /// <summary>True when the walker breaks boards and doors on its way (<see cref="NavOpening"/>).</summary>
    public bool BreaksBoards { get; set; }

    /// <summary>True when <see cref="LiftAi"/> rides lifts for this walker.</summary>
    public bool RidesLifts { get; set; }

    /// <summary>Continues the walk after something else brought the walker across <paramref name="link"/>.</summary>
    internal void LinkPassed(Pawn pawn, int link)
    {
        Resume();
        for (int k = _next; k < _path.Count && k <= _next + 1; k++)
        {
            if (link < 0 || _path[k].Link != link) continue;
            _next = k + 1;
            LinksDone++;
            return;
        }

        if (_hasGoal) PlanAgain(pawn);
    }

    private IReadOnlySet<int> BlockedEdges()
    {
        IReadOnlySet<int> shut = With(_world.BadEdges(_spy), BreaksBoards ? null : _world.BoardedEdges(_spy));
        if (_openWays.Count == 0) return shut;
        var left = new HashSet<int>(shut);
        left.ExceptWith(_openWays);
        return left;
    }

    private readonly HashSet<int> _openWays = new();

    /// <summary>When each of those ways was last open.</summary>
    private readonly Dictionary<int, float> _waySeen = new();

    /// <summary>How long a way must be gone before it counts as new again (s).</summary>
    private const float WayNewsSeconds = 20f;

    /// <summary>True when no whole way was known and the path only leads near the goal.</summary>
    public bool Partial => _partial;

    /// <summary>True when a way has opened that the route did not count on.</summary>
    public bool NewWay { get; internal set; }

    /// <summary>Sets the open doors that this walker can reach in time but cannot open.</summary>
    internal void TakeOpen(IReadOnlyList<int> ways)
    {
        float now = _world.Now;
        foreach (int way in ways)
        {
            NewWay |= !_waySeen.TryGetValue(way, out float seen) || now - seen > WayNewsSeconds || now < seen;
            _waySeen[way] = now;
        }

        if (_openWays.SetEquals(ways)) return;
        _openWays.Clear();
        _openWays.UnionWith(ways);
        NewWay &= _openWays.Count > 0;
    }

    private static IReadOnlySet<int> With(IReadOnlySet<int> set, IReadOnlySet<int>? more)
    {
        if (more is null || more.Count == 0) return set;
        if (set.Count == 0) return more;
        var both = new HashSet<int>(set);
        both.UnionWith(more);
        return both;
    }

    private IReadOnlySet<int> BlockedLinks()
    {
        IReadOnlySet<int> world = With(With(_world.BadLinks(_spy), BreaksBoards ? null : _world.BoardedLinks(_spy)), RidesLifts ? null : _world.LiftLinks(_spy));
        if (_deferredLinks.Count == 0) return world;

        float now = _world.Now;
        var blocked = new HashSet<int>(world);
        foreach ((int link, float until) in _deferredLinks)
        {
            if (now < until) blocked.Add(link);
            else _deferredLinks.Remove(link);
        }
        return blocked;
    }

    private bool PlanEnd(Pawn pawn, NavGraph.PathSearch search)
    {
        NavGraph g = Graph;
        int from = _pendingFrom;
        int to = _pendingTo;
        _next = 0;
        _phase = TPhase.None;
        if (!g.EndPath(search, _path))
        {
            Fail();
            return false;
        }

        Plans++;
        SBasePawn? over = _dropOver;
        _dropOver = null;
        if (over is not null && _path.Exists(s => s.Kind == NavEdgeKind.Drop && NearMate(s.Point, over)))
        {
            // The only way down is still the one above the teammate.
            Fail();
            return false;
        }

        _partial = _path.Count > 0 && _path[^1].Node != to;

        // Walk to the start node first when the pawn cannot go straight to the first waypoint.
        FVector feet = Feet(pawn);
        if (from >= 0 && (_path.Count == 0 || !Clear(feet, _path[0].Point, pawn.bIsCrouched)))
        {
            _path.Insert(0, new NavStep(from, g.Node(from).Standing ? NavEdgeKind.Walk : NavEdgeKind.Crouch, -1, g.Node(from).Floor));
        }

        if (!_partial)
        {
            NavEdgeKind finalKind = Clear(g.Node(to).Floor, _goal, crouched: false) ? NavEdgeKind.Walk : NavEdgeKind.Crouch;
            _path.Add(new NavStep(to, finalKind, -1, _goal));
        }

        _stepDanger.Clear();
        foreach (NavStep step in _path) _stepDanger.Add(search.PenaltyAt(step.Node));
        return true;
    }

    /// <summary>How conveyors change walking costs, or null on a level without any.</summary>
    private Func<int, int, float>? BeltCost(NavGraph g)
    {
        if (_world.Level.GetService<ConveyorField>() is not { } field)
        {
            return null;
        }

        return (n, m) => NavConveyors.Factor(field, g.Node(n).Floor, g.Node(m).Floor, AiK.RunSpeed);
    }

    // The goal must connect to its last waypoint without crossing a wall. The nearest node can be outside a container,
    // behind a terminal or on another floor.
    private int GoalNode()
    {
        NavGraph graph = Graph;
        graph.NodesNear(_goal, graph.Profile.Spacing * 5f, _goalNodes);
        int best = -1;
        float bestDistance = float.MaxValue;
        foreach (int node in _goalNodes)
        {
            FVector floor = graph.Node(node).Floor;
            float distance = (floor - _goal).SizeSquared();
            if (distance >= bestDistance || !Clear(floor, _goal, crouched: true)) continue;
            best = node;
            bestDistance = distance;
        }
        return best;
    }

    /// <summary>The keys for this tick. <paramref name="viewYaw"/> is the controller's present yaw.</summary>
    public NavCommand Steer(SBasePawn pawn, float now, int viewYaw, bool sneak)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        if (Crawls(pawn, now, out NavCommand crawling))
        {
            return crawling;
        }

        var cmd = new NavCommand { Tolerance = 9000 };
        if (_phase == TPhase.None && OnFence(pawn))
        {
            // After a goal change or an automatic grab there may be no path while the pawn is above every floor node.
            // Climb toward the goal. After crossing the top the pawn faces back, so climb down.
            FVector forward = pawn.Rotation.Vector();
            FVector toward = _goal - pawn.Location;
            bool across = (toward.X * forward.X + toward.Y * forward.Y < 0f) != HeldOnFence(pawn.Location, now);
            cmd.Keys.BT_Up = (byte)(across ? 0 : 1);
            cmd.Keys.BT_Down = (byte)(across ? 1 : 0);
            cmd.Keys.FastSpeed = true;
            cmd.Crouched = false;
            cmd.Busy = true;
            cmd.Tolerance = 65536;
            return cmd;
        }
        FVector at = pawn.Location;
        FVector feet = Feet(pawn);
        if (_phase == TPhase.None && pawn.Physics == EPhysics.PHYS_OnPipe && !AdoptVerticalLink(at, now, pipe: true))
        {
            // No planned exit from this pole: slide down to a floor node. When a lip stops the slide, let go with the
            // crouch key.
            if (_pipeDescentAt < 0f || at.Z < _pipeDescentZ - 8f)
            {
                _pipeDescentAt = now;
                _pipeDescentZ = at.Z;
            }
            cmd.Keys.BT_Down = 1;
            if (now - _pipeDescentAt > 0.8f)
            {
                cmd.Keys.bCrouch = 1;
                _pipeDescentAt = now;
            }
            cmd.Tolerance = 65536;
            cmd.Busy = true;
            return cmd;
        }
        _pipeDescentAt = -1f;
        if (_phase == TPhase.None && pawn.Physics == EPhysics.PHYS_OnLadder && !AdoptVerticalLink(at, now, pipe: false))
        {
            // On a ladder without a link to follow, choose one direction and keep it. Choosing every tick would turn
            // the pawn around near the top forever.
            if (_ladderWay == 0)
            {
                _ladderWay = _hasGoal && !Failed && _goal.Z > feet.Z + 80f ? 1 : -1;
            }

            // Blocked at the same rung: try the other way, then let go.
            if (_ladderHeldAt < 0f || now < _ladderHeldAt || MathF.Abs(at.Z - _ladderHeldZ) > 24f)
            {
                _ladderHeldAt = now;
                _ladderHeldZ = at.Z;
            }
            else if (now - _ladderHeldAt > 2f)
            {
                _ladderHeldAt = now;
                if (++_ladderTurns >= 2)
                {
                    _ladderTurns = 0;
                    cmd.Tolerance = 65536;
                    cmd.Keys.bCrouch = 1;
                    return cmd;
                }

                _ladderWay = -_ladderWay;
            }

            cmd.Crouched = null;
            cmd.Tolerance = 65536;
            cmd.Keys.FastSpeed = true;
            if (_ladderWay > 0)
            {
                cmd.Keys.BT_Up = 1;
            }
            else
            {
                cmd.Keys.BT_Down = 1;
            }

            return cmd;
        }

        if (_phase == TPhase.None && pawn.Physics == EPhysics.PHYS_Ledge)
        {
            return Hanging(pawn, now);
        }
        _hangSince = -1f;
        if (LeaveBar(pawn, now, out NavCommand off))
        {
            return off;
        }

        if (!_hasGoal || Failed)
        {
            return cmd;
        }

        // The pawn caught a zip line that is not on the route. Plan again where it ends.
        if (_phase == TPhase.None && pawn.Physics == EPhysics.PHYS_Linear)
        {
            _offRoute = true;
            ResetClock();
            return cmd;
        }

        if (_offRoute && pawn.Physics == EPhysics.PHYS_Walking)
        {
            _offRoute = false;
            if (_phase == TPhase.None && (!PlanAgain(pawn) || WantsPlan)) return cmd;
        }

        if (_phase == TPhase.None)
        {
            _calmHealth = pawn.Health;
        }

        // A partial route brings the bot closer, but never across the missing connection. Report failure at its end so
        // the brain can choose something else.
        if (_partial && _path.Count > 0 && Horizontal(_path[^1].Point - at) < 20f && MathF.Abs(_path[^1].Point.Z - feet.Z) < 80f)
        {
            Fail();
            return cmd;
        }
        if (pawn.Physics != EPhysics.PHYS_OnLadder)
        {
            _ladderWay = 0;
            _ladderHeldAt = -1f;
            _ladderTurns = 0;
        }

        if (_phase == TPhase.None && Horizontal(_goal - at) < 20f && MathF.Abs(_goal.Z - feet.Z) < 80f)
        {
            Arrived = true;
            return cmd;
        }

        Arrived = false;
        if (now < _giveWayUntil && _phase == TPhase.None)
        {
            return StepBack(pawn);
        }

        if (now < _wiggleUntil)
        {
            return Wiggle(pawn, now);
        }

        // At the end of the old path before the new one is ready.
        if (_keepsPath && _pending is not null && _next >= _path.Count)
        {
            return cmd;
        }

        // Out of path short of the goal: plan again.
        if (_next >= _path.Count && (!PlanAgain(pawn) || WantsPlan))
        {
            return cmd;
        }

        // Fell to another floor. Walking on would only end at a wall below the next step.
        if (OffTheFloor(pawn, now) && (!PlanAgain(pawn) || WantsPlan))
        {
            return cmd;
        }

        // Stuck handling may have asked for a plan. Wait until the owner has made it.
        if (!CheckProgress(pawn, now) || WantsPlan)
        {
            return cmd;
        }

        NavStep step = _path[_next];
        if (step.Link >= 0)
        {
            return Traverse(pawn, now, viewYaw, step);
        }

        // Pass a waypoint on arrival, or early when the next one is in a clear straight line and not a link.
        while (_next < _path.Count - 1)
        {
            NavStep cur = _path[_next];
            float d = Horizontal(cur.Point - at);
            bool landed = cur.Kind != NavEdgeKind.Drop || (pawn.Physics == EPhysics.PHYS_Walking && MathF.Abs(cur.Point.Z - feet.Z) < 60f);
            NavStep after = _path[_next + 1];
            if (landed && (d < 14f || (d < 40f && after.Link < 0 && after.Kind != NavEdgeKind.Drop && Clear(feet, after.Point, pawn.bIsCrouched))))
            {
                _next++;
                if (after.Link >= 0)
                {
                    return Traverse(pawn, now, viewYaw, after);
                }

                continue;
            }

            break;
        }

        step = _path[_next];
        FVector target = step.Point;
        int yaw = YawTo(at, target);
        // On a running belt aim so that the walk and the belt together head for the waypoint.
        var way = new FVector(target.X - at.X, target.Y - at.Y, 0f);
        if (pawn.Physics == EPhysics.PHYS_Walking && way.SizeSquared2D() > 1f && _world.Level.GetService<ConveyorField>() is { } belts &&
            belts.FindCarrier(feet, pawn.CollisionRadius, ConveyorCargo.Pawns, out FVector belt) is not null)
        {
            yaw = YawTo(at, at + NavConveyors.Heading(way.SafeNormal(), belt, AiK.RunSpeed));
        }

        cmd.Yaw = yaw;
        cmd.Tolerance = 9000;
        cmd.Keys.BT_Up = 1;
        cmd.Keys.FastSpeed = true;
        bool crawl = step.Kind == NavEdgeKind.Crouch || (_next + 1 < _path.Count && _path[_next + 1].Kind == NavEdgeKind.Crouch &&
            Horizontal(target - at) < 80f);
        crawl = crawl || step.Kind == NavEdgeKind.Walk && Ducks(pawn, target, now);
        cmd.Crouched = crawl ? true : (sneak && _spy ? true : (bool?)null);
        if (!_spy && !crawl)
        {
            cmd.Crouched = false;
        }

        // Stand and walk off a ledge. Crouching would turn into a back grab, and running would land far past the spot.
        // Let go of the keys while falling.
        bool dropNext = _next + 1 < _path.Count && _path[_next + 1].Kind == NavEdgeKind.Drop && Horizontal(target - at) < 96f;
        if (!crawl && (step.Kind == NavEdgeKind.Drop || dropNext))
        {
            cmd.Crouched = false;
            cmd.Keys.FastSpeed = false;
            if (pawn.Physics == EPhysics.PHYS_Falling)
            {
                cmd.Keys = default;
                cmd.Yaw = null;
                return cmd;
            }

            // Wait for a teammate under the landing spot to move. Falling on a pawn is a drop attack.
            NavStep drop = step.Kind == NavEdgeKind.Drop ? step : _path[_next + 1];
            // A teammate hanging from the edge or just under it is in the way too.
            if (TeammateBelow(pawn, drop.Point, out SBasePawn? below) || TeammateBelow(pawn, at, out below))
            {
                if (_yieldSince < 0f)
                {
                    _yieldSince = now;
                }

                if (now - _yieldSince < AiK.DropYieldSeconds)
                {
                    cmd.Keys.BT_Up = 0;
                    ResetClock();
                    return cmd;
                }

                // The teammate stays there: find another way down, or else give the goal up.
                _yieldSince = -1f;
                foreach (float up in YieldHeights)
                {
                    Graph.NodesNear(below!.Location + new FVector(0f, 0f, up), AiK.DropYieldRadius, _avoidScratch);
                    foreach (int n in _avoidScratch)
                    {
                        if (NearMate(Graph.Node(n).Floor, below))
                        {
                            Avoid(n, YieldAvoidSeconds);
                        }
                    }
                }

                _dropOver = below;
                if (TriedEnough(pawn) || !PlanAgain(pawn))
                {
                    Fail();
                }

                return new NavCommand { Tolerance = 9000 };
            }
        }

        _yieldSince = -1f;

        // Step around a pawn in the way, on the side away from its centre. Pushing on would lead to a stuck jump, which
        // lands on its head as a drop attack.
        if (_phase == TPhase.None && PawnInTheWay(pawn, target, AiK.PawnAheadGap, out SBasePawn? blocker, out float side))
        {
            // Skip a waypoint the pawn is standing on.
            bool skipped = false;
            while (_next < _path.Count - 1 && _path[_next + 1].Link < 0 && _path[_next + 1].Kind != NavEdgeKind.Drop &&
                   Horizontal(blocker!.Location - target) < pawn.CollisionRadius + blocker.CollisionRadius + AiK.PawnPassMargin)
            {
                _next++;
                target = _path[_next].Point;
                skipped = true;
            }

            if (skipped)
            {
                cmd.Yaw = YawTo(at, target);
                if (!PawnInTheWay(pawn, target, AiK.PawnAheadGap, out blocker, out side))
                {
                    _sidestepSince = -1f;
                    return cmd;
                }
            }

            // Choose the side once per pawn. It would flip while sliding around.
            if (_sidestepSince < 0f || !ReferenceEquals(_sidestepFrom, blocker))
            {
                _sidestepSince = now;
                _sidestepFrom = blocker;
                _sidestepLeft = side > 0f;
                _sidestepTurned = false;
                _sidestepHalt = -1f;
            }

            // A wall on that side: try the other, then the usual stuck handling.
            if (_spy && pawn.Velocity.SizeSquared2D() < HaltSpeed * HaltSpeed)
            {
                if (_sidestepHalt < 0f) _sidestepHalt = now;
                else if (now - _sidestepHalt > SidestepHaltSeconds)
                {
                    _sidestepHalt = -1f;
                    if (_sidestepTurned) _sidestepSince = now - AiK.PawnSidestepSeconds;
                    _sidestepTurned = true;
                    _sidestepLeft = !_sidestepLeft;
                }
            }
            else _sidestepHalt = -1f;

            if (now - _sidestepSince < AiK.PawnSidestepSeconds)
            {
                if (_sidestepLeft)
                {
                    cmd.Keys.BT_Left = 1;
                }
                else
                {
                    cmd.Keys.BT_Right = 1;
                }

                cmd.Keys.FastSpeed = false;
                ResetClock();
                return cmd;
            }
        }
        else
        {
            _sidestepSince = -1f;
            _sidestepFrom = null;
        }

        return cmd;
    }

    private float _yieldSince = -1f;

    /// <summary>Heights to search around a teammate below, and how long plans avoid them (s).</summary>
    private static readonly float[] YieldHeights = [-200f, 0f, 200f];
    private const float YieldAvoidSeconds = 10f;

    private float _sidestepSince = -1f;
    private SBasePawn? _sidestepFrom;
    private bool _sidestepLeft, _sidestepTurned;
    private float _sidestepHalt = -1f;

    /// <summary>
    /// Finds the nearest living pawn less than <paramref name="gap"/> ahead on the line to <paramref name="target"/>.
    /// <paramref name="side"/> is positive when it is right of the line.
    /// </summary>
    private bool PawnInTheWay(SBasePawn pawn, FVector target, float gap, out SBasePawn? blocker, out float side)
    {
        side = 0f;
        blocker = null;
        float best = float.MaxValue;
        FVector to = target - pawn.Location;
        float len = Horizontal(to);
        if (len < 1f)
        {
            return false;
        }

        float dx = to.X / len;
        float dy = to.Y / len;
        foreach (SBasePawn p in _world.Level.DynamicActors<SBasePawn>())
        {
            if (ReferenceEquals(p, pawn) || p.bDeleteMe || p.Health <= 0 || !p.bCollideActors)
            {
                continue;
            }

            FVector d = p.Location - pawn.Location;
            if (MathF.Abs(d.Z) > pawn.CollisionHeight + p.CollisionHeight)
            {
                continue;
            }

            float along = (d.X * dx) + (d.Y * dy);
            float across = (d.Y * dx) - (d.X * dy);
            float reach = pawn.CollisionRadius + p.CollisionRadius;
            if (along <= 0f || along > len + p.CollisionRadius || MathF.Abs(across) >= reach + AiK.PawnPassMargin ||
                Horizontal(d) - reach > gap || along >= best)
            {
                continue;
            }

            best = along;
            blocker = p;
            side = across;
        }

        return blocker is not null;
    }

    /// <summary>True when a living teammate is near <paramref name="landing"/> and below the walker.</summary>
    private bool TeammateBelow(SBasePawn pawn, FVector landing) => TeammateBelow(pawn, landing, out _);

    private bool TeammateBelow(SBasePawn pawn, FVector landing, out SBasePawn? mate)
    {
        mate = null;
        foreach (SBasePawn p in _world.Level.DynamicActors<SBasePawn>())
        {
            if (ReferenceEquals(p, pawn) || p.bDeleteMe || p.Health <= 0 || (p is SPawnAttaque) != (pawn is SPawnAttaque))
            {
                continue;
            }

            FVector d = p.Location - landing;
            if (Horizontal(d) < AiK.DropYieldRadius && p.Location.Z < pawn.Location.Z - 60f && d.Z < 300f)
            {
                mate = p;
                return true;
            }
        }

        return false;
    }

    /// <summary>True when <paramref name="point"/> is within the drop wait's reach of a teammate.</summary>
    private static bool NearMate(FVector point, SBasePawn mate) =>
        Horizontal(point - mate.Location) < AiK.DropYieldRadius && MathF.Abs(point.Z - mate.Location.Z) < 300f;

    private float _hangSince = -1f;
    private bool _offRoute;
    private float _wiggleUntil = -1f;
    private int _wiggles;

    /// <summary>On an unplanned ledge: climbs when the next waypoint is on top, else lets go.</summary>
    private NavCommand Hanging(SBasePawn pawn, float now)
    {
        var cmd = new NavCommand { Tolerance = 65536, Busy = true };
        if (_hangSince < 0f)
        {
            _hangSince = now;
        }

        float lip = pawn.Location.Z + AiK.LedgeHangDrop;
        FVector target = _next < _path.Count ? _path[_next].Point : _goal;
        bool climb = _hasGoal && !Failed && target.Z > lip - 60f && now - _hangSince < 2.5f ||
            now - _hangSince < 8f && !(CurrentKind == NavEdgeKind.Drop && target.Z < pawn.Location.Z) && !_world.FloorWithin(pawn.Location, Graph.Profile.MaxDrop + pawn.CollisionHeight);
        _offRoute |= climb;
        if (climb)
        {
            cmd.Keys.BT_Up = 1;
            cmd.Keys.FastSpeed = true;
        }
        else
        {
            // Backward lets go (OnLedge.PlayerMove: iMove back sets bCrouchWithRoll, then SA_LEDGEFALL). The crouch key
            // only works where the state reads its latch.
            cmd.Keys.BT_Down = 1;
        }

        ResetClock();
        return cmd;
    }

    /// <summary>Short key presses that free a stuck pawn. No jump next to another pawn.</summary>
    private NavCommand Wiggle(SBasePawn pawn, float now)
    {
        var cmd = new NavCommand { Tolerance = 65536 };
        cmd.Keys.BT_Up = 1;
        cmd.Keys.FastSpeed = true;
        if ((_wiggles & 1) == 0)
        {
            cmd.Keys.BT_Left = 1;
        }
        else
        {
            cmd.Keys.BT_Right = 1;
        }

        if (_wiggleUntil - now > 0.9f && !PawnNear(pawn, AiK.PawnNoJumpGap))
        {
            cmd.Keys.Press(AiCommand.Jump);
        }

        cmd.Crouched = false;
        return cmd;
    }

    /// <summary>True when another living pawn is within <paramref name="gap"/> of this one.</summary>
    private bool PawnNear(SBasePawn pawn, float gap)
    {
        foreach (SBasePawn p in _world.Level.DynamicActors<SBasePawn>())
        {
            if (ReferenceEquals(p, pawn) || p.bDeleteMe || p.Health <= 0 || !p.bCollideActors)
            {
                continue;
            }

            FVector d = p.Location - pawn.Location;
            if (MathF.Abs(d.Z) <= pawn.CollisionHeight + p.CollisionHeight + 40f &&
                Horizontal(d) - pawn.CollisionRadius - p.CollisionRadius < gap)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Starts a one second wiggle when no plan helps.</summary>
    public void StartWiggle(float now)
    {
        _wiggles++;
        _wiggleUntil = now + 1f;
        ResetClock();
    }

    private bool CheckProgress(Pawn pawn, float now)
    {
        if (_phase != TPhase.None)
        {
            _standAt = -1f;
            return true;
        }

        // Only steered time counts. Restart the stuck clock after a pause by the brain.
        bool paused = now - _steeredAt > 0.25f || now < _steeredAt;
        _steeredAt = now;
        float remaining = Remaining(pawn.Location);
        // A moving goal keeps restarting the progress count, so standing still counts separately.
        bool stands = Stands(pawn.Location, now, paused) | Halted(pawn, now, paused);
        if (_progressAt < 0f || paused || remaining < _bestRemaining - 24f)
        {
            _progressAt = now;
            _bestRemaining = remaining;
            Forgive(pawn.Location);
            if (!stands)
            {
                return true;
            }
        }
        else if (now - _progressAt <= 2f && !stands)
        {
            return true;
        }

        _standAt = -1f;
        _haltSince = -1f;

        if (GiveWay(pawn, now))
        {
            return false;
        }

        // Stuck here twice: block these edges for the whole side for a while, so new plans find another way.
        FVector at = pawn.Location;
        bool again = _stuckTime >= 0f && now - _stuckTime < AiK.StuckRepeatSeconds && Horizontal(at - _stuckAt) < AiK.StuckRepeatRadius &&
            MathF.Abs(at.Z - _stuckAt.Z) < 80f;
        _stuckAt = at;
        _stuckTime = now;
        if (again && pawn is SBasePawn walker && BlockAhead(walker))
        {
            Trace?.Invoke($"stuck again at {at}: the way ahead left out for the side");
            _stuckTime = -1f;
            if (TriedEnough(pawn) || !PlanAgain(pawn))
            {
                Fail();
                return false;
            }

            return true;
        }

        // Stuck: alternate between wiggling free and planning around the place ahead. Give up after a few tries.
        if ((_replans & 1) == 0)
        {
            _troubleAt = at;
            _replans++;
            Trace?.Invoke($"stuck at {at}: wiggle (try {_replans})");
            StartWiggle(now);
            return false;
        }

        Trace?.Invoke($"stuck at {at}: avoid the place ahead and plan again (try {_replans + 1})");

        if (_next < _path.Count)
        {
            // Avoid the nodes around it too. One node alone would be bypassed a cell further on.
            Avoid(_path[_next].Node, AiK.BlockedEdgeSeconds);
            Graph.NodesNear(_path[_next].Point, AiK.StuckAvoidRadius, _avoidScratch);
            foreach (int near in _avoidScratch)
            {
                Avoid(near, AiK.BlockedEdgeSeconds);
            }
        }

        if (TriedEnough(pawn) || !PlanAgain(pawn))
        {
            Fail();
            return false;
        }

        return true;
    }

    private FVector _stuckAt;
    private float _stuckTime = -1f;
    private readonly List<int> _across = new();

    /// <summary>Blocks the edges across the way ahead for the side. False with nothing to block.</summary>
    private bool BlockAhead(SBasePawn pawn)
    {
        FVector at = pawn.Location;
        int k = _next;
        while (k < _path.Count - 1 && Horizontal(_path[k].Point - at) < 24f)
        {
            k++;
        }

        if (k >= _path.Count || PawnInTheWay(pawn, _path[k].Point, AiK.PawnAheadGap, out _, out _))
        {
            return false;
        }

        FVector to = _path[k].Point - at;
        float len = Horizontal(to);
        if (len < 1f)
        {
            return false;
        }

        var dir = new FVector(to.X / len, to.Y / len, 0f);
        FVector end = at + dir * AiK.StuckProbe;
        FVector center;
        FVector normal;
        float half;
        if (_world.Collision.LineCheck(out FCheckResult hit, pawn, end, at, default, BarrierFlags))
        {
            center = hit.Location;
            normal = new FVector(hit.Normal.X, hit.Normal.Y, 0f);
            normal = normal.Size() > 0.3f ? normal.SafeNormal() : -dir;
            half = hit.Actor is Mover ? AiK.DoorBlockHalfWidth : AiK.StuckBlockHalfWidth;
        }
        else
        {
            center = at + dir * MathF.Min(len, 48f);
            normal = -dir;
            half = AiK.StuckBlockHalfWidth;
        }

        return BlockAcross(Feet(pawn).Z, center, normal, half) > 0;
    }

    /// <summary>
    /// Blocks the edges across a line through <paramref name="center"/>, square to <paramref name="normal"/>, in the
    /// side's plans for <see cref="AiK.BlockedEdgeSeconds"/>. Returns their number.
    /// </summary>
    public int BlockAcross(float floorZ, FVector center, FVector normal, float halfWidth, bool oneWay = false)
    {
        var along = new FVector(-normal.Y, normal.X, 0f);
        float size = along.Size();
        if (size < 0.01f)
        {
            return 0;
        }

        along *= halfWidth / size;
        Graph.EdgesAcross(center - along, center + along, floorZ, 60f, _across, oneWay ? new FVector(normal.X, normal.Y, 0f) : default);
        if (_across.Count > 0)
        {
            _world.MarkBadEdges(_spy, _across);
        }

        return _across.Count;
    }

    /// <summary>Plans again after <see cref="BlockAcross"/>. False when the goal cannot be reached.</summary>
    public bool Replan(Pawn pawn)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        if (!_hasGoal)
        {
            return false;
        }

        if (TriedEnough(pawn) || !PlanAgain(pawn))
        {
            Trace?.Invoke($"replan refused, tries {_replans}");
            Fail();
            return false;
        }

        return true;
    }

    /// <summary>Makes the plan <see cref="WantsPlan"/> asks for, with the whole search in this call.</summary>
    public bool ReplanNow(Pawn pawn)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        if (!Plan(pawn))
        {
            Fail();
            return false;
        }

        return true;
    }

    /// <summary>Takes over the route's next ladder when the pawn grabbed it early.</summary>
    private bool AdoptVerticalLink(FVector at, float now, bool pipe)
    {
        int last = Math.Min(_path.Count, _next + 40);
        for (int i = _next; i < last; i++)
        {
            if (_path[i].Link < 0)
            {
                continue;
            }

            NavLink link = Graph.Links[_path[i].Link];
            bool compatible = pipe
                ? link.Kind is NavEdgeKind.PipeClimb or NavEdgeKind.PipeToBar or NavEdgeKind.PipeToBarToZip
                : link.Kind is NavEdgeKind.LadderUp or NavEdgeKind.LadderDown;
            if (!compatible)
            {
                continue;
            }

            if (Horizontal(link.Start - at) > 140f && Horizontal(link.End - at) > 180f)
            {
                return false;
            }

            _next = i;
            Enter(TPhase.Climb, now);
            return true;
        }

        return false;
    }

    /// <summary>Continues after a pause, such as opening a door, that does not count as stuck.</summary>
    public void Resume()
    {
        ResetClock();
        _wiggleUntil = -1f;
    }

    // ---- traversal -------------------------------------------------------------------------------------------

    private NavCommand Traverse(SBasePawn pawn, float now, int viewYaw, NavStep step)
    {
        NavLink link = Graph.Links[step.Link];
        // LiftAi does the ride and takes the keys at the landing.
        if (link.Kind == NavEdgeKind.Lift)
        {
            var toLanding = new NavCommand { Tolerance = 9000 };
            if (Horizontal(link.Start - pawn.Location) > 14f)
            {
                toLanding.Yaw = YawTo(pawn.Location, link.Start);
                toLanding.Keys.BT_Up = 1;
            }

            return toLanding;
        }

        // Check again on approach: an enemy may have arrived since the plan.
        if (_phase is TPhase.None or TPhase.Approach or TPhase.Face && pawn.Physics == EPhysics.PHYS_Walking &&
            Horizontal(pawn.Location - link.Start) < 240f && DeferLink?.Invoke(link, now) == true)
        {
            _deferredLinks[step.Link] = now + 3f;
            Trace?.Invoke($"deferred exposed {link.Kind} {step.Link}");
            PlanAgain(pawn);
            return new NavCommand { Tolerance = 9000 };
        }
        // Missed the hop or fell off: pushing at the wall below does not help.
        if (_spy && OnHisFeet(pawn) && MathF.Abs(Feet(pawn).Z - link.Start.Z) > OtherFloor &&
            MathF.Abs(Feet(pawn).Z - link.End.Z) > OtherFloor)
        {
            Trace?.Invoke($"off the {link.Kind} at {pawn.Location}: plans again from this floor");
            _phase = TPhase.None;
            if (TriedEnough(pawn) || !PlanAgain(pawn))
            {
                Fail();
            }

            return new NavCommand { Tolerance = 9000 };
        }
        if (link.Kind == NavEdgeKind.Crawl) return TraverseCrawl(pawn, now, step, link);
        if (link.Kind == NavEdgeKind.Jump) return TraverseJump(pawn, now, viewYaw, step, link);
        var cmd = new NavCommand { Busy = true, Crouched = false, Tolerance = 9000 };
        FVector at = pawn.Location;
        FVector feet = Feet(pawn);
        if (_phase == TPhase.None)
        {
            Enter(TPhase.Approach, now);
            _tries = 0;
            _lined = false;
            _crossed = false;
        }

        // The pawn can be ahead of the phases: a crouched walker grabs a ladder by itself, and a pawn that climbed
        // outside a link is already at its far end. Skip ahead, or a good link would be marked as failed.
        if (_phase is TPhase.Approach or TPhase.Face &&
            link.Kind is NavEdgeKind.LadderUp or NavEdgeKind.LadderDown or NavEdgeKind.PipeClimb)
        {
            bool onIt = link.Kind == NavEdgeKind.PipeClimb
                ? pawn.Physics == EPhysics.PHYS_OnPipe || InState(pawn, "s_GrabPipe")
                : pawn.Physics == EPhysics.PHYS_OnLadder || InState(pawn, "s_GrabLadder");
            if (onIt)
            {
                Enter(TPhase.Climb, now);
            }
            else if (pawn.Physics == EPhysics.PHYS_Walking && MathF.Abs(feet.Z - link.Start.Z) > Graph.Profile.StepUp + 30f)
            {
                if (MathF.Abs(feet.Z - link.End.Z) <= Graph.Profile.StepUp + 6f && Horizontal(at - link.End) < 220f)
                {
                    return Done(pawn, link, step);
                }

                // At neither end of the link: plan again from here.
                _phase = TPhase.None;
                if (TriedEnough(pawn) || !PlanAgain(pawn))
                {
                    Fail();
                }

                return new NavCommand { Tolerance = 9000 };
            }
        }

        switch (_phase)
        {
            case TPhase.Approach:
            {
                // Under a bar go behind the jump spot first, then walk in along the bar. The move along the bar follows
                // the body's direction, not the view.
                FVector spot = link.Start;
                if (link.Kind is NavEdgeKind.HandOverHand or NavEdgeKind.BarToZip && !_lined)
                {
                    spot = link.Start - YawVector(link.Yaw) * AiK.HohRunIn;
                    if (Horizontal(spot - at) < 14f)
                    {
                        _lined = true;
                        spot = link.Start;
                    }
                }

                float d = Horizontal(spot - at);
                if (link.Kind is NavEdgeKind.HandOverHand or NavEdgeKind.BarToZip && _lined && d > 8f)
                {
                    cmd.Yaw = YawTo(at, spot);
                    cmd.Tolerance = 2500;
                    cmd.Keys.BT_Up = 1;
                    if (now - _phaseAt > 10f)
                    {
                        return Fail(pawn, link, step);
                    }

                    return cmd;
                }

                // Something keeps the pawn just short of the spot (a rail, a post): start from here.
                bool near = d < 26f && now - _phaseAt > 0.8f && Speed(pawn) < 8f && YawError(viewYaw, YawTo(at, spot)) < 2500;
                if (d > 12f && !near)
                {
                    // Close in slowly and only when facing the spot, to avoid overshooting.
                    cmd.Yaw = YawTo(at, spot);
                    cmd.Tolerance = d > 120f ? 6000 : 2500;
                    cmd.Keys.BT_Up = (byte)(d > 40f || Speed(pawn) < 120f ? 1 : 0);
                    cmd.Keys.FastSpeed = d > 100f;
                    if (now - _phaseAt > 8f || Halted(pawn, now, paused: false))
                    {
                        return Fail(pawn, link, step);
                    }

                    return cmd;
                }

                Enter(TPhase.Face, now);
                goto case TPhase.Face;
            }

            case TPhase.Face:
                cmd.Yaw = link.Yaw;

                // A stance change blocks the zip line grab for 2 s (m_LastSpecialMoveTime,
                // docs/spikes/R4-traversal.md).
                bool cooling = link.Kind == NavEdgeKind.ZipLine && pawn.Controller is SPlayerController spc &&
                    now - spc.m_LastSpecialMoveTime < 2.1f;
                if (pawn.bIsCrouched || YawError(viewYaw, link.Yaw) > 300 || !Still(pawn) || cooling)
                {
                    if (now - _phaseAt > 4.5f)
                    {
                        return Fail(pawn, link, step);
                    }

                    return cmd;
                }

                Enter(link.Kind switch
                {
                    NavEdgeKind.ZipLine => TPhase.RunUp,
                    NavEdgeKind.HandOverHand or NavEdgeKind.BarToZip => TPhase.Settle,
                    _ => TPhase.Press,
                }, now);
                _slowSince = -1f;
                return cmd;

            case TPhase.Press:
                cmd.Yaw = link.Yaw;
                if (CarriedUp(pawn, link)) return Done(pawn, link, step);
                cmd.Keys.BT_Up = 1;
                cmd.Keys.FastSpeed = true;
                if (link.Kind is NavEdgeKind.PipeClimb or NavEdgeKind.LadderUp or NavEdgeKind.LadderDown or NavEdgeKind.FenceClimb or
                    NavEdgeKind.PipeToBar or NavEdgeKind.PipeToBarToZip)
                {
                    // Walk into a pipe or ladder (the arms zone grabs it), off the top toward a ladder (the feet zone
                    // hangs on), or run into a fence (the wall hit grabs it).
                    if (link.Kind == NavEdgeKind.LadderDown)
                    {
                        cmd.Keys.FastSpeed = false;
                    }

                    bool on = link.Kind switch
                    {
                        NavEdgeKind.PipeClimb or NavEdgeKind.PipeToBar or NavEdgeKind.PipeToBarToZip =>
                            pawn.Physics == EPhysics.PHYS_OnPipe || InState(pawn, "s_GrabPipe"),
                        NavEdgeKind.LadderUp => pawn.Physics == EPhysics.PHYS_OnLadder || InState(pawn, "s_GrabLadder"),
                        NavEdgeKind.FenceClimb => pawn.Physics == EPhysics.PHYS_OnVerticalPlane || InState(pawn, "GrabFence") ||
                            InState(pawn, "OnFence"),
                        _ => pawn.Physics is not (EPhysics.PHYS_Walking or EPhysics.PHYS_Falling),
                    };
                    if (on)
                    {
                        Enter(TPhase.Climb, now);
                    }
                    else if (now - _phaseAt > 3f || (link.Kind == NavEdgeKind.LadderDown && pawn.Physics == EPhysics.PHYS_Falling))
                    {
                        return Fail(pawn, link, step);
                    }

                    return cmd;
                }

                // At a ledge run to the wall until blocked, then let go so the jump starts from a stop.
                if (Speed(pawn) < 20f && now - _phaseAt > 0.2f)
                {
                    _slowSince = _slowSince < 0f ? now : _slowSince;
                }
                else
                {
                    _slowSince = -1f;
                }

                if ((_slowSince >= 0f && now - _slowSince > 0.1f) || now - _phaseAt > 1.2f)
                {
                    Enter(TPhase.Settle, now);
                    cmd.Keys.BT_Up = 0;
                }

                return cmd;

            case TPhase.Settle:
                cmd.Yaw = link.Yaw;
                if (CarriedUp(pawn, link)) return Done(pawn, link, step);
                if (now - _phaseAt < 0.25f || !Still(pawn))
                {
                    if (now - _phaseAt > 2f)
                    {
                        return Fail(pawn, link, step);
                    }

                    return cmd;
                }

                cmd.Keys.Press(AiCommand.Jump);
                Enter(TPhase.Air, now);
                if (link.Kind is NavEdgeKind.BarrierHop or NavEdgeKind.HopUp) cmd.Keys.BT_Up = 1;
                return cmd;

            case TPhase.RunUp:
                // The line slopes down ahead, so the jump carries the pawn to where the hands reach it.
                cmd.Yaw = link.Yaw;
                cmd.Keys.BT_Up = 1;
                cmd.Keys.FastSpeed = true;
                if (now - _phaseAt < 0.2f || Speed(pawn) < 150f && now - _phaseAt < 0.5f)
                {
                    return cmd;
                }

                cmd.Keys.Press(AiCommand.Jump);
                Enter(TPhase.Air, now);
                return cmd;

            case TPhase.Air:
                cmd.Tolerance = 65536;
                if (link.Kind == NavEdgeKind.BarrierHop)
                {
                    _crossed |= pawn.Controller?.IsInState("s_BarrierJump") == true;
                    if (pawn.Physics == EPhysics.PHYS_Walking && now - _phaseAt > 0.4f)
                        return _crossed && ((at - link.Start) | YawVector(link.Yaw)) > 100f
                            ? Done(pawn, link, step) : Fail(pawn, link, step);
                    if (now - _phaseAt > 6f) return Fail(pawn, link, step);
                    return cmd;
                }
                if (link.Kind == NavEdgeKind.HopUp)
                {
                    return HopUp(pawn, now, step, link, cmd);
                }

                if (pawn.Physics == EPhysics.PHYS_OnPipeH || InState(pawn, "s_GrabPipH"))
                {
                    Enter(TPhase.Bar, now);
                    _slowSince = -1f;
                    return cmd;
                }

                if (pawn.Physics == EPhysics.PHYS_Ledge)
                {
                    Enter(TPhase.Hang, now);
                    goto case TPhase.Hang;
                }

                if (pawn.Physics == EPhysics.PHYS_Linear)
                {
                    Enter(TPhase.Ride, now);
                    return cmd;
                }

                if (link.Kind == NavEdgeKind.ZipLine)
                {
                    cmd.Keys.BT_Up = 1;
                    cmd.Keys.FastSpeed = true;
                }

                if (now - _phaseAt > 0.4f && pawn.Physics == EPhysics.PHYS_Walking)
                {
                    // Missed: try once more from the start spot.
                    if (++_tries > 1)
                    {
                        return Fail(pawn, link, step);
                    }

                    _lined = false;
                    Enter(TPhase.Approach, now);
                }
                else if (now - _phaseAt > 3f)
                {
                    return Fail(pawn, link, step);
                }

                return cmd;

            case TPhase.Hang:
                cmd.Tolerance = 65536;
                cmd.Keys.BT_Up = 1;
                cmd.Keys.FastSpeed = true;
                if (pawn.Physics == EPhysics.PHYS_Walking && now - _phaseAt > 0.3f)
                {
                    return Done(pawn, link, step);
                }

                if ((now - _phaseAt > 0.75f && pawn.Controller is SPlayerController pc &&
                     pc.IsInState(MovementStateNames.OnLedge) && pc.TestTopLedge(false) == 0) || now - _phaseAt > 5f)
                {
                    // OnLedge lets go on backward input. The crouch latch alone is not reliable.
                    cmd.Keys.BT_Up = 0;
                    cmd.Keys.BT_Down = 1;
                    return Fail(pawn, link, step, cmd);
                }

                return cmd;

            case TPhase.Climb:
            {
                cmd.Tolerance = 65536;
                cmd.Keys.FastSpeed = true;
                if (link.Kind is NavEdgeKind.PipeToBar or NavEdgeKind.PipeToBarToZip &&
                    (pawn.Physics == EPhysics.PHYS_OnPipeH || InState(pawn, "s_Tr_PipeV2H")))
                {
                    Enter(TPhase.Bar, now);
                    _slowSince = -1f;
                    return cmd;
                }

                // Up a pipe or ladder, down a ladder from its top, or over a fence and down the far side. Backward
                // climbs down until the feet land.
                bool down = link.Kind == NavEdgeKind.LadderDown;
                if (link.Kind == NavEdgeKind.FenceClimb)
                {
                    FVector mid = (link.Start + link.End) * 0.5f;
                    FVector face = YawVector(link.Yaw);
                    _crossed |= ((at.X - mid.X) * face.X) + ((at.Y - mid.Y) * face.Y) > 0f;
                    down = _crossed;
                }

                if (down)
                {
                    cmd.Keys.BT_Down = 1;
                }
                else
                {
                    cmd.Keys.BT_Up = 1;
                }

                float t = now - _phaseAt;
                if (pawn.Physics == EPhysics.PHYS_Walking && t > 0.5f)
                {
                    if (link.Kind is NavEdgeKind.PipeToBar or NavEdgeKind.PipeToBarToZip)
                        return Fail(pawn, link, step);
                    return Done(pawn, link, step);
                }

                float speed = link.Kind switch
                {
                    NavEdgeKind.PipeClimb or NavEdgeKind.PipeToBar or NavEdgeKind.PipeToBarToZip => AiK.PipeClimbSpeed,
                    NavEdgeKind.FenceClimb => AiK.FenceSpeed * 0.5f,
                    _ => AiK.LadderSpeed,
                };
                if (t > link.Height / speed + 8f)
                {
                    return Fail(pawn, link, step);
                }

                return cmd;
            }

            case TPhase.Bar:
            {
                // Hold forward to the far end, then let go with crouch.
                cmd.Tolerance = 65536;
                bool chain = link.Kind is NavEdgeKind.PipeToBar or NavEdgeKind.BarToZip or NavEdgeKind.PipeToBarToZip;
                bool zipNext = link.Kind is NavEdgeKind.BarToZip or NavEdgeKind.PipeToBarToZip;
                if (chain) cmd.Yaw = link.TravelYaw;
                if (zipNext && pawn.Physics == EPhysics.PHYS_Linear)
                {
                    Enter(TPhase.Ride, now);
                    return cmd;
                }
                float t = now - _phaseAt;
                bool atEnd = Horizontal(at - (chain ? link.Transfer : link.End)) < 24f;
                _crossed |= atEnd;
                if (pawn.Physics == EPhysics.PHYS_OnPipeH && InState(pawn, "s_OnPipeH") && Speed(pawn) < 10f && t > 0.8f)
                {
                    _slowSince = _slowSince < 0f ? now : _slowSince;
                }
                else
                {
                    _slowSince = -1f;
                }

                if (pawn.Physics is EPhysics.PHYS_OnPipeH or EPhysics.PHYS_RootMotion || InState(pawn, "s_GrabPipH") || InState(pawn, "s_OnPipeH"))
                {
                    if (!zipNext && (atEnd || (_slowSince >= 0f && now - _slowSince > 0.4f)))
                    {
                        cmd.Keys.bCrouch = 1;
                    }
                    else
                    {
                        cmd.Keys.BT_Up = 1;
                    }
                }
                else if (pawn.Physics == EPhysics.PHYS_Walking && t > 0.5f)
                {
                    if (chain && (zipNext || !_crossed)) return Fail(pawn, link, step);
                    return Done(pawn, link, step);
                }

                if (t > (link.Start - (chain ? link.Transfer : link.End)).Size() / AiK.HohSpeed + 8f)
                {
                    cmd.Keys.bCrouch = 1;
                    return Fail(pawn, link, step, cmd);
                }

                return cmd;
            }

            case TPhase.Ride:
                cmd.Tolerance = 65536;
                if (pawn.Physics == EPhysics.PHYS_Ledge)
                {
                    // A ride that ends over a ledge catches it (zip line 29): climb it.
                    Enter(TPhase.Hang, now);
                    cmd.Keys.BT_Up = 1;
                    return cmd;
                }

                if (pawn.Physics == EPhysics.PHYS_Walking && now - _phaseAt > 0.5f)
                {
                    return Done(pawn, link, step);
                }

                if (now - _phaseAt > (link.Start - link.End).Size() / 250f + 8f)
                {
                    return Fail(pawn, link, step);
                }

                return cmd;
        }

        _ = feet;
        return cmd;
    }

    private bool _lined;
    private bool _crossed;

    private static FVector YawVector(int yaw) => new FRotator(0, yaw, 0).Vector();

    /// <summary>True when the controller is in a state whose name starts with <paramref name="prefix"/>.</summary>
    private static bool InState(Pawn pawn, string prefix) =>
        pawn.Controller is { } c && c.GetStateName().ToString().StartsWith(prefix, StringComparison.Ordinal);

    private void Enter(TPhase phase, float now)
    {
        _phase = phase;
        _phaseAt = now;
    }

    private NavCommand Done(SBasePawn pawn, NavLink link, NavStep step)
    {
        if (MathF.Abs(Feet(pawn).Z - link.End.Z) > Graph.Profile.StepUp + 6f)
        {
            return Fail(pawn, link, step);
        }

        _phase = TPhase.None;
        LinksDone++;
        ResetClock();
        if (Horizontal(pawn.Location - link.End) > 160f)
        {
            // A cable can let go past its sampled landing. On the right floor plan from the actual place. A wrong floor
            // fails above.
            PlanAgain(pawn);
        }
        else
        {
            _next++;
        }

        return new NavCommand { Tolerance = 9000 };
    }

    private NavCommand Fail(SBasePawn pawn, NavLink link, NavStep step, NavCommand? last = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int where = 0)
    {
        TPhase failedIn = _phase;
        _phase = TPhase.None;
        LinksFailed++;
        // Shot at or blocked by a pawn: the link itself may be fine. Try once more before leaving it out of the side's
        // plans.
        bool interrupted = pawn.Health < _calmHealth || PawnNear(pawn, AiK.PawnNoJumpGap);
        _calmHealth = pawn.Health;
        _interrupted.TryGetValue(step.Link, out int before);
        if (!interrupted || before >= 1)
        {
            _world.MarkBadLink(_spy, step.Link);
            Trace?.Invoke($"link {link.Kind} at {link.Start} failed in {failedIn} (line {where}, pawn at {pawn.Location}, {pawn.Physics}){(interrupted ? " (interrupted again)" : string.Empty)}: left out for the side");
        }
        else
        {
            _interrupted[step.Link] = before + 1;
            Trace?.Invoke($"link {link.Kind} at {link.Start} interrupted in {failedIn} (line {where}, pawn at {pawn.Location}, hit or crowded): tried again");
        }
        if (TriedEnough(pawn) || !PlanAgain(pawn))
        {
            Fail();
        }

        return last ?? new NavCommand { Tolerance = 9000 };
    }

    // ---- helpers ---------------------------------------------------------------------------------------------

    private static bool Still(Pawn pawn) => Speed(pawn) < 5f && pawn.Physics == EPhysics.PHYS_Walking;

    private static float Speed(Pawn pawn) => Horizontal(pawn.Velocity);

    public static FVector Feet(Pawn pawn) => new(pawn.Location.X, pawn.Location.Y, pawn.Location.Z - pawn.CollisionHeight);

    /// <summary>True when a body can move straight between two floor points with ground all along.</summary>
    public bool Clear(FVector fromFloor, FVector toFloor, bool crouched)
    {
        NavProfile p = Graph.Profile;
        if (MathF.Abs(toFloor.Z - fromFloor.Z) > p.StepUp)
        {
            return false;
        }

        float h = crouched ? p.CrouchHeight : p.StandingHeight;
        float lift = h + p.StepUp * 0.25f + 2f;
        var body = new FVector(p.Radius, p.Radius, h - p.StepUp * 0.25f);
        var from = new FVector(fromFloor.X, fromFloor.Y, MathF.Max(fromFloor.Z, toFloor.Z) + lift);
        var to = new FVector(toFloor.X, toFloor.Y, from.Z);
        if (_world.Collision.LineCheck(out _, NavBuilder.CollisionProbe, to, from, body, WorldFlags))
        {
            return false;
        }

        FVector d = to - from;
        float len = Horizontal(d);
        int steps = Math.Max(1, (int)(len / (p.Spacing * 0.5f)));
        for (int k = 1; k < steps; k++)
        {
            FVector q = from + d * (k / (float)steps);
            var top = new FVector(q.X, q.Y, MathF.Max(fromFloor.Z, toFloor.Z) + 8f);
            var bottom = new FVector(q.X, q.Y, MathF.Min(fromFloor.Z, toFloor.Z) - p.StepUp - 8f);
            if (!_world.Collision.LineCheck(out _, NavBuilder.CollisionProbe, bottom, top, default, WorldFlags))
            {
                return false;
            }
        }

        return true;
    }

    public static int YawTo(FVector from, FVector to)
    {
        FVector d = to - from;
        return new FVector(d.X, d.Y, 0f).Rotation().Yaw & 0xFFFF;
    }

    /// <summary>Absolute difference of two yaws (0 to 32768).</summary>
    public static int YawError(int a, int b)
    {
        int d = (a - b) & 0xFFFF;
        return d > 32768 ? 65536 - d : d;
    }

    public static float Horizontal(FVector d) => MathF.Sqrt(d.X * d.X + d.Y * d.Y);
}
