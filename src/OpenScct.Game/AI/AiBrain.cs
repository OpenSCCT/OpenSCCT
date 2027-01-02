using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>A scored option of a utility choice.</summary>
public readonly record struct AiOption(int Id, float Score);

/// <summary>Base of the side brains. Picks a goal every decision period and holds the shared skills.</summary>
public abstract partial class AiBrain
{
    private float _nextDecision;
    private float _failedAt = -10f;
    private int _failCount;
    private bool _failNoted;
    private int _planWaits;
    private NavGraph.PathSearch? _planSearch;
    private bool _moveToCalled;
    private readonly List<int> _scratchNodes = new();
    private float[]? _reachabilityCosts;
    private int _reachabilityFrom = -2;
    private float _reachabilityMaxCost;
    private int _reachabilityRevision;

    protected AiBrain(AiController bot)
    {
        Bot = bot ?? throw new ArgumentNullException(nameof(bot));
        Follower = new NavFollower(bot.World, Spy);
        Follower.Trace = text => Bot.Events.Add(Bot.World.Now, text);
        Doors = new DoorAi(bot, Follower, Spy);
        Lifts = new LiftAi(bot, Follower, Spy);
    }

    /// <summary>The name of goal <paramref name="goal"/> for the event log.</summary>
    protected virtual string GoalText(int goal) => goal.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private readonly int[] _pickIds = new int[16];
    private readonly float[] _pickScores = new float[16];
    private int _pickCount;

