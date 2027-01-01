using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Objectives;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>What the bots of one level share: the map's navigation, light and noise, the objectives and the teams' boards.</summary>
public sealed partial class AiWorld
{
    internal const ETraceFlags SightFlags = ETraceFlags.TRACE_World | ETraceFlags.TRACE_StopAtFirstHit;

    private readonly List<SSmokeEmitter> _smokes = new();
    private readonly List<SPAWNDEFENSE> _torches = new();
    private readonly List<SComputerObjectiveTrigger> _terminals = new();
    private readonly Dictionary<int, float>[] _badLinks = [new(), new()];
    private readonly HashSet<int>[] _badLinkSets = [new(), new()];
    private readonly Dictionary<int, float>[] _badEdges = [new(), new()];
    private readonly HashSet<int>[] _badEdgeSets = [new(), new()];
    private long _gatheredTick = -1;
    private readonly List<AiController> _bots = new();
    private readonly Dictionary<SComputerObjectiveTrigger, MercResponse> _responses = new();
    private readonly Dictionary<(Pawn Enemy, (int X, int Y, int Z) Cell), float> _patrolSeen = new();

    internal AiPatrolHistory Patrol { get; }
    /// <summary>Who answers an alarm: a bot or a person goes in, a bot covers the way out.</summary>
    private sealed record MercResponse(AiController? Primary, SBasePawn? Person, AiController? Cover, FVector Approach, float ReassignAt)
    {
        public bool Stands => Person is not null || AvailableForAlarm(Primary!);
    }


    internal (bool Assigned, bool Cover, FVector Approach) RespondTo(AiController bot, SComputerObjectiveTrigger terminal, float now)
    {
        if (bot.PlaysAlone(now)) return (true, false, default);
        // Simultaneous alerts split the team by objective. One alarm gets a responder and an exit guard.
        int alarms = 0;
        foreach (SComputerObjectiveTrigger t in _terminals)
            if (t.bTriggering && !IsTaken(t) && ++alarms > 1) return (true, false, default);

        // A person who goes for it is the one of the pair who goes in.
        SBasePawn? person = HumanAnswering(terminal, 1);
        if (!_responses.TryGetValue(terminal, out MercResponse? response) ||
            now >= response.ReassignAt || !ReferenceEquals(person, response.Person) || !response.Stands)
        {
            AiController? primary = null;
            AiController? cover = null;
            float first = float.MaxValue;
            float second = float.MaxValue;
            foreach (AiController mate in _bots)
            {
                if (!AvailableForAlarm(mate) || mate.PlaysAlone(now)) continue;
                FVector delta = mate.Pawn!.Location - terminal.Location;
                float score = (NavFollower.Horizontal(delta) + 2f * MathF.Abs(delta.Z)) / mate.Personality.Aggression;
                if (score < first)
                {
                    cover = primary;
                    second = first;
                    primary = mate;
                    first = score;
                }
                else if (score < second)
                {
                    cover = mate;
                    second = score;
                }
            }

            if (primary is null) return (true, false, default);
            response = person is not null ? new(null, person, primary, person.Location, now + 7f)
                : new(primary, null, cover, primary.Pawn!.Location, now + 7f);
            _responses[terminal] = response;
        }

        bool covering = ReferenceEquals(response.Cover, bot);
        return (covering || ReferenceEquals(response.Primary, bot), covering, response.Approach);
    }

    /// <summary>
    /// A terminal is being hacked and nobody else has it in hand: this merc is one of the pair that answers it, or no
    /// pair is named yet.
    /// </summary>
    internal bool NeededForAlarm(AiController bot, float now)
    {
        foreach (SComputerObjectiveTrigger t in _terminals)
        {
            if (!t.bTriggering || IsTaken(t)) continue;
            if (!_responses.TryGetValue(t, out MercResponse? r) || now >= r.ReassignAt || r.Cover is null ||
                ReferenceEquals(r.Primary, bot) || ReferenceEquals(r.Cover, bot) || !r.Stands) return true;
        }

        return false;
    }

    /// <summary>A charge is planted and no other merc bot on its feet, and not under a shock, is clearly nearer to it.</summary>
    internal bool NeededForBomb(AiController bot)
    {
        if (bot.Pawn is not { } pawn) return false;
        foreach (SBombTargetObjectiveTrigger bomb in Level.AllActors<SBombTargetObjectiveTrigger>())
        {
            if (bomb.bDeleteMe || !bomb.bActive || !bomb.bTriggering || IsHumanTarget(bomb, 1)) continue;
            FVector at = ChargeOn(bomb).Location;
            float mine = (at - pawn.Location).Size();
            bool left = false;
            foreach (AiController mate in _bots)
                left |= !ReferenceEquals(mate, bot) && AvailableForAlarm(mate) && mate.Pawn is not SBasePawn { bStickyShocking: true } && (at - mate.Pawn!.Location).Size() + AiK.BombNearerMargin < mine;
            if (!left) return true;
        }

        return false;
    }

