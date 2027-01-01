using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

public sealed partial class MercAi
{
    /// <summary>Heights above the floor at which a mine is tried (uu), from shin to above the head.</summary>
    private static readonly float[] TrapHeights = [54f, 66f, 88f, 104f, 130f, 152f];

    /// <summary>Standing distance from the wall (uu), just clear of the 35 uu cylinder.</summary>
    private const float TrapStandOff = 38f;

    /// <summary>Planned reach from the eye (uu), inside the launcher's 55.</summary>
    private const float TrapPlanReach = 51.5f;

    /// <summary>Reach within which the mine is placed (uu). The merc steps in when the eye is farther.</summary>
    private const float TrapUseReach = 53.5f;

    /// <summary>A trap within this distance counts for an objective (uu): its own walls and the ways in.</summary>
    private const float TrapCoverRange = 600f;

    private float _trapNext;
    private float _trapAtWallSince = -1f;
    private FVector _trapBadWall;
    private float _trapBadUntil = -100f;

    /// <summary>Mines and trackers this bot started to place (AltFire accepted at a wall).</summary>
    public int TrapsPlaced { get; private set; }

    private float _trapUntil;
    private bool _trapApproach;
    private bool _trapCrouched;
    private FVector _trapWall;
    private FVector _trapFloor;
    private SGadMultiMinesLauncher? _trapLauncher;
    private int _trapSlot;
    private float _trapVerifyUntil;
    private int _trapBeforeCharge;
    private readonly record struct TrapSite(FVector Floor, float Value);
    private readonly record struct TrapCandidate(FVector Wall, FVector Normal, float Score, float Taste);

    /// <summary>A ranked wall spot for a mine, and where to stand for it.</summary>
    private readonly record struct TrapOption(FVector Wall, FVector Normal, FVector Floor, bool Crouched, float Score, float Plain);

    /// <summary>Stage of the search for a mine wall. Each takes a tick or more.</summary>
    private enum TrapStage
    {
        Idle,
        Probing,
        Ranking,
        Checking,
    }

    private TrapStage _trapStage;
    private float _trapBest;

    /// <summary>How much worse than the best wall a chosen one may score: at most 380 uu more walking.</summary>
    private const float TrapTaste = 420f;

    /// <summary>Walls chosen, and how far their scores were below the best of each search (diagnostics).</summary>
    public int TrapPicks { get; private set; }

    public float TrapScoreLoss { get; private set; }

    /// <summary>What the search looks around, nearest first. <see cref="_trapSource"/> is the next one.</summary>
    private readonly List<(Actor? Of, FVector At)> _trapSources = new();
    private int _trapSource;
    private float _trapWanted;
    private readonly List<TrapCandidate> _trapCandidates = new();

    /// <summary>The ranked spots, best first. <see cref="_trapOption"/> is the next to check.</summary>
    private readonly List<TrapOption> _trapOptions = new();
    private int _trapOption;
    private float _trapSearchUntil;
    private NavFollower? _trapRoute;
    private NavGraph.PathSearch? _trapSearch;
    private bool _trapChecking;
    private readonly List<(FVector At, float RangeSquared)> _trapKeepOuts = new();

    /// <summary>Most routes checked per search, one a tick.</summary>
    private const int TrapRouteChecks = 8;

    /// <summary>A search is dropped after this long (s).</summary>
    private const float TrapSearchSeconds = 1.5f;