    private string PickText()
    {
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < _pickCount; i++)
        {
            text.Append(i == 0 ? string.Empty : ", ").Append(GoalText(_pickIds[i])).Append(' ')
                .Append(_pickScores[i].ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    public AiController Bot { get; }

    protected AiWorld World => Bot.World;

    protected AiDifficulty Difficulty => Bot.Difficulty;

    /// <summary>Traits the host set for this bot (docs/AI.md, "Traits").</summary>
    protected AiTraits Traits => Bot.Traits;

    protected SPlayerController Pc => Bot.Controller;

    protected SBasePawn Pawn => Bot.Pawn!;

    protected abstract bool Spy { get; }

    public NavFollower Follower { get; }

    /// <summary>Closed doors on the route: opened, waited for or planned around.</summary>
    public DoorAi Doors { get; }

    /// <summary>Lifts on the route: called, ridden and left.</summary>
    public LiftAi Lifts { get; }

    /// <summary>The goal chosen last (a brain's own id).</summary>
    public int Goal { get; private set; } = -1;

    public float GoalSince { get; private set; }

    /// <summary>Times each goal was chosen (diagnostics), by id.</summary>
    public int[] GoalCounts { get; } = new int[16];

    public abstract string Status { get; }

    /// <summary>One tick: decide when due, then act on the goal.</summary>
    public void Think(float now, ref AiPlan plan)
    {
        // Finish a traversal first, or a decision could clear the path halfway up a fence.
        if (Follower.ActiveLink >= 0 || NavFollower.OnFence(Pawn) ||
            Pawn.Physics is EPhysics.PHYS_OnPipe or EPhysics.PHYS_OnPipeH or EPhysics.PHYS_OnLadder)
        {
            NavCommand command = Follower.Steer(Pawn, now, Pc.Rotation.Yaw & 0xFFFF, sneak: false);
            plan.Keys = command.Keys;
            plan.Yaw = command.Yaw;
            plan.Tolerance = command.Tolerance;
            plan.Crouched = command.Crouched ?? plan.Crouched;
            return;
        }

        if (now >= _nextDecision)
        {
            _nextDecision = now + Bot.DecisionPeriod;
            _decisionNow = now;
            _pickCount = 0;
            int choice = Choose(now);
            if (choice != Goal)
            {
                string ended = EndGoalLog(choice, now) is { } ending ? $" [{AiGoalLog.Describe(ending)}]" : string.Empty;
                Bot.Events.Add(now, $"goal {GoalText(Goal)} -> {GoalText(choice)}" + (_pickCount > 0 ? $" ({PickText()})" : " (forced)") + ended);
                LeaveGoal(Goal, choice, now);
                Goal = choice;
                GoalSince = now;
                BeginGoalLog(choice);
                if (choice >= 0 && choice < GoalCounts.Length)
                {
                    GoalCounts[choice]++;
                }
            }
        }

        _moveToCalled = false;
        Act(now, ref plan);
        // Continue the whole-graph sweep that a choice is waiting for.
        if (_fieldSweeping && now - _fieldWantedAt < 1.5f)
        {
            SweepWholeGraph(now);
        }

        // Drop a route search this tick's goal no longer needs.
        if (_planSearch is not null && !_moveToCalled)
        {
            Follower.CancelPlan();
            ReleaseSearch();
        }
    }

    private float _decisionNow;
    private readonly float[] _optionNoise = new float[16];
    private readonly float[] _optionNoiseUntil = new float[16];

    /// <summary>The difficulty's noise on an option. Held for 2.5 to 4 s, or the bot would flip between two.</summary>
    private float OptionNoise(int id)
    {
        if ((uint)id >= (uint)_optionNoise.Length)
        {
            return (Bot.Random.FRand() - 0.5f) * 2f * Difficulty.DecisionNoise;
        }

        if (_decisionNow >= _optionNoiseUntil[id] || _decisionNow < _optionNoiseUntil[id] - AiK.OptionNoiseSeconds * 2f)
        {
            _optionNoise[id] = (Bot.Random.FRand() - 0.5f) * 2f * Difficulty.DecisionNoise;
            _optionNoiseUntil[id] = _decisionNow + AiK.OptionNoiseSeconds * (0.75f + 0.5f * Bot.Random.FRand());
        }

        return _optionNoise[id];
    }

    /// <summary>Picks the best option after noise and a bonus for the current goal, large while it is new.</summary>
    protected int Pick(ReadOnlySpan<AiOption> options)
    {
        int best = -1;
        float bestScore = float.MinValue;
        float stay = _decisionNow - GoalSince < AiK.GoalCommitSeconds && _decisionNow >= GoalSince ? AiK.GoalCommitBonus : AiK.GoalStayBonus;
        foreach (AiOption o in options)
        {
            if (o.Score <= 0f)
            {
                continue;
            }

            float score = o.Score + (o.Id == Goal ? stay : 0f) + OptionNoise(o.Id);
            if (_pickCount < _pickIds.Length)
            {
                _pickIds[_pickCount] = o.Id;
                _pickScores[_pickCount++] = score;
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = o.Id;
            }
        }

        return best;
    }

    protected abstract int Choose(float now);

    protected abstract void Act(float now, ref AiPlan plan);

    /// <summary>The goal changes from <paramref name="from"/> to <paramref name="to"/>.</summary>
    protected virtual void LeaveGoal(int from, int to, float now)
    {
    }

    public virtual void Reset()
    {
        EndGoalLog(-1, World.Now);
        Follower.Clear();
        ReleaseSearch();
        Doors.Reset();
        Lifts.Reset();
        Goal = -1;
        _failCount = 0;
        _failNoted = false;
        Array.Clear(_optionNoiseUntil);
    }

    // ---- skills ----------------------------------------------------------------------------------------------

    /// <summary>True while the walk should pause here. Puts the view in <paramref name="plan"/>.</summary>
    protected virtual bool WaitOnWay(ref AiPlan plan) => false;

    /// <summary>True when the bot may not stand still, even for the ticks a route search takes.</summary>
    protected virtual bool MustKeepMoving(float now) => false;

    /// <summary>Makes the next <see cref="MoveTo"/> plan again, because route costs have changed.</summary>
    private protected bool _replanRoute;

    /// <summary>Walks toward <paramref name="floor"/>. False when it cannot be reached.</summary>
    protected bool MoveTo(FVector floor, float now, ref AiPlan plan, bool sneak, float stealth = 0f, Func<int, float>? penalty = null)
    {
        _moveToCalled = true;
        // Nothing can be planned inside a cabin. Leave it first.
        if (Lifts.Aboard && Lifts.Steer(now, ref plan))
        {
            return true;
        }

        // Someone else cleared the route or planned at once, which dropped this search.
        if (_planSearch is not null && !Follower.Searching)
        {
            ReleaseSearch();
        }

        bool moved = _replanRoute || !Follower.HasGoal || NavFollower.Horizontal(Follower.Goal - floor) > 48f || MathF.Abs(Follower.Goal.Z - floor.Z) > 60f;
        if (moved || (Follower.Failed && !Follower.Planning))
        {
            // Retry a failing goal less and less often (1.5 s, 5 s, then every 15 s).
            if (moved)
            {
                _failCount = 0;
                _failNoted = false;
            }
            else
            {
                if (Follower.Failed && !_failNoted)
                {
                    _failNoted = true;
                    _failedAt = now;
                    _failCount++;
                }

                if (now - _failedAt < (_failCount <= 1 ? 1.5f : _failCount == 2 ? 5f : 15f))
                {
                    return false;
                }
            }

            // The search may take several ticks and uses one of the side's shared searches. When none is free, wait a
            // few ticks and then plan at once.
            NavGraph.PathSearch? search = _planSearch ?? World.RentSearch(Spy);
            if (search is null && _planWaits < AiK.PlanWaitTicks)
            {
                _planWaits++;
                if (!moved)
                {
                    return false;
                }

                // Drop the old goal's path, so it is not followed or reported as reached.
                Follower.Clear();
                return true;
            }

            _planWaits = 0;
            _replanRoute = false;
            _planSearch = search;
            penalty = RoutePenalty(penalty);
            _failNoted = false;
            // The goal only moved a little: keep to the old path until the new one is ready.
            bool keep = Follower.CanKeepPath(floor) && !Lifts.Busy && !Doors.Busy;
            // Walk the plain short route until the careful one is found.
            if (!keep && moved && search is not null && !Lifts.Busy && !Doors.Busy && MustKeepMoving(now))
                keep = Follower.SetGoal(Pawn, floor) && Follower.CanKeepPath(floor);
            if (!(search is null ? Follower.SetGoal(Pawn, floor, stealth, penalty) : Follower.BeginGoal(Pawn, floor, search, stealth, penalty, keep)))
            {
                ReleaseSearch();
                _failedAt = now;
                _failNoted = true;
                _failCount++;
                return false;
            }
        }
        else if (Follower.Arrived)
        {
            _failCount = 0;
        }
        else
        {
            RouteRoundNewDanger(now, penalty);
        }

        if (SearchRoute(now) is { } waiting)
        {
            return waiting;
        }

        if (Lifts.Steer(now, ref plan))
        {
            return true;
        }

        if (Doors.Steer(now, ref plan))
        {
            return true;
        }

        if (BreakOpen(now, ref plan))
        {
            return true;
        }

        // Do not steer while waiting, or the follower takes the stop for an obstacle.
        if (WaitOnWay(ref plan))
        {
            Follower.Resume();
            return true;
        }

        NavCommand c = Follower.Steer(Pawn, now, Pc.Rotation.Yaw & 0xFFFF, sneak);
        if (Follower.WantsPlan)
        {
            // The follower asked for a new plan while steering. Search in this same tick so the bot does not lose a
            // tick of movement.
            if (SearchRoute(now) is { } replanning)
            {
                return replanning;
            }

            c = Follower.Steer(Pawn, now, Pc.Rotation.Yaw & 0xFFFF, sneak);
        }

        plan.Keys = c.Keys;
        plan.Yaw = c.Yaw ?? plan.Yaw;
        plan.Tolerance = c.Tolerance;
        plan.Crouched = c.Crouched ?? plan.Crouched;
        return !Follower.Failed;
    }

    /// <summary>Turns the view to <paramref name="point"/>. A planned move keeps its direction.</summary>
    protected void LookAt(FVector point, ref AiPlan plan)
    {
        if (plan.Keys.BT_Up != 0 && plan.Yaw is { } moving && plan.MoveYaw is null)
        {
            plan.MoveYaw = moving;
        }

        plan.LookAt(AiSight.Eye(Pawn), point);
    }

    /// <summary>Turns the view to a place with nobody in sight: level when close, else down to it.</summary>
    protected void LookAtPlace(FVector point, ref AiPlan plan)
    {
        LookAt(point, ref plan);
        bool below = point.Z < Feet.Z - AiK.PlaceBelow && NavFollower.Horizontal(point - Pawn.Location) > AiK.PlaceUnderfoot &&
            World.LineOpen(AiSight.Eye(Pawn), point);
        if (!below && plan.Pitch is { } pitch) plan.Pitch = Math.Max((int)(short)pitch, AiK.PlacePitchMin);
    }

    /// <summary>The yaw error (degrees) between the view and the direction to <paramref name="point"/>.</summary>
    protected float AimErrorTo(FVector point) => AiSight.ErrorTo(Pc, Pawn, point);

    /// <summary>True when cover stops a bullet before the target (TraceBone's world pass).</summary>
    protected bool ShotBlocked(FVector target) =>
        ShotBlockedFrom(Pawn.MyWeapon is SWeapon gun ? gun.GetFireStart() : AiSight.Eye(Pawn), target);

    /// <summary>The same from <paramref name="from"/>. Ignores what bullets break and one fake ceiling.</summary>
    protected bool ShotBlockedFrom(FVector from, FVector target) => ShotBlockedFrom(from, target, null);

    /// <summary>True when cover stops a bullet from the gun before the body of <paramref name="contact"/>.</summary>
    protected bool BodyShotBlocked(AiContact contact, FVector target) =>
        BodyShotBlockedFrom(Pawn.MyWeapon is SWeapon gun ? gun.GetFireStart() : AiSight.Eye(Pawn), contact, target);

    /// <summary>The same for a body: the bullet must enter the cylinder of <paramref name="contact"/>.</summary>
    protected bool BodyShotBlockedFrom(FVector from, AiContact contact, FVector target)
    {
        ArgumentNullException.ThrowIfNull(contact);
        // A lying body is longer than its cylinder, so use the slack.
        return ShotBlockedFrom(from, target, contact.Pose is { Downed: true } ? null : contact);
    }

    private static bool InBody(AiContact body, FVector point) =>
        NavFollower.Horizontal(point - body.Position) < AiK.PawnRadius + AiK.BodyShotMargin &&
        MathF.Abs(point.Z - body.Position.Z) < (body.Pose?.CollisionHeight ?? AiK.SpyCrouchHeight) + AiK.BodyShotMargin;

    private bool ShotBlockedFrom(FVector from, FVector target, AiContact? body)
    {
        FVector start = from;
        for (int pass = 0; pass < 2; pass++)
        {
            if (!World.Collision.LineCheck(out FCheckResult hit, Pawn, target, start, default, Combat.TraceHitZones.WorldFlags) ||
                (body is null ? (hit.Location - target).SizeSquared() < AiK.ShotCoverSlack * AiK.ShotCoverSlack : InBody(body, hit.Location)) ||
                hit.Actor is SBasicGamePlayObject { bDamageable: true })
            {
                return false;
            }

            if (pass == 0 && !hit.bFakeBackdrop && (ESurfaceType)hit.SurfaceType == ESurfaceType.SURFACE_FakeCeiling)
            {
                start = hit.Location - hit.Normal * Equipment.K.FakeCeilingExit;
                continue;
            }

            return true;
        }

        return true;
    }

    /// <summary>The floor point and yaw of a terminal's use spot on the side's graph.</summary>
    protected bool UseSpot(SComputerObjectiveTrigger terminal, out FVector floor, out int yaw)
    {
        terminal.GetUseSpot(Pawn, out FVector spot, out FVector facing);
        yaw = facing.Rotation().Yaw & 0xFFFF;
        // A nearby graph sample may lie on the terminal's roof. Probe for the floor at the use spot itself.
        FVector top = new(spot.X, spot.Y, terminal.Location.Z + Follower.Graph.Profile.StepUp + 2f);
        FVector bottom = new(spot.X, spot.Y, terminal.Location.Z - 200f);
        const ETraceFlags flags = ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry |
            ETraceFlags.TRACE_Volumes | ETraceFlags.TRACE_Others;
        if (!World.Collision.LineCheck(out FCheckResult hit, NavBuilder.CollisionProbe, bottom, top, new FVector(4f, 4f, 2f), flags) ||
            hit.bStartPenetrating || hit.Normal.Z < Follower.Graph.Profile.MinFloorNormalZ)
        {
            floor = default;
            return false;
        }

        floor = new FVector(spot.X, spot.Y, hit.Location.Z - 2f);
        return true;
    }

    /// <summary>Slot (0 to 3) of the first usable gadget of type <typeparamref name="T"/>, or -1.</summary>
    protected int GadgetSlot<T>(out T? gadget) where T : SGadget
    {
        int slot = 0;
        for (SGadget? g = Pawn.MyGadget; g is not null && slot < 8; g = g.MyGadget)
        {
            if (!PawnInventory.IsSelectable(g))
            {
                continue;
            }

            if (g is T t && !g.bDeleteMe)
            {
                gadget = t;
                return slot;
            }

            slot++;
        }

        gadget = null;
        return -1;
    }

    /// <summary>Extra route cost per node for being near enemies the bot believes in.</summary>
    protected internal Func<int, float>? DangerPenalty(float scale)
    {
        AiLight[]? flares = Spy && World.Light.Flares.Count > 0 ? World.Light.Flares.ToArray() : null;
        if (scale <= 0f || Bot.Memory.Contacts.Count == 0 && flares is null)
        {
            return null;
        }

        NavGraph g = Follower.Graph;
        _danger.Clear();
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Confidence > 0.2f)
            {
                _danger.Add((c.Position, c.Confidence));
            }
        }

        if (_danger.Count == 0 && flares is null)
        {
            return null;
        }

        var danger = _danger.ToArray();
        return n =>
        {
            FVector p = g.Node(n).Floor;
            float cost = 0f;
            foreach ((FVector at, float conf) in danger)
            {
                float d2 = FVector.DistSquared(p, at);
                if (d2 < 900f * 900f)
                {
                    cost += scale * conf * (1f - SvmMath.Sqrt(d2) / 900f) * 60f;
                }
            }

            // Spies avoid the light of a burning flare.
            if (flares is not null)
            {
                foreach (AiLight flare in flares)
                {
                    float reach = AiLightField.WorldRadius(in flare), d2 = FVector.DistSquared(p, flare.Location);
                    if (d2 < reach * reach) cost += scale * (1f - SvmMath.Sqrt(d2) / reach) * AiK.FlarePenalty;
                }
            }

            return cost;
        };
    }