    private static bool AvailableForAlarm(AiController bot) =>
        bot.Team == 1 && bot.Route is null && !bot.Held && !bot.Stopped &&
        bot.TeamPlay.Goal == TeamGoal.None && bot.Pawn is SPAWNDEFENSE { Health: > 0, bDeleteMe: false, bLyingOnGround: false, bSleeping: false } pawn &&
        ReferenceEquals(pawn, bot.Controller.Pawn);

    internal void ObserveApproach(Pawn enemy, FVector point, float now)
    {
        var key = (enemy, AiPatrolHistory.Cell(point));
        if (_patrolSeen.TryGetValue(key, out float lastSeen) && now - lastSeen < 14f)
        {
            _patrolSeen[key] = now;
            return;
        }

        _patrolSeen[key] = now;
        Patrol.Record(point);
    }

    internal IReadOnlyList<AiController> Bots => _bots;
    internal void RegisterBot(AiController bot) => _bots.Add(bot);

    /// <summary>The bot that plays <paramref name="controller"/>, or null (a person, or nobody).</summary>
    internal AiController? BotOf(Controller controller)
    {
        foreach (AiController bot in _bots)
            if (ReferenceEquals(bot.Controller, controller)) return bot;
        return null;
    }

    /// <summary>A bot says something to the people of its own side, for the team chat. Who has tapped it reads it too.</summary>
    public event Action<AiController, string>? Said;

    internal void Say(AiController bot, string line) => Said?.Invoke(bot, line);

    /// <summary>A bot leaves the round: what it held goes back and no other bot counts on it.</summary>
    public void Forget(AiController bot)
    {
        ArgumentNullException.ThrowIfNull(bot);
        if (_bots.Remove(bot)) bot.Retire();
    }

    public bool HasOrderRecipients(int team) => !FreeForAll && _bots.Exists(bot => bot.Team == team && bot.Route is null && !bot.Controller.bDeleteMe);

    public AiController? IssueOrder(SPlayerController player, int team, AiOrder order, FVector location)
    {
        if (FreeForAll || player.Pawn is not SBasePawn requester || team is < 0 or > 1) return null;
        var candidates = new List<(AiController Bot, float Cost)>();
        foreach (AiController bot in _bots)
        {
            if (bot.Team != team) continue;
            if (!bot.TeamPlay.CanTakeOrder(requester))
            {
                if (ReferenceEquals(bot.TeamPlay.OrderRequester, requester)) return null;
                continue;
            }

            float cost = (bot.Pawn!.Location - location).Size() / bot.Personality.Teamwork;
            if (ReferenceEquals(bot.TeamPlay.OrderRequester, requester)) cost *= .5f;
            if (cost < 5500f) candidates.Add((bot, cost));
        }

        candidates.Sort((a, b) => a.Cost != b.Cost ? a.Cost.CompareTo(b.Cost) : a.Bot.Index.CompareTo(b.Bot.Index));
        foreach (var candidate in candidates)
        {
            if (!candidate.Bot.TeamPlay.TryOrder(requester, order, location, Now)) continue;
            foreach (var other in candidates)
                if (other.Bot != candidate.Bot && ReferenceEquals(other.Bot.TeamPlay.OrderRequester, requester))
                    other.Bot.TeamPlay.CancelOrder(Now);
            return candidate.Bot;
        }

        return null;
    }

    public AiWorld(Level level, ICollisionWorld collision, NavGraph spyNav, NavGraph mercNav, AiLightField? light = null)
    {
        Level = level ?? throw new ArgumentNullException(nameof(level));
        Collision = collision ?? throw new ArgumentNullException(nameof(collision));
        SpyNav = spyNav ?? throw new ArgumentNullException(nameof(spyNav));
        MercNav = mercNav ?? throw new ArgumentNullException(nameof(mercNav));
        // The unknown field is shared by every world: this one gets its own, for its flares and its time.
        Light = light is null || ReferenceEquals(light, AiLightField.Unknown) ? new AiLightField([]) : light;
        Patrol = level.GetService<AiPatrolHistory>() ?? new AiPatrolHistory();
        Teams = [new AiTeamBoard(0), new AiTeamBoard(1)];
        Defence = new MercDefence(this);
        Match = new AiMatchState(level);
    }