    // Finds a wall near a guarded place, walks there and places a mine with the same gadget and animation as a player.
    // Combat always interrupts.
    private bool DefendWithTrap(float now, ref AiPlan plan)
    {
        if (Pawn.bSleeping || Pawn.bLyingOnGround || Pawn.bStickyShocking || Pawn.bGasMask ||
            Pawn.Physics != EPhysics.PHYS_Walking ||
            !Pc.GetStateName().ToString().StartsWith("s_PlayerWalking", StringComparison.Ordinal)) return false;
        // The wall stays good. Come back to it after the spy.
        if (_trapVerifyUntil <= 0f && SpyAbout(now))
        {
            _trapApproach = false;
            _trapStage = TrapStage.Idle;
            return false;
        }

        if (_trapApproach && (now > _trapUntil || _trapLauncher is null || _trapLauncher.bDeleteMe || _trapLauncher.Charge <= 0))
        {
            // Out of time at this wall: pick another next time.
            if (now > _trapUntil) GiveUpWall(now);
            _trapApproach = false;
        }

        if (_trapVerifyUntil > 0f)
        {
            bool placed = _trapLauncher is { } launcher && launcher.Charge < _trapBeforeCharge;
            if (!placed && now < _trapVerifyUntil) return false;
            _trapVerifyUntil = 0f;
            _trapNext = now + (placed ? (SettingUp(now) ? 1.5f : 7f) : 2f) * Bot.Personality.Tempo;
        }

        if (!_trapApproach)
        {
            // The search would take up to 70 ms on a map with many walls, so each tick does one step: probe the walls
            // around one source, rank the spots, or check one route.
            if (_trapStage == TrapStage.Idle)
            {
                if (now < _trapNext || !PlacesTraps || World.BudgetSpent) return false;
                _trapNext = now + (SettingUp(now) ? 2f : 4f) * Bot.Personality.Tempo / Traits.Factor(AiTrait.Traps);
                BeginTrapSearch(now);
                return false;
            }

            if (now > _trapSearchUntil || _trapLauncher is not { bDeleteMe: false, Charge: > 0 })
            {
                _trapStage = TrapStage.Idle;
                return false;
            }

            if (World.BudgetSpent) return false;
            if (_trapStage == TrapStage.Probing)
            {
                ProbeTrapSource(now);
                if (_trapSource >= _trapSources.Count) _trapStage = TrapStage.Ranking;
                return false;
            }

            if (_trapStage == TrapStage.Ranking)
            {
                // Rank once the sweep has ended.
                if (RankTrapWalls())
                {
                    _trapStage = _trapOptions.Count > 0 ? TrapStage.Checking : TrapStage.Idle;
                }

                return false;
            }

            // Search the route to the next option, over several ticks if needed.
            TrapOption option = _trapOptions[_trapOption];
            _trapRoute ??= new NavFollower(World, spy: false);
            if (!_trapChecking)
            {
                _trapSearch ??= new NavGraph.PathSearch();
                _trapChecking = _trapRoute.BeginGoal(Pawn, option.Floor, _trapSearch);
            }

            bool searched = !_trapChecking;
            while (!searched && !World.BudgetSpent)
            {
                searched = _trapRoute.ContinuePlan(Pawn, AiK.PlanChunkNodes);
            }

            if (!searched) return false;
            _trapChecking = false;
            if (++_trapOption >= _trapOptions.Count) _trapStage = TrapStage.Idle;
            if (!TrapRoute(option.Floor, out float routeLength) || routeLength > TrapRouteLength || OccupiedWall(option.Wall) || !TrapStillWanted(option.Wall))
                return false;
            _trapStage = TrapStage.Idle;
            TrapScoreLoss += option.Plain - _trapBest;
            TrapPicks++;
            _trapWall = option.Wall;
            _trapFloor = option.Floor;
            _trapCrouched = option.Crouched;
            _trapType = TypeFor(option);
            _trapApproach = true;
            _trapAtWallSince = -1f;
            _trapUntil = now + MathF.Max(8f, routeLength / 150f + 6f);
            Follower.Clear();
        }
        if (_trapAtWallSince < 0f && (NavFollower.Horizontal(Feet - _trapFloor) > 8f || MathF.Abs(Feet.Z - _trapFloor.Z) > 30f))
        {
            if (!MoveTo(_trapFloor, now, ref plan, sneak: false))
            {
                _trapApproach = false;
                return false;
            }

            if (OpeningWay)
            {
                _trapUntil = now + 6f;
                return true;
            }

            // Navigation stops farther out than the mine's 55 uu reach. The last steps come later.
            if (!Follower.Arrived) return true;
            plan.MoveYaw = (_trapFloor - Feet).Rotation().Yaw;
            plan.Keys.BT_Up = 1;
            return true;
        }

        if (OccupiedWall(_trapWall))
        {
            _trapApproach = false;
            return false;
        }

        // At the wall: only turn, change stance and step in from here.
        if (_trapAtWallSince < 0f) _trapAtWallSince = now;
        FVector reach = _trapWall - TrapEye;
        FRotator aim = reach.Rotation();
        plan.Yaw = aim.Yaw & 0xFFFF;
        plan.Pitch = aim.Pitch;
        plan.Tolerance = 65536;
        plan.Crouched = _trapCrouched;

        // Wait for the stance change and for the eye height to settle. Otherwise a low mine is lined up from the
        // standing eye.
        if (Pawn.bIsCrouched != _trapCrouched || MathF.Abs(Pawn.EyeHeight - Pawn.BaseEyeHeight) > 2f) return true;

        if (reach.SafeNormal().Z > Equipment.K.MineMaxViewUp)
        {
            // Too steep from here (a step, a slope). Stepping in makes it steeper.
            GiveUpWall(now);
            return true;
        }

        if (reach.Size() > TrapUseReach)
        {
            // A little short: step in until the eye is in reach. The cylinder stops at the wall.
            plan.MoveYaw = new FVector(reach.X, reach.Y, 0f).Rotation().Yaw & 0xFFFF;
            plan.Keys.BT_Up = 1;
            if (now - _trapAtWallSince > 2.5f) GiveUpWall(now);
            return true;
        }

        if (NavFollower.YawError(Pc.Rotation.Yaw & 0xffff, aim.Yaw & 0xffff) > 200 ||
            NavFollower.YawError(Pc.Rotation.Pitch & 0xffff, aim.Pitch & 0xffff) > 200 ||
            NavFollower.Horizontal(Pawn.Velocity) > 5f) return true;
        if (!ReferenceEquals(Pawn.SelectedGadget, _trapLauncher))
        {
            plan.Keys.Press(AiCommand.SelectGadget, _trapSlot);
            return true;
        }
        _trapLauncher!.iCurrentMineType = _trapType;
        _trapLauncher.UseMine();
        // Laser mines need an opposite wall. The proximity mine and the presence detector do not.
        if (_trapLauncher.CanUse[_trapLauncher.iCurrentMineType] == 0)
            for (int i = 0; i < _trapLauncher.NbIT - 2; i++)
                if (_trapLauncher.CanUse[i] != 0) { _trapLauncher.iCurrentMineType = i; break; }
        if (_trapLauncher.HitActor is not null && (_trapLauncher.HitLocation - _trapWall).SizeSquared() < 8f * 8f &&
            _trapLauncher.CanUse[_trapLauncher.iCurrentMineType] != 0)
        {
            plan.Keys.Press(AiCommand.AltFire);
            TrapsPlaced++;
            _trapsByKind[(_trapLauncher is SGadMultiPresDetectorLauncher ? 3 : 0) + Math.Min(_trapLauncher.iCurrentMineType, 2)]++;
            _trapBeforeCharge = _trapLauncher.Charge;
            _trapVerifyUntil = now + 4f;
            _trapApproach = false;
        }
        else
        {
            // The launcher refuses this spot: a mine or terminal too close, or a surface that does not hold one.
            GiveUpWall(now);
        }

        return true;
    }