    private readonly List<(FVector, float)> _danger = new();

    /// <summary>Walking cost from one node to the others. The next call reuses the storage.</summary>
    protected float[] ReachabilityCosts(int from, float maxCost)
    {
        NavGraph graph = Follower.Graph;
        // Reading the sets expires what is due, so do it before reading the revision.
        IReadOnlySet<int> badLinks = World.BadLinks(Spy), badEdges = World.BadEdges(Spy);
        if (_reachabilityCosts is null || _reachabilityCosts.Length != graph.NodeCount)
        {
            _reachabilityCosts = new float[graph.NodeCount];
            _reachabilityFrom = -2;
        }

        // A sweep crosses the whole graph. Reuse the last one while the start and the blocked links are the same.
        if (_reachabilityFrom == from && _reachabilityMaxCost == maxCost && _reachabilityRevision == World.BadRevision)
            return _reachabilityCosts;
        graph.CostsFrom(from, _reachabilityCosts.AsSpan(), maxCost, badLinks, badEdges);
        _reachabilityFrom = from;
        _reachabilityMaxCost = maxCost;
        _reachabilityRevision = World.BadRevision;
        return _reachabilityCosts;
    }

    // Cost from the bot to every node. A sweep takes 15 to 30 ms on a large map, so SweepWholeGraph spreads it over
    // ticks.
    private float[]? _field;
    private float[]? _fieldNext;
    private float _fieldAt = -100f;
    private int _fieldFrom = -2;
    private int _fieldRevision = -1;
    private float _fieldWantedAt = -100f;
    private NavGraph.CostSweep? _fieldSweep;
    private bool _fieldSweeping;
    private float _fieldSweepBegun;
    private int _fieldSweepFrom;
    private int _fieldSweepRevision;