    /// <summary>The clock, the objectives left and the lives, as the scoreboard shows them to everybody.</summary>
    public AiMatchState Match { get; }

    /// <summary>How the merc bots share out the objectives that are left (MercDefence.cs).</summary>
    public MercDefence Defence { get; }

    public Level Level { get; }

    public ICollisionWorld Collision { get; }

    public NavGraph SpyNav { get; }

    public NavGraph MercNav { get; }

    /// <summary>The map's light as the bots read it (a test may replace it, as with a dark field).</summary>
    public AiLightField Light { get; set; }

    public AiNoiseBoard Noise { get; } = new();

    /// <summary>The spies' (0) and mercs' (1) boards.</summary>
    public AiTeamBoard[] Teams { get; }

    public float Now => Level.TimeSeconds;

    /// <summary>The terminals of the level, in actor order.</summary>
    public IReadOnlyList<SComputerObjectiveTrigger> Terminals => _terminals;

    /// <summary>Smoke clouds alive this tick.</summary>
    public IReadOnlyList<SSmokeEmitter> Smokes => _smokes;

    /// <summary>
    /// Installs <paramref name="world"/> on its level: the MakeNoise listener and the HUD message tap over the level's
    /// objective net calls.
    /// </summary>
    public static void Install(AiWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        world.Level.SetService(world);
        world.Level.SetService<INoiseHearing>(world.Noise);
        IObjectiveNet inner = world.Level.GetService<IObjectiveNet>() ?? ObjectiveNetLocal.Instance;
        if (inner is not AiObjectiveTap)
        {
            world.Level.SetService<IObjectiveNet>(new AiObjectiveTap(inner, world));
        }
    }

    public static AiWorld? Of(Level level) => level?.GetService<AiWorld>();

    /// <summary>Refreshes the per-tick lists (smoke, torches, terminals, noises) once a tick.</summary>
    public void BeginTick()
    {
        if (_gatheredTick == Level.TickCount)
        {
            return;
        }

        _gatheredTick = Level.TickCount;
        StartBudget();
        for (int i = _bots.Count - 1; i >= 0; i--)
            if (_bots[i].Controller.bDeleteMe) Forget(_bots[i]);
        ReadSides();
        CountSides();
        Match.Refresh();
        FollowOpenings();
        FollowLiftDoors();
        HearAlarms();
        _smokes.Clear();
        foreach (SSmokeEmitter s in Level.DynamicActors<SSmokeEmitter>())
        {
            if (!s.bDeleteMe)
            {
                _smokes.Add(s);
            }
        }

        Light.Time = Level.TimeSeconds;
        Light.FollowSwitches();
        Light.FlareLine ??= LineOpen;
        Light.Flares.Clear();
        foreach (SFlareEmitter f in Level.DynamicActors<SFlareEmitter>())
        {
            if (!f.bDeleteMe && f.LightBrightness > 0f)
            {
                Light.Flares.Add(new AiLight(f.Location, f.Rotation, f.LightBrightness, f.LightHue, f.LightSaturation, f.LightRadius,
                    f.LightCone, (int)f.LightEffect, -1, OwnZoneOnly: false));
            }
        }

        _snares.Clear();
        foreach (SNoiseEmitter snare in Level.DynamicActors<SNoiseEmitter>())
        {
            if (!snare.bDeleteMe) _snares.Add(snare);
        }

        _torches.Clear();
        foreach (SPAWNDEFENSE m in Level.DynamicActors<SPAWNDEFENSE>())
        {
            if (!m.bDeleteMe && m.Health > 0 && m.Torche is { bDeleteMe: false } t && (t.bInUse || t.LightType != ELightType.LT_None))
            {
                _torches.Add(m);
            }
        }

        if (_terminals.Count == 0)
        {
            foreach (SComputerObjectiveTrigger t in Level.AllActors<SComputerObjectiveTrigger>())
            {
                _terminals.Add(t);
            }
        }

        // Who answered a hack that stopped answers it again when it goes on a moment later.
        foreach (SComputerObjectiveTrigger terminal in _terminals)
            if (!terminal.bTriggering && _responses.TryGetValue(terminal, out MercResponse? answered) && Now >= answered.ReassignAt)
                _responses.Remove(terminal);
        GatherTriggers();
        WatchTaken();
        WatchPs2();
        WatchPeople();
        Noise.Gather(Level);
        foreach (AiTeamBoard team in Teams)
        {
            team.Expire(Now);
        }
    }

    private readonly List<SNoiseEmitter> _snares = new();

    /// <summary>The spies' alarm snares on the walls now.</summary>
    public IReadOnlyList<SNoiseEmitter> Snares => _snares;