    /// <summary>Leaves an unusable wall alone for a minute, so the next search picks another.</summary>
    private void GiveUpWall(float now)
    {
        _trapBadWall = _trapWall;
        _trapBadReach = 120f;
        _trapBadUntil = now + 60f;
        _trapApproach = false;
        _trapNext = now + 3f * Bot.Personality.Tempo;
    }

    /// <summary>True when a wall point is within reach of the eye and not above the launcher's pitch limit.</summary>
    private static bool TrapInReach(FVector wall, FVector floor, float eyeHeight)
    {
        FVector reach = wall - (floor + new FVector(0f, 0f, eyeHeight));
        return reach.Size() <= TrapPlanReach && reach.SafeNormal().Z <= Equipment.K.MineMaxViewUp - 0.03f;
    }

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how far a mine in a lane still counts for its objective (uu), how much of a storey that reaches, how many may stand in one place, and the range of a heal station's and a switch's own")]
    private const float TrapLaneRange = 950f, TrapStorey = 250f, TrapAreaRange = 450f, StationTrapRange = 500f, SwitchTrapRange = 350f, SwitchValue = 110f;

    private const int TrapAreaMost = 2;

    private readonly List<FVector> _trapPlaces = new();

    /// <summary>The wall this merc is walking to with a mine. Teammates leave that place alone.</summary>
    internal FVector? TrapClaim => _trapApproach && Pawn is { bDeleteMe: false, Health: > 0 } ? _trapWall : null;

    /// <summary>All mines and trackers in place, and those teammates are about to place.</summary>
    private List<FVector> TrapPlaces()
    {
        _trapPlaces.Clear();
        foreach (SMines mine in World.Level.AllActors<SMines>())
            if (!mine.bDeleteMe) _trapPlaces.Add(mine.Location);
        if (World.FreeForAll) return _trapPlaces;
        foreach (AiController mate in World.Bots)
            if (!ReferenceEquals(mate, Bot) && mate.Team == Bot.Team && mate.Brain is MercAi { TrapClaim: { } wall }) _trapPlaces.Add(wall);
        return _trapPlaces;
    }

    /// <summary>Traps of an objective: near it, or in a way in that is closer to it than to others.</summary>
    private int TrapsNear(SObjectiveTrigger objective)
    {
        int count = 0;
        foreach (FVector trap in TrapPlaces())
        {
            float d = (trap - objective.Location).SizeSquared();
            if (d < TrapCoverRange * TrapCoverRange || d < TrapLaneRange * TrapLaneRange &&
                MathF.Abs(trap.Z - objective.Location.Z) < TrapStorey && !OtherObjectiveNearer(trap, objective, d)) count++;
        }

        return count;
    }