    /// <summary>Walking cost to every node. Null while the sweep runs: ask again next tick.</summary>
    protected float[]? WholeGraphCosts()
    {
        NavGraph graph = Follower.Graph;
        float now = World.Now;
        if (FreshField(graph, now) is { } ready)
        {
            return ready;
        }

        _fieldWantedAt = now;
        SweepWholeGraph(now);
        return FreshField(graph, now);
    }

    private float[]? FreshField(NavGraph graph, float now)
    {
        if (_field is not { } field || field.Length != graph.NodeCount || now < _fieldAt)
        {
            return null;
        }

        if (now - _fieldAt <= AiK.FieldFreshSeconds)
        {
            return field;
        }

        // Reading the set expires what is due, so do it before reading the revision.
        _ = World.BadLinks(Spy);
        _ = World.BadEdges(Spy);
        return _fieldFrom == graph.NearestNode(Pawn.Location, Pawn.CollisionHeight) && _fieldRevision == World.BadRevision ? field : null;
    }

    /// <summary>Starts or continues the sweep. Runs at least one chunk a tick, so it always ends.</summary>
    private void SweepWholeGraph(float now)
    {
        NavGraph graph = Follower.Graph;
        if (_field is null || _fieldNext is null || _field.Length != graph.NodeCount)
        {
            _field = new float[graph.NodeCount];
            _fieldNext = new float[graph.NodeCount];
            _fieldAt = -100f;
            _fieldSweeping = false;
        }

        _fieldSweep ??= new NavGraph.CostSweep();
        // A sweep abandoned halfway starts from an old place. Begin again.
        if (!_fieldSweeping || now - _fieldSweepBegun > 1.5f || now < _fieldSweepBegun)
        {
            IReadOnlySet<int> badLinks = World.BadLinks(Spy), badEdges = World.BadEdges(Spy);
            _fieldSweepFrom = graph.NearestNode(Pawn.Location, Pawn.CollisionHeight);
            _fieldSweepRevision = World.BadRevision;
            _fieldSweepBegun = now;
            _fieldSweeping = true;
            graph.BeginCosts(_fieldSweep, _fieldSweepFrom, _fieldNext.AsSpan(), float.MaxValue, badLinks, badEdges);
        }

        bool done;
        do
        {
            done = graph.StepCosts(_fieldSweep, _fieldNext.AsSpan(), AiK.PlanChunkNodes);
        }
        while (!done && !World.BudgetSpent);

        if (!done)
        {
            return;
        }

        (_field, _fieldNext) = (_fieldNext, _field);
        _fieldAt = now;
        _fieldFrom = _fieldSweepFrom;
        _fieldRevision = _fieldSweepRevision;
        _fieldSweeping = false;
    }