    private byte[]? _beyondMercs;
    private readonly List<int> _mercNear = new();

    /// <summary>
    /// No merc can walk up to this node of the spies' graph: a duct, a ledge, a pipe, a roof. Map knowledge, the same
    /// for the whole match.
    /// </summary>
    public bool BeyondMercs(int spyNode)
    {
        _beyondMercs ??= new byte[SpyNav.NodeCount];
        ref byte known = ref _beyondMercs[spyNode];
        if (known == 0)
        {
            MercNav.NodesNear(SpyNav.Node(spyNode).Floor, AiK.MercArmsReach, _mercNear);
            known = _mercNear.Count == 0 ? (byte)2 : (byte)1;
        }

        return known == 2;
    }

    public NavGraph NavFor(bool spy) => spy ? SpyNav : MercNav;

    private long _expansionsAtTick;
    private long _workCharged;
    private long _budgetTick = -1;

    /// <summary>A new tick has the whole budget, whether or not <see cref="BeginTick"/> has run yet.</summary>
    private void StartBudget()
    {
        if (_budgetTick == Level.TickCount) return;
        _budgetTick = Level.TickCount;
        _expansionsAtTick = NavGraph.ExpandedHere;
        _workCharged = 0;
    }

    /// <summary>
    /// True once the bots' heavy work of this tick has used the tick's budget (<see cref="AiK.TickWorkBudget"/>):
    /// the graph nodes their searches expanded, plus what the jobs that trace a lot charged
    /// (<see cref="ChargeWork"/>). A job that can wait a tick asks first and waits when it is spent: a route plan,
    /// a step of a merc's search for a mine wall or a grenade arc, a spy's scan of the other objectives. Counted in
    /// work done, not time, so a match plays the same on any machine; bots tick in a fixed order, so the same bots
    /// wait every time.
    /// </summary>
    public bool BudgetSpent
    {
        get
        {
            StartBudget();
            return NavGraph.ExpandedHere - _expansionsAtTick + _workCharged >= AiK.TickWorkBudget;
        }
    }

    /// <summary>Counts work that is not a graph search against the tick's budget, in graph nodes (<see cref="AiK.TraceWork"/>).</summary>
    public void ChargeWork(int nodes)
    {
        StartBudget();
        _workCharged += nodes;
    }

    private readonly float[]?[] _sweeps = new float[]?[2];

    /// <summary>Room for one cost per node of the side's graph. Everybody uses the same: read it before anybody else can sweep.</summary>
    internal float[] SweepRoom(bool spy) => _sweeps[spy ? 0 : 1] ??= new float[NavFor(spy).NodeCount];

    private readonly Stack<NavGraph.PathSearch>[] _freeSearches = [new(), new()];
    private readonly int[] _searchesOut = new int[2];

    /// <summary>
    /// A search for a route planned over several ticks (<see cref="NavFollower.BeginGoal"/>), or null while the side
    /// has <see cref="AiK.PathSearches"/> out. Hand it back with <see cref="ReturnSearch"/>.
    /// </summary>
    public NavGraph.PathSearch? RentSearch(bool spy)
    {
        int side = spy ? 0 : 1;
        if (_freeSearches[side].TryPop(out NavGraph.PathSearch? search))
        {
            _searchesOut[side]++;
            return search;
        }

        if (_searchesOut[side] >= AiK.PathSearches)
        {
            return null;
        }

        _searchesOut[side]++;
        return new NavGraph.PathSearch();
    }

    public void ReturnSearch(bool spy, NavGraph.PathSearch search)
    {
        ArgumentNullException.ThrowIfNull(search);
        int side = spy ? 0 : 1;
        _searchesOut[side]--;
        _freeSearches[side].Push(search);
    }

    // ---- lines ------------------------------------------------------------------------------------------------

    /// <summary>True when the line from <paramref name="a"/> to <paramref name="b"/> hits no level geometry or mover.</summary>
    public bool LineOpen(FVector a, FVector b) => !Collision.LineCheck(out _, null, b, a, default, SightFlags);

    /// <summary>True when something solid is under <paramref name="at"/> within <paramref name="depth"/>.</summary>
    public bool FloorWithin(FVector at, float depth) => Collision.LineCheck(out _, NavBuilder.CollisionProbe,
        at - new FVector(0f, 0f, depth), at, default, FloorFlags) || !LineOpen(at, at - new FVector(0f, 0f, depth));

    /// <summary>What a body stands on. Some floors stop no look.</summary>
    private const ETraceFlags FloorFlags = ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry |
        ETraceFlags.TRACE_Volumes | ETraceFlags.TRACE_Others;