    private bool OtherObjectiveNearer(FVector trap, SObjectiveTrigger objective, float d)
    {
        foreach (SObjectiveTrigger other in World.Level.AllActors<SObjectiveTrigger>())
            if (!ReferenceEquals(other, objective) && (other.Location - trap).SizeSquared() < d && Defensible(other)) return true;
        return false;
    }

    /// <summary>True when enough traps are in, or on their way to, this one place.</summary>
    private bool TrapAreaFull(FVector wall)
    {
        int count = 0;
        foreach (FVector trap in TrapPlaces())
            if ((trap - wall).SizeSquared() < TrapAreaRange * TrapAreaRange && MathF.Abs(trap.Z - wall.Z) < TrapStorey && ++count >= TrapAreaMost) return true;
        return false;
    }

    /// <summary>False when a teammate has meanwhile trapped the objective this wall is for.</summary>
    private bool TrapStillWanted(FVector wall)
    {
        if (TrapAreaFull(wall)) return false;
        if (!_trapForObjectives) return true;
        SObjectiveTrigger? nearest = null;
        float best = TrapLaneRange * TrapLaneRange;
        foreach (SObjectiveTrigger objective in World.Level.AllActors<SObjectiveTrigger>())
        {
            float d = (objective.Location - wall).SizeSquared();
            if (d >= best || !Defensible(objective)) continue;
            best = d;
            nearest = objective;
        }

        return nearest is null || NeedsTrap(nearest);
    }

    private bool _trapForObjectives;

    /// <summary>True when the objective has too few traps: two in a small sector, one in a wider one.</summary>
    private bool NeedsTrap(SObjectiveTrigger objective)
    {
        return TrapsNear(objective) < TrapsWanted(objective);
    }

    internal int TrapsWanted(SObjectiveTrigger objective)
    {
        float likes = Traits.Lean(AiTrait.Traps);
        // The same objective keeps its number for the pawn's whole life.
        float share = PatrolHash(objective);
        return (_sector.Count <= 2 ? 2 : 1) + (likes > share ? 1 : likes < -share ? -1 : 0);
    }

    /// <summary>A number from 0 to 1 that depends only on this bot and the place.</summary>
    private float PatrolHash(SObjectiveTrigger objective)
    {
        uint h = ((uint)(int)objective.Location.X * 73856093u) ^ ((uint)(int)objective.Location.Y * 19349663u) ^ ((uint)(int)objective.Location.Z * 83492791u) ^
            ((uint)Bot.Index * 2654435761u);
        h = (h ^ (h >> 15)) * 2246822519u;
        return .1f + (.89f * (((h ^ (h >> 13)) & 0xFFFF) / 65535f));
    }

    private bool PlacesTraps => Difficulty.GadgetUse > 0f && Traits[AiTrait.Traps] != 0;

    /// <summary>True when a launcher has a charge and is under its owner's limit. Does not select it.</summary>
    private bool CanTrap()
    {
        if (!PlacesTraps) return false;
        for (SGadget? gadget = Pawn.MyGadget; gadget is not null; gadget = gadget.MyGadget)
        {
            if (PawnInventory.IsSelectable(gadget) && gadget is SGadMultiMinesLauncher { Charge: > 0, bDeleteMe: false } launcher &&
                (launcher is SGadMultiPresDetectorLauncher ? Pc.NbTrapMineInMapIOwn : Pc.NbBasicMineInMapIOwn) < launcher.iNbMineMax)
                return true;
        }

        return false;
    }

    private FVector TrapEye => Pawn.Location + Pawn.WalkBob + new FVector(0, 0, Pawn.EyeHeight);