    /// <summary>Runs the route search within the budget. Returns <see cref="MoveTo"/>'s result, or null.</summary>
    private bool? SearchRoute(float now)
    {
        // The follower wants a different search from this one.
        if (Follower.WantsPlan && _planSearch is not null)
        {
            ReleaseSearch();
        }

        if (Follower.WantsPlan && _planSearch is null)
        {
            _planSearch = World.RentSearch(Spy);
            if (_planSearch is null && _planWaits < AiK.PlanWaitTicks)
            {
                _planWaits++;
                return true;
            }

            _planWaits = 0;
            if (!(_planSearch is { } again ? Follower.BeginReplan(Pawn, again) : Follower.ReplanNow(Pawn)))
            {
                ReleaseSearch();
                _failedAt = now;
                _failNoted = true;
                _failCount++;
                return false;
            }
        }

        if (_planSearch is { } running)
        {
            // The bot stands still while a long search continues next tick. Always run one chunk, so the search ends.
            bool done;
            do
            {
                done = !Follower.Searching || Follower.ContinuePlan(Pawn, AiK.PlanChunkNodes);
                World.ChargeWork(running.TakePenaltyCalls() * AiK.PenaltyWork);
            }
            while (!done && !World.BudgetSpent);

            if (!done)
            {
                return Follower.Planning ? true : null;
            }

            ReleaseSearch();
            if (Follower.Failed)
            {
                _failedAt = now;
                _failNoted = true;
                _failCount++;
                return false;
            }
        }

        return null;
    }

    /// <summary>Returns the route search to the side (<see cref="AiWorld.RentSearch"/>).</summary>
    private void ReleaseSearch()
    {
        if (_planSearch is { } search)
        {
            _planSearch = null;
            World.ReturnSearch(Spy, search);
        }
    }

    /// <summary>Nodes within <paramref name="radius"/> that the pawn can walk to. Null while the sweep runs.</summary>
    protected List<int>? ReachableAround(float radius, float maxCost)
    {
        if (WholeGraphCosts() is not { } reach)
        {
            return null;
        }

        List<int> nodes = NodesAround(Pawn.Location, radius);
        nodes.RemoveAll(n => !(reach[n] <= maxCost));
        return nodes;
    }

    /// <summary>Nodes of the side's graph within <paramref name="radius"/> of the pawn (sorted by index).</summary>
    protected List<int> NodesAround(FVector center, float radius)
    {
        Follower.Graph.NodesNear(center, radius, _scratchNodes);
        return _scratchNodes;
    }

    /// <summary>Feet of the pawn.</summary>
    protected FVector Feet => NavFollower.Feet(Pawn);
}