    /// <summary>True when the floor goes on, a step up or down at most, for <paramref name="length"/> in a straight line.</summary>
    public bool FloorAlong(FVector feet, int yaw, float length)
    {
        FVector way = new FRotator(0, yaw, 0).Vector();
        for (float d = 60f; d <= length; d += 60f)
        {
            if (!FloorWithin(feet + way * d + new FVector(0f, 0f, 60f), 220f)) return false;
        }

        return true;
    }

    /// <summary>
    /// True when nothing of the level, doors as they stand now included, is between two neighbouring floors: a box
    /// from the knee to the chest of a standing merc, slimmer than he is.
    /// </summary>
    public bool BodyFits(FVector floorA, FVector floorB) => !Collision.LineCheck(out _, null,
        floorB + new FVector(0f, 0f, 95f), floorA + new FVector(0f, 0f, 95f), new FVector(14f, 14f, 45f), SightFlags);

    /// <summary>True when the segment passes through a smoke cloud (a sphere of RadiusEffect round the emitter).</summary>
    public bool SmokeBetween(FVector a, FVector b)
    {
        if (OpenScct.Game.Equipment.ResponsiveSmokeWorld.IsEnabled(Level))
            return OpenScct.Game.Equipment.ResponsiveSmokeWorld.For(Level).SmokeBetween(a, b);
        foreach (SSmokeEmitter s in _smokes)
        {
            float r = s.RadiusEffect > 0f ? s.RadiusEffect : AiK.SmokeRadius;
            if (SegmentSphere(a, b, s.Location, r))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when <paramref name="p"/> is inside a smoke cloud.</summary>
    public bool InSmoke(FVector p, float extra = 0f)
    {
        if (OpenScct.Game.Equipment.ResponsiveSmokeWorld.IsEnabled(Level))
            return OpenScct.Game.Equipment.ResponsiveSmokeWorld.For(Level).InSmoke(p, extra);
        foreach (SSmokeEmitter s in _smokes)
        {
            float r = (s.RadiusEffect > 0f ? s.RadiusEffect : AiK.SmokeRadius) + extra;
            if (FVector.DistSquared(p, s.Location) <= r * r)
            {
                return true;
            }
        }

        return false;
    }

    private static bool SegmentSphere(FVector a, FVector b, FVector c, float r)
    {
        FVector d = b - a;
        float len2 = d.SizeSquared();
        float t = len2 > 0f ? SvmMath.Clamp(((c - a) | d) / len2, 0f, 1f) : 0f;
        return FVector.DistSquared(a + d * t, c) <= r * r;
    }

    // ---- light ------------------------------------------------------------------------------------------------

    private readonly List<(FVector Location, FRotator Aim, bool Clear)> _torchPoses = [];

    /// <summary>
    /// The light level on <paramref name="target"/> as seen from <paramref name="eye"/>, as the screen lights it: the
    /// map's lights and spot shadow lights by the actor lighting rules (<see cref="AiLightField"/>), plus every other
    /// merc torch that is on (a spot shadow light, its line open), all under the same saturation.
    /// </summary>
    public float LightOn(Pawn target, FVector eye)
    {
        ArgumentNullException.ThrowIfNull(target);
        return LightAt(target.Location, target.CollisionRadius + target.CollisionHeight * 0.5f, eye, target);
    }

    /// <summary>The same light rule at a hypothetical body position, for inspecting a search location.</summary>
    public float LightAt(FVector point, float radius, FVector eye, Pawn? self = null)
    {
        _torchPoses.Clear();
        foreach (SPAWNDEFENSE m in _torches)
        {
            if (!ReferenceEquals(m, self))
            {
                FVector torch = AiSight.Eye(m);
                FRotator aim = m.Controller?.Rotation ?? m.Rotation;
                // The line costs far more than the cone, so only a torch that reaches the point is traced.
                bool reaches = AiLightField.TorchTerm(torch, aim, point, null, clear: true) != default;
                _torchPoses.Add((torch, aim, reaches && LineOpen(torch, point)));
            }
        }

        return Light.LevelAt(point, radius, eye, _torchPoses);
    }

    /// <summary>The light around a floor point (for hiding spots); the unknown level without light data.</summary>
    public float LightAround(FVector floor) => Light.LevelAround(floor + new FVector(0f, 0f, AiK.SpyCrouchHeight), AiK.PawnRadius);

    /// <summary>The light burning flares throw on a body at this floor point.</summary>
    public float FlareLight(FVector floor) => Light.FlareLevel(floor + new FVector(0f, 0f, AiK.SpyCrouchHeight));

    // ---- objectives -------------------------------------------------------------------------------------------

    /// <summary>
    /// True when the terminal is taken (hacked screen, or its objective taken), or was never one to take: the console of a
    /// PS2 vial or modem target.
    /// </summary>
    public bool IsTaken(SComputerObjectiveTrigger terminal)
    {
        ArgumentNullException.ThrowIfNull(terminal);
        if (terminal.bDeleteMe || terminal.SkinState == SComputerObjectiveTrigger.SKIN_Hacked ||
            terminal is { bPS2Objective: true, Ps2IsProxy: true, bActive: false, bTriggering: false })
        {
            return true;
        }

        foreach (SObjective o in Level.AllActors<SObjective>())
        {
            if (o.ObjectiveTaken && o.Triggers.Contains(terminal))
            {
                return true;
            }
        }

        return false;
    }

    // ---- links that failed ------------------------------------------------------------------------------------

    /// <summary>Leaves link <paramref name="link"/> of the side's graph out of plans for <see cref="AiK.BadLinkSeconds"/>.</summary>
    public void MarkBadLink(bool spy, int link)
    {
        if (link < 0)
        {
            return;
        }

        int side = spy ? 0 : 1;
        _badLinks[side][link] = Now + AiK.BadLinkSeconds;
        if (_badLinkSets[side].Add(link)) BadRevision++;
    }

    /// <summary>The links of the side's graph that are left out now.</summary>
    public IReadOnlySet<int> BadLinks(bool spy)
    {
        int side = spy ? 0 : 1;
        return Expire(_badLinkSets[side], _badLinks[side]);
    }

    // ---- edges that are shut (closed doors, movers, places a walker stuck at twice) -----------------------------

    /// <summary>Leaves edges <paramref name="edges"/> of the side's graph out of plans for <see cref="AiK.BlockedEdgeSeconds"/>.</summary>
    public void MarkBadEdges(bool spy, IReadOnlyList<int> edges)
    {
        ArgumentNullException.ThrowIfNull(edges);
        int side = spy ? 0 : 1;
        foreach (int e in edges)
        {
            // Shut for good (a way the side cannot open, a lift's shaft) stays shut for good.
            if (_badEdges[side].TryGetValue(e, out float until) && float.IsPositiveInfinity(until)) continue;
            _badEdges[side][e] = Now + AiK.BlockedEdgeSeconds;
            if (_badEdgeSets[side].Add(e)) BadRevision++;
        }
    }

    private readonly Dictionary<Mover, List<int>>[] _shutWith = [new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance)];
    private readonly List<Mover> _opened = new();

    /// <summary>The edges across this place were shut because of <paramref name="door"/>: they come back when it opens.</summary>
    internal void ShutWith(bool spy, Mover door, float floorZ, FVector center, FVector normal)
    {
        FVector along = new FVector(-normal.Y, normal.X, 0f) * AiK.DoorBlockHalfWidth;
        var edges = new List<int>();
        NavFor(spy).EdgesAcross(center - along, center + along, floorZ, 60f, edges, new FVector(normal.X, normal.Y, 0f));
        _shutWith[spy ? 0 : 1][door] = edges;
    }

    private void ReopenWithDoors(int side)
    {
        if (_shutWith[side].Count == 0 || SensorDoors(side == 0) is not { } doors) return;
        _opened.Clear();
        foreach ((Mover door, List<int> edges) in _shutWith[side])
        {
            if (doors.Of(door) is not { IsShut: false }) continue;
            _opened.Add(door);
            foreach (int e in edges)
                if (_badEdges[side].TryGetValue(e, out float until) && !float.IsPositiveInfinity(until)) _badEdges[side][e] = Now - 1f;
        }

        foreach (Mover door in _opened) _shutWith[side].Remove(door);
    }

    /// <summary>The edges of the side's graph that are left out now.</summary>
    public IReadOnlySet<int> BadEdges(bool spy)
    {
        int side = spy ? 0 : 1;
        ReopenWithDoors(side);
        return WithSensorDoors(side, Expire(_badEdgeSets[side], _badEdges[side]));
    }

    /// <summary>
    /// Changes whenever a link or edge is shut or opens again (either side): a search result stays valid for its
    /// start while this is unchanged.
    /// </summary>
    public int BadRevision { get; private set; }

    private HashSet<int> Expire(HashSet<int> set, Dictionary<int, float> until)
    {
        if (set.Count > 0)
        {
            _expired.Clear();
            foreach (int k in set)
            {
                if (until.TryGetValue(k, out float t) && t < Now)
                {
                    _expired.Add(k);
                }
            }

            foreach (int k in _expired)
            {
                set.Remove(k);
                until.Remove(k);
                BadRevision++;
            }
        }

        return set;
    }

    private readonly List<int> _expired = new();
}

/// <summary>A team's shared knowledge: callouts of enemy positions, and claims on objectives and posts.</summary>
public sealed class AiTeamBoard
{
    private readonly List<Callout> _callouts = new();
    private readonly Dictionary<Actor, object> _claims = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, (FVector At, float Until)> _searchClaims = new(ReferenceEqualityComparer.Instance);