    private IEnumerable<TrapSite> TrapLanes(FVector objective)
    {
        // Find narrow ways into the objective area: floor, a line to the area and a wall within mine reach. Then prefer
        // separate approaches.
        var sites = new List<TrapSite>();
        NavGraph graph = Follower.Graph;
        List<int> nodes = NodesAround(objective, 490f);
        var height = new FVector(0, 0, graph.Profile.StandingHeight);
        int stride = Math.Max(1, nodes.Count / 64);
        World.ChargeWork(Math.Min(nodes.Count, 64) * 3 * AiK.TraceWork);
        for (int i = 0; i < nodes.Count; i += stride)
        {
            FVector floor = graph.Node(nodes[i]).Floor;
            FVector delta = floor - objective;
            if (MathF.Abs(delta.Z) > 80f || delta.SizeSquared() < 190f * 190f ||
                !World.LineOpen(floor + height, objective + height)) continue;
            FVector side = new FVector(-delta.Y, delta.X, 0).SafeNormal();
            FVector eye = floor + height;
            if (!World.Collision.LineCheck(out var left, Pawn, eye + side * 185f, eye, default, ETraceFlags.TRACE_World) ||
                !World.Collision.LineCheck(out var right, Pawn, eye - side * 185f, eye, default, ETraceFlags.TRACE_World)) continue;
            if (left.bStartPenetrating || right.bStartPenetrating || left.Actor is Mover || right.Actor is Mover) continue;
            float width = (left.Location - right.Location).Size();
            if (width < Follower.Graph.Profile.Radius * 2f) continue;
            sites.Add(new(floor, 360f - width * .45f));
        }

        TrapSite? first = null;
        foreach (TrapSite site in sites.OrderByDescending(x => x.Value + (Bot.Taste.OfPlace(x.Floor, 200f) * TrapTaste)))
        {
            if (first is { } best && (site.Floor - best.Floor).SizeSquared() < 240f * 240f) continue;
            yield return site;
            if (first is not null) yield break;
            first = site;
        }
    }

    /// <summary>Highest graph cost of the walk to a ranked mine spot. Crouching and links cost extra.</summary>
    private const float TrapSweepCost = 4000f;

    /// <summary>Longest route to a mine spot (uu).</summary>
    private const float TrapRouteLength = 1450f;

    /// <summary>Starts a search for a mine wall by listing what to look around. Traces nothing.</summary>
    private void BeginTrapSearch(float now)
    {
        _trapSources.Clear();
        _trapCandidates.Clear();
        _trapOptions.Clear();
        _trapSource = 0;
        _trapOption = 0;
        _trapChecking = false;
        var objectives = new List<SObjectiveTrigger>();
        foreach (SObjectiveTrigger objective in World.Level.AllActors<SObjectiveTrigger>())
            if (Defensible(objective) && (objective.Location - Pawn.Location).SizeSquared() < 1100f * 1100f &&
                NeedsTrap(objective))
                objectives.Add(objective);
        if (!ChooseTrap(warning: objectives.Count == 0)) return;
        foreach (SObjectiveTrigger objective in objectives.OrderBy(o => (o.Location - Pawn.Location).SizeSquared()).Take(3))
            _trapSources.Add((objective, objective.Location));
        _trapForObjectives = objectives.Count > 0;
        if (objectives.Count == 0)
        {
            AddWaysIn(now);
            AddSwitches();
        }

        foreach (SInfirmary station in World.Level.AllActors<SInfirmary>())
        {
            if (station.bDeleteMe || station.bHidden || (station.Location - Pawn.Location).SizeSquared() >= 700f * 700f ||
                MineWithin(station.Location, StationTrapRange)) continue;
            _trapSources.Add((station, station.Location));
        }

        if (_trapSources.Count == 0) return;
        // Each placement prefers a height: usually low, where players hide mines, else chest or head height. Falls back
        // to the nearest reachable height.
        float roll = Bot.Random.FRand();
        _trapWanted = roll < 0.5f ? 56f : roll < 0.75f ? 95f : 150f;
        GatherKeepOuts();
        _trapSearchUntil = now + TrapSearchSeconds;
        _trapStage = TrapStage.Probing;
    }

    /// <summary>Adds the three nearest untrapped ways in, those where spies were seen first.</summary>
    private void AddWaysIn(float now)
    {
        RefreshSector(now);
        var ways = new List<FVector>();
        foreach (FVector way in World.WaysIn)
        {
            if ((way - Pawn.Location).SizeSquared() > 1100f * 1100f || MineWithin(way, WayInTrapRange)) continue;
            foreach (SObjectiveTrigger objective in _sector)
            {
                if (!Defensible(objective) || (objective.Location - way).Size() > WayInReach) continue;
                ways.Add(way);
                break;
            }
        }

        foreach (FVector way in ways.OrderBy(w => (w - Pawn.Location).Size() - (World.Patrol.Interest(w) * 250f)).Take(3))
            _trapSources.Add((null, way));
    }

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a way in this near an objective (uu) is worth a trap, one with a trap this near has its own, and what a wall by it is worth in the search")]
    private const float WayInReach = 1300f, WayInTrapRange = 350f, WayInValue = 170f;

    private bool MineWithin(FVector at, float range)
    {
        foreach (FVector trap in TrapPlaces())
            if ((trap - at).SizeSquared() < range * range) return true;
        return false;
    }