    public AiTeamBoard(int team)
    {
        Team = team;
    }

    public int Team { get; }

    internal AiSpyPlays Plays { get; } = new();

    /// <summary>What the bots of this side have asked for lately.</summary>
    internal AiRequestBoard Requests { get; } = new();

    /// <summary>False where everyone plays for himself: nothing is called and no claim counts.</summary>
    public bool Shared { get; internal set; } = true;

    private readonly Dictionary<SComputerObjectiveTrigger, (AiController Lead, AiController Helper, FVector Screen, float HoldUntil, float Expires)> _smokePlays = new();

    internal bool ReserveSmoke(SComputerObjectiveTrigger target, AiController lead, AiController helper, FVector screen, float now)
    {
        if (_smokePlays.TryGetValue(target, out var play) && now < play.Expires) return false;
        _smokePlays[target] = (lead, helper, screen, now + 4.5f, now + 12f);
        return true;
    }

    internal bool AwaitSmoke(SComputerObjectiveTrigger target, AiController lead, float now)
    {
        return _smokePlays.TryGetValue(target, out var play) && ReferenceEquals(lead, play.Lead) &&
            now < play.HoldUntil && !play.Helper.World.InSmoke(play.Screen, 30f) &&
            play.Helper.Pawn is { Health: > 0, bLyingOnGround: false } && !play.Helper.Stopped && !play.Helper.Held;
    }