    /// <summary>Adds untrapped switches that open a way for spies, once all objectives are trapped.</summary>
    private void AddSwitches()
    {
        foreach (SObjectiveTrigger objective in _sector)
            if (Defensible(objective) && NeedsTrap(objective)) return;
        foreach (SInterrupteur button in World.Devices.Switches)
        {
            if ((button.Location - Pawn.Location).SizeSquared() < 1100f * 1100f && World.Devices.OpensForSpies(button) &&
                !MineWithin(button.Location, SwitchTrapRange)) _trapSources.Add((button, button.Location));
        }
    }

    /// <summary>Probes the walls around the next source.</summary>
    private void ProbeTrapSource(float now)
    {
        (Actor? source, FVector place) = _trapSources[_trapSource++];
        if (source is null)
        {
            ProbeTrapSite(new(place, WayInValue + (World.Patrol.Interest(place) * 40f)), now);
            return;
        }

        if (source.bDeleteMe) return;
        if (source is SObjectiveTrigger objective)
        {
            if (!GuardSpot(objective, out FVector spot)) return;
            ProbeTrapSite(new(spot, 210f), now);
            foreach (TrapSite lane in TrapLanes(spot)) ProbeTrapSite(lane, now);
        }
        else if (source is SInterrupteur button)
        {
            int floor = Follower.Graph.NearestNode(button.Location, 0f, 250f);
            if (floor >= 0) ProbeTrapSite(new(Follower.Graph.Node(floor).Floor, SwitchValue), now);
        }
        else if (source is SInfirmary station)
        {
            FVector location = station.InteractionObj?.Location ?? station.Location;
            int node = Follower.Graph.NearestNode(location, 0f, 200f);
            if (node >= 0) ProbeTrapSite(new(Follower.Graph.Node(node).Floor, 30f), now);
        }
    }

    /// <summary>Probes the walls around one site in 16 directions at six heights.</summary>
    private void ProbeTrapSite(TrapSite site, float now)
    {
        World.ChargeWork(TrapHeights.Length * 16 * AiK.TraceWork);
        foreach (float height in TrapHeights)
        for (int i = 0; i < 16; i++)
        {
            FVector from = site.Floor + new FVector(0, 0, height);
            FVector direction = new FRotator(0, i * 4096, 0).Vector();
            if (!World.Collision.LineCheck(out var hit, Pawn, from + direction * 400f, from, default,
                SGadMultiMinesLauncher.WallTraceFlags) || hit.bStartPenetrating || MathF.Abs(hit.Normal.Z) > .2f ||
                hit.Actor is Mover || KeptOut(hit.Location) ||
                (now < _trapBadUntil && (hit.Location - _trapBadWall).SizeSquared() < _trapBadReach * _trapBadReach)) continue;

            float distance = (hit.Location - from).Size();
            if (distance < 70f) continue;
            float score = (hit.Location - Feet).Size() * .35f + MathF.Abs(distance - 120f) * 1.1f -
                site.Value + MathF.Abs(height - _trapWanted) * 2f;
            // Between similar walls use this life's taste, so mines are not where they were last round.
            float taste = Bot.Taste.OfPlace(hit.Location, 110f) * TrapTaste;
            _trapCandidates.Add(new(hit.Location, hit.Normal, score + taste, taste));
        }
    }

    /// <summary>Ranks the probed spots with the sweep's distances. False while the sweep runs.</summary>
    private bool RankTrapWalls()
    {
        if (_trapCandidates.Count == 0) return true;
        if (WholeGraphCosts() is not { } costs) return false;
        float crouchEye = Pawn.CrouchHeight + ((SPAWNDEFENSE)Pawn).BaseCrouchEyeHeight;
        float standEye = Follower.Graph.Profile.StandingHeight + Pawn.DefaultObject.BaseEyeHeight;

        // Judge each spot from the sweep. One path search per spot would cross the graph up to 36 times in a tick.
        var approaches = new Dictionary<(int, int), (bool Ok, FVector Floor, float Cost)>();
        foreach (TrapCandidate candidate in _trapCandidates.OrderBy(c => c.Score)
            .DistinctBy(c => ((int)(c.Wall.X / 16f), (int)(c.Wall.Y / 16f), (int)(c.Wall.Z / 16f))).Take(72))
        {
            // The heights of one wall spot share its approach.
            var spot = ((int)(candidate.Wall.X / 16f), (int)(candidate.Wall.Y / 16f));
            if (!approaches.TryGetValue(spot, out var approach))
            {
                if (approaches.Count >= 36) continue;
                bool ok = TrapStand(candidate.Wall, candidate.Normal, costs, out FVector approachFloor, out float cost);
                approach = (ok, approachFloor, cost);
                approaches[spot] = approach;
            }

            if (!approach.Ok) continue;
            // Use the actual floor height, which slopes and platforms change. Take the stance whose eye reaches the
            // spot from there, crouched first.
            bool crouched;
            if (TrapInReach(candidate.Wall, approach.Floor, crouchEye)) crouched = true;
            else if (TrapInReach(candidate.Wall, approach.Floor, standEye)) crouched = false;
            else continue;
            _trapOptions.Add(new(candidate.Wall, candidate.Normal, approach.Floor, crouched, candidate.Score + approach.Cost * .75f, candidate.Score - candidate.Taste + approach.Cost * .75f));
        }

        _trapBest = _trapOptions.Count == 0 ? 0f : _trapOptions.Min(o => o.Plain);
        // OrderBy is stable, so equal scores keep their probe order.
        var ranked = _trapOptions.OrderBy(o => o.Score).Take(TrapRouteChecks).ToList();
        _trapOptions.Clear();
        _trapOptions.AddRange(ranked);
        return true;
    }

    /// <summary>Finds where to stand to reach <paramref name="wall"/>, and the cost of getting there.</summary>
    private bool TrapStand(FVector wall, FVector normal, float[] costs, out FVector floor, out float cost)
    {
        floor = default;
        cost = float.PositiveInfinity;
        // Leave room within the 55 uu reach for a pitched view and the walking tolerance.
        FVector approach = wall + new FVector(normal.X, normal.Y, 0f).SafeNormal() * TrapStandOff;
        FVector top = approach + new FVector(0f, 0f, 40f);
        FVector bottom = approach - new FVector(0f, 0f, 240f);
        if (!World.Collision.LineCheck(out FCheckResult ground, Pawn, bottom, top, new FVector(4f, 4f, 2f),
            SGadMultiMinesLauncher.WallTraceFlags) || ground.bStartPenetrating || ground.Normal.Z < .7f)
            return false;

        floor = ground.Location - new FVector(0f, 0f, 2f);
        // The nodes that NavFollower.GoalNode chooses from.
        foreach (int node in NodesAround(floor, Follower.Graph.Profile.Spacing * 5f))
        {
            if (costs[node] < cost) cost = costs[node];
        }

        return cost <= TrapSweepCost;
    }

    /// <summary>True when the route just searched ends at the floor and passes no closed door.</summary>
    private bool TrapRoute(FVector floor, out float length)
    {
        length = 0f;
        if (_trapRoute is null || _trapRoute.Failed || _trapRoute.Planning || _trapRoute.Path.Count == 0 ||
            (_trapRoute.Path[^1].Point - floor).SizeSquared() > 4f)
            return false;

        FVector from = Pawn.Location;
        foreach (NavStep step in _trapRoute.Path)
        {
            FVector to = step.Point + new FVector(0f, 0f, Pawn.CollisionHeight);
            // The graph assumes open doors. Do not choose a spot behind a closed one.
            if (World.Collision.LineCheck(out _, Pawn, to, from, default, ETraceFlags.TRACE_Movers)) return false;
            from = to;
        }

        length = _trapRoute.Remaining(Pawn.Location);
        return true;
    }

    /// <summary>True when a standing teammate is closer to <paramref name="place"/> and should go instead.</summary>
    private bool MateNearerTo(FVector place)
    {
        float mine = (place - Pawn.Location).SizeSquared();
        foreach (SPAWNDEFENSE mate in World.Level.DynamicActors<SPAWNDEFENSE>())
        {
            if (!ReferenceEquals(mate, Pawn) && mate is { bDeleteMe: false, Health: > 0, bSleeping: false, bLyingOnGround: false } &&
                (place - mate.Location).SizeSquared() < mine) return true;
        }

        return false;
    }

    private const float MineLookSeconds = 14f;

    private FVector _mineBlown;
    private float _mineBlownAt = -100f;

    /// <summary>Notes where a mine went off once the merc hears it.</summary>
    private void HearMines(float now)
    {
        foreach (AiNoise noise in World.Noise.Noises)
        {
            // A poison mine's hiss counts too. Its gas goes off when a spy crosses the beam.
            if (noise.Source is not (SMines { bExploding: true } or SMinePoison { bDeleteMe: true }) ||
                AiNoiseBoard.Heard(World, in noise, AiSight.Eye(Pawn), Difficulty) <= 0f) continue;
            _mineBlown = noise.Location;
            _mineBlownAt = now;
        }
    }

    /// <summary>Where a mine was heard going off, until the merc has looked around there.</summary>
    private FVector? MineToLookAt(float now)
    {
        if (now - _mineBlownAt > MineLookSeconds || !Bot.PlaysAlone(now) && MateNearerTo(_mineBlown)) return null;
        if (Goal == GInvestigate && _investigateArrived >= 0f && now - _investigateArrived > 3f &&
            NavFollower.Horizontal(_investigate - _mineBlown) < 100f)
        {
            _mineBlownAt = -100f;
            return null;
        }

        return _mineBlown;
    }