    internal void CancelSmoke(SComputerObjectiveTrigger target, AiController helper)
    {
        if (_smokePlays.TryGetValue(target, out var play) && ReferenceEquals(helper, play.Helper))
            _smokePlays.Remove(target);
    }
    private readonly Dictionary<SComputerObjectiveTrigger, (AiController Owner, float Until)> _objectiveFrags = new();

    internal bool ObjectiveFragReserved(SComputerObjectiveTrigger alarm, AiController bot, float now) =>
        _objectiveFrags.TryGetValue(alarm, out var frag) && !ReferenceEquals(bot, frag.Owner) && now < frag.Until;

    internal bool ReserveObjectiveFrag(SComputerObjectiveTrigger alarm, AiController bot, float now)
    {
        if (ObjectiveFragReserved(alarm, bot, now)) return false;
        _objectiveFrags[alarm] = (bot, now + 4.5f);
        return true;
    }

    /// <summary>An enemy position a teammate saw or heard.</summary>
    public readonly record struct Callout(Pawn Enemy, FVector Position, float Time, object From);

    public IReadOnlyList<Callout> Callouts => _callouts;

    /// <summary>A called position: where a player would say he is, to the nearest <see cref="AiK.CalloutGrid"/> uu.</summary>
    private static FVector Rough(FVector p) => new(MathF.Round(p.X / AiK.CalloutGrid) * AiK.CalloutGrid,
        MathF.Round(p.Y / AiK.CalloutGrid) * AiK.CalloutGrid, p.Z);

    public void Call(Pawn enemy, FVector position, float time, object from)
    {
        if (!Shared) return;
        for (int i = 0; i < _callouts.Count; i++)
        {
            if (ReferenceEquals(_callouts[i].Enemy, enemy))
            {
                // A callout is a few words, not a live feed: one per enemy every 1.5 s.
                if (time - _callouts[i].Time >= AiK.CalloutSeconds || time < _callouts[i].Time)
                {
                    _callouts[i] = new Callout(enemy, Rough(position), time, from);
                }

                return;
            }
        }

        _callouts.Add(new Callout(enemy, Rough(position), time, from));
    }

    public void Expire(float now)
    {
        for (int i = _callouts.Count - 1; i >= 0; i--)
        {
            Callout c = _callouts[i];
            if (now - c.Time > 10f)
            {
                _callouts.RemoveAt(i);
            }
        }
    }

    /// <summary>Claims <paramref name="target"/> (an objective or post) for <paramref name="owner"/>; false when another holds it.</summary>
    public bool Claim(Actor target, object owner)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!Shared) return true;
        if (_claims.TryGetValue(target, out object? holder) && !ReferenceEquals(holder, owner))
        {
            return false;
        }

        _claims[target] = owner;
        return true;
    }

    /// <summary>The objectives the people of this side see to themselves (<see cref="AiWorld.IsHumanTarget"/>).</summary>
    internal HashSet<Actor> PeopleSeeTo { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Another bot holds <paramref name="target"/>, or a person of this side is at it.</summary>
    public bool IsClaimedByOther(Actor target, object owner) =>
        Shared && (PeopleSeeTo.Contains(target) || _claims.TryGetValue(target, out object? holder) && !ReferenceEquals(holder, owner));

    // ---- what was said in the team chat ---------------------------------------------------------------------------

    private readonly List<(Pawn Enemy, string Place, float Time)> _told = new();

    internal bool MayTalk(float now) => _told.Count == 0 || now - _told[^1].Time >= AiK.TalkTeamSeconds || now < _told[^1].Time;

    internal bool IsNews(Pawn enemy, float now)
    {
        foreach (var line in _told)
            if (ReferenceEquals(line.Enemy, enemy) && now - line.Time < AiK.TalkSameEnemySeconds) return false;
        return true;
    }

    /// <summary>Notes a line about <paramref name="enemy"/> at <paramref name="place"/>; false when the side has just read that place.</summary>
    internal bool Tell(Pawn enemy, string place, float now)
    {
        _told.RemoveAll(line => now - line.Time >= AiK.TalkSamePlaceSeconds || now < line.Time);
        foreach (var line in _told)
            if (line.Place == place) return false;
        _told.Add((enemy, place, now));
        return true;
    }

    public void ClaimSearch(FVector at, object owner, float now) => _searchClaims[owner] = (at, now + 2f);

    public bool SearchClaimedByOther(FVector at, object owner, float now)
    {
        if (!Shared) return false;
        foreach (KeyValuePair<object, (FVector At, float Until)> claim in _searchClaims)
        {
            if (!ReferenceEquals(claim.Key, owner) && claim.Value.Until > now &&
                (claim.Value.At - at).SizeSquared() < 240f * 240f)
            {
                return true;
            }
        }

        return false;
    }

    public void ReleaseSearch(object owner) => _searchClaims.Remove(owner);

    /// <summary>Releases every claim of <paramref name="owner"/>.</summary>
    public void Release(object owner)
    {
        ReleaseSearch(owner);
        _released.Clear();
        foreach (KeyValuePair<Actor, object> kv in _claims)
        {
            if (ReferenceEquals(kv.Value, owner))
            {
                _released.Add(kv.Key);
            }
        }

        foreach (Actor a in _released)
        {
            _claims.Remove(a);
        }
    }

    private readonly List<Actor> _released = new();
}

/// <summary>
/// The level's objective net calls, watched for the one HUD message that tells a merc bot something it does not learn
/// elsewhere: the warning that a switch is being hacked, which names the place. The other messages (terminals, disks,
/// charges) say what the objective markers show all the time, which the bots read there. Everything goes on to the real
/// implementation unchanged.
/// </summary>
public sealed class AiObjectiveTap : IObjectiveNet
{
    private readonly IObjectiveNet _inner;
    private readonly AiWorld _world;

    public AiObjectiveTap(IObjectiveNet inner, AiWorld world)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _world = world ?? throw new ArgumentNullException(nameof(world));
    }

    public void AddRemoveObjectiveOnClientHud(SObjective Objective, bool Add) => _inner.AddRemoveObjectiveOnClientHud(Objective, Add);

    public void AddRemoveObjectiveForRadar(SObjectiveTrigger Trigger, bool bAdd) => _inner.AddRemoveObjectiveForRadar(Trigger, bAdd);

    public void AddRemoveActorOnClientHud(STriggerInteraction Interaction, SPlayerController? Instigator, bool Add) =>
        _inner.AddRemoveActorOnClientHud(Interaction, Instigator, Add);

    public void SetFlagCarrier(SFlag Flag, bool taken) => _inner.SetFlagCarrier(Flag, taken);

    public void AddObjetOnClient(SInteractionManager Manager, SInteractObject? Obj, int i) => _inner.AddObjetOnClient(Manager, Obj, i);

    public void RemoveInteractionObjOnClient(SInteractionManager Manager, SInteractObject? Object) =>
        _inner.RemoveInteractionObjOnClient(Manager, Object);

    public void ReceiveLocalizedMessage(PlayerController Receiver, int Switch, Actor? OptionalObject)
    {
        if (Switch == K.MsgWarnHacking && OptionalObject is not null && _world.BotOf(Receiver) is { } bot)
        {
            bot.HudAlert(OptionalObject.Location);
            _world.RaiseAlarm(OptionalObject, OptionalObject.Location);
        }

        _inner.ReceiveLocalizedMessage(Receiver, Switch, OptionalObject);
    }
}