    /// <summary>Chooses the launcher: trackers first where a <paramref name="warning"/> is the point.</summary>
    private bool ChooseTrap(bool warning)
    {
        _trapLauncher = null;
        int slot = 0;
        for (SGadget? gadget = Pawn.MyGadget; gadget is not null && slot < 8; gadget = gadget.MyGadget)
        {
            if (!PawnInventory.IsSelectable(gadget)) continue;
            if (gadget is SGadMultiMinesLauncher { Charge: > 0, bDeleteMe: false } launcher)
            {
                bool tracker = launcher is SGadMultiPresDetectorLauncher;
                int placed = tracker ? Pc.NbTrapMineInMapIOwn : Pc.NbBasicMineInMapIOwn;
                if (placed < launcher.iNbMineMax && (_trapLauncher is null || tracker == warning && _trapLauncher is SGadMultiPresDetectorLauncher != warning))
                {
                    _trapLauncher = launcher;
                    _trapSlot = slot;
                }
            }
            slot++;
        }
        return _trapLauncher is not null;
    }

    // ---- the kind of trap ------------------------------------------------------------------------------------

    /// <summary>Lane widths for a beam, the height nobody creeps under, and the gap between beams (uu).</summary>
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: where a merc prefers a beam to a proximity mine or a detector")]
    private const float BeamLaneMin = 90f, BeamLaneMax = 640f, BeamHeightMax = 100f, BeamsApart = 700f;

    private int _trapType;
    private readonly int[] _trapsByKind = new int[6];

    /// <summary>Traps placed: proximity, laser and poison mines, tracker beams, detectors (diagnostics).</summary>
    public (int Proximity, int Laser, int Poison, int Tracker, int Detector) TrapKinds =>
        (_trapsByKind[0], _trapsByKind[1], _trapsByKind[2], _trapsByKind[3], _trapsByKind[4]);

    /// <summary>Chooses the mine or tracker for this wall: a beam in a narrow lane, else one for all sides.</summary>
    private int TypeFor(TrapOption option)
    {
        bool lane = option.Wall.Z - option.Floor.Z < BeamHeightMax && Lane(option.Wall, option.Normal);
        if (_trapLauncher is SGadMultiPresDetectorLauncher) return lane ? 0 : 1;
        if (!lane) return 0;
        int lasers = 0, poisons = 0;
        foreach (SMines mine in World.Level.AllActors<SMines>())
        {
            if (mine.bDeleteMe || (mine.Location - option.Wall).SizeSquared() > BeamsApart * BeamsApart) continue;
            if (mine is SMineLaser) lasers++;
            else if (mine is SMinePoison) poisons++;
        }

        if (lasers + poisons >= 2) return 0;
        return lasers != poisons ? lasers < poisons ? 1 : 2 : Bot.Taste.OfPlace(option.Wall, 90f) < 0.5f ? 1 : 2;
    }

    /// <summary>True when a fixed wall stands opposite, close enough for a beam to close the way.</summary>
    private bool Lane(FVector wall, FVector normal)
    {
        World.ChargeWork(AiK.TraceWork);
        FVector way = new FVector(normal.X, normal.Y, 0f).SafeNormal();
        return World.Collision.LineCheck(out FCheckResult hit, Pawn, wall + way * BeamLaneMax, wall + way * 4f, default,
            SGadMultiMinesLauncher.WallTraceFlags) && !hit.bStartPenetrating && hit.Actor is not Mover && (hit.Location - wall).Size() > BeamLaneMin;
    }

    private bool Defensible(SObjectiveTrigger objective) => MercDefence.Defensible(World, objective);

    private bool OccupiedWall(FVector wall)
    {
        GatherKeepOuts();
        return KeptOut(wall);
    }

    /// <summary>Collects what a new trap keeps away from: traps (220 uu), objectives and stations (80 uu).</summary>
    private void GatherKeepOuts()
    {
        _trapKeepOuts.Clear();
        foreach (FVector trap in TrapPlaces()) _trapKeepOuts.Add((trap, 220f * 220f));
        foreach (SObjectiveTrigger terminal in World.Level.AllActors<SObjectiveTrigger>())
            _trapKeepOuts.Add((terminal.Location, 80f * 80f));
        foreach (SInfirmary station in World.Level.AllActors<SInfirmary>())
            _trapKeepOuts.Add((station.Location, 80f * 80f));
    }

    private bool KeptOut(FVector wall)
    {
        foreach ((FVector at, float rangeSquared) in _trapKeepOuts)
            if ((at - wall).SizeSquared() < rangeSquared) return true;
        return false;
    }
}
