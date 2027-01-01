using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// Defending as a team of players does: the objectives that are left are shared out (MercDefence), each merc mines
// the ones of its sector first, then patrols between them, stopping at a post beside each and watching a long sight
// line through the rifle's scope now and then. The scope is also raised on a spy seen far off.
public sealed partial class MercAi
{
    private static readonly Name NameScope = new("s_Binoculars_Def");

    private readonly List<SObjectiveTrigger> _sector = new();
    private readonly List<SObjectiveTrigger> _candidates = new();
    private readonly Dictionary<SObjectiveTrigger, float> _visited = new(ReferenceEqualityComparer.Instance);
    private float _sectorAt = -100f;
    private SObjectiveTrigger? _lastPost;
    private bool _postReached;
    private int _watchYaw = -1;
    private float _scopeFrom;
    private float _scopeTo;
    private float _scopeWantAt = -1f;
    private float _scopeShotAt = -10f;

    /// <summary>Shots fired through the scope.</summary>
    public int ScopedShots { get; private set; }

    /// <summary>Guard posts reached (a stop of the patrol).</summary>
    public int PostsReached { get; private set; }

    /// <summary>Where the post is that he guards or walks to (tests).</summary>
    internal FVector? PostFloor => _post is null ? null : _postFloor;

    /// <summary>True when the brain asked for the scope at <paramref name="now"/> (this tick's plan); the controller presses the key.</summary>
    public bool WantsScope(float now) => _scopeWantAt == now;

    /// <summary>The scope is up and zoomed (the raise clip has ended).</summary>
    private bool Scoped =>
        Pc.bBinocularVision && Pc.GetStateName() == NameScope && Pc.FovAngle <= Equipment.K.ScopeFov1 + 1f;

    private bool CanSnipe => Difficulty.UsesGadgets && Pawn.MyWeapon is SWeaponDefense { bCanSnipe: true };

    /// <summary>The range a spy is shot at: with a scope to raise, as far as it reaches.</summary>
    private float EngageRange => CanSnipe ? AiK.MercScopeRange : AiK.MercEngageRange;

    private void RefreshSector(float now)
    {
        if (now - _sectorAt < 1f && now >= _sectorAt)
        {
            return;
        }

        _sectorAt = now;
        _sector.Clear();
        _sector.AddRange(World.Defence.Sector(Pawn, now));
    }

    /// <summary>
    /// A spy he sees, made out or not, or has good reason to think close by: no time for gadgets that need his hands and
    /// his eyes on a wall. A mine or a detector on its way to a wall waits until that is cleared up. Only one he sees, or a
    /// hit (<paramref name="sure"/>), takes him off the setup itself: a hunch does not send him away from his objectives.
    /// </summary>
    internal bool SpyAbout(float now, bool sure = false)
    {
        if (now - Bot.HurtAt < 5f) return true;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Pose is { Alive: false }) continue;
            float d2 = (c.Position - Pawn.Location).SizeSquared();
            if (c.Visible ? d2 < AiK.PlantSightRange * AiK.PlantSightRange
                : !sure && c.Confidence >= AiK.PlantDoubt && d2 < AiK.PlantDoubtRange * AiK.PlantDoubtRange) return true;
        }

        return false;
    }

    private float _setupAt = -100f;
    private bool _setup;

    /// <summary>
    /// The merc still owes its sector mines: it carries one it may place and an objective of the sector lacks its
    /// traps (one it stopped at within the last 45 s without managing counts as tried). While this holds the merc
    /// walks straight from objective to objective, places without the usual pauses and is not drawn off by noises
    /// or callouts, so the traps are down before the spies arrive.
    /// </summary>
    private bool SettingUp(float now)
    {
        if (SpyAbout(now, sure: true)) return false;
        if (now - _setupAt < 1f && now >= _setupAt)
        {
            return _setup;
        }

        _setupAt = now;
        _setup = false;
        if (World.FreeForAll || !CanTrap())
        {
            return false;
        }

        RefreshSector(now);
        foreach (SObjectiveTrigger t in _sector)
        {
            if (Defensible(t) && NeedsTrap(t) &&
                (ReferenceEquals(t, _post) || !_visited.TryGetValue(t, out float at) || now - at > 45f))
            {
                _setup = true;
                break;
            }
        }

        return _setup;
    }

    /// <summary>
    /// A spy this merc does not see, away from the objectives it defends, with another merc nearer: that one goes.
    /// Without this one callout or noise drew the whole team to the same spot and left the other objectives open.
    /// </summary>
    private bool LeftToMate(AiContact contact, float now)
    {
        if (World.FreeForAll || contact.Visible || Bot.PlaysAlone(now) || now - Bot.HurtAt < 3f)
        {
            return false;
        }

        float mine = (contact.Position - Pawn.Location).Size();
        if (mine < AiK.MercOwnGround)
        {
            return false;
        }

        RefreshSector(now);
        foreach (SObjectiveTrigger t in _sector)
        {
            if ((t.Location - contact.Position).Size() < AiK.MercSectorReach)
            {
                return false;
            }
        }

        return MateNearerTo(contact.Position);
    }

    private void Guard(float now, ref AiPlan plan)
    {
        if (World.FreeForAll)
        {
            Roam(now, ref plan);
            return;
        }

        RefreshSector(now);
        if (ReturnDisk(now, ref plan) || DefendWithTrap(now, ref plan)) return;
        HoldForReturn(now);
        // This objective has its traps and another still lacks them: on to that one now.
        if (_post is not null && _postReached && SettingUp(now) && !NeedsTrap(_post))
        {
            _postUntil = MathF.Min(_postUntil, now);
        }

        if ((_post is null && now >= _postUntil) ||
            (_post is not null && (!Defensible(_post) || now > _postUntil || (_sector.Count > 0 && !_sector.Contains(_post)))))
        {
            PickPost(now);
        }

        if (_post is null)
        {
            LookRound(now, ref plan, Pawn.Location + Pawn.Rotation.Vector() * 500f);
            return;
        }

        if (GoToCameraSpot(now, ref plan)) return;
        if ((Feet - _postFloor).Size() > 60f)
        {
            if (!MoveTo(_postFloor, now, ref plan, sneak: false, penalty: SettingUp(now) ? null : (_patrolWay ??= PatrolCost)))
            {
                // Another post, but not a full pick every tick while the plan keeps failing.
                _postUntil = MathF.Min(_postUntil, now + 1f);
            }

            return;
        }

        if (!_postReached)
        {
            ArrivePost(now);
        }

        if (_watchYaw >= 0 && now >= _scopeFrom && now < _scopeTo && now - Bot.HurtAt > 3f)
        {
            // Overwatch: the scope along the longest open line from the post, swept a few degrees each way.
            _scopeWantAt = now;
            plan.Keys = default;
            plan.MoveYaw = null;
            plan.Yaw = (_watchYaw + (int)(SvmMath.Sin((now - _scopeFrom) * 0.9f) * 1100f)) & 0xFFFF;
            plan.Pitch = 0;
            plan.Tolerance = 65536;
            return;
        }

        WatchLines(now, _post.Location, ref plan);
        OpenCameras(now, ref plan);
    }

    private readonly List<int> _watchYaws = new();
    private int _watchIndex;

    /// <summary>
    /// The ways in to watch from the post: the three longest open lines round it at eye height, at least 45 degrees
    /// apart (a corridor, a doorway, the open side of a hall), found once on arrival.
    /// </summary>
    private void FindWatchLines()
    {
        _watchYaws.Clear();
        _watchIndex = 0;
        FVector eye = AiSight.Eye(Pawn);
        Span<float> open = stackalloc float[16];
        for (int i = 0; i < 16; i++)
        {
            FVector direction = new FRotator(0, i * 4096, 0).Vector();
            open[i] = World.LineOpen(eye, eye + direction * 2400f) ? 2400f :
                World.LineOpen(eye, eye + direction * 1400f) ? 1400f :
                World.LineOpen(eye, eye + direction * AiK.WatchLineMin) ? AiK.WatchLineMin : 0f;
        }

        for (int pick = 0; pick < 3; pick++)
        {
            int best = -1;
            for (int i = 0; i < 16; i++)
            {
                if (open[i] < AiK.WatchLineMin || (best >= 0 && open[i] <= open[best])) continue;
                bool apart = true;
                foreach (int yaw in _watchYaws)
                {
                    if (NavFollower.YawError(yaw, i * 4096) < 8192) apart = false;
                }

                if (apart) best = i;
            }

            if (best < 0) break;
            _watchYaws.Add(best * 4096);
            open[best] = 0f;
        }
    }

    /// <summary>
    /// At the post the merc looks down the ways in, one after another, with a glance at the objective now and then.
    /// It used to look at the objective or directly away from it at random, which left the side approaches unwatched.
    /// </summary>
    private void WatchLines(float now, FVector focus, ref AiPlan plan)
    {
        if (_watchYaws.Count == 0)
        {
            LookRound(now, ref plan, focus);
            return;
        }

        if (now >= _lookAt)
        {
            _lookAt = now + (2f + Bot.Random.FRand() * 2f) * Bot.Personality.Tempo;
            if (Bot.Random.FRand() < 0.2f)
            {
                _lookYaw = NavFollower.YawTo(Pawn.Location, focus) & 0xFFFF;
            }
            else
            {
                _watchIndex = (_watchIndex + 1) % _watchYaws.Count;
                _lookYaw = (_watchYaws[_watchIndex] + (int)(Bot.Random.RandRange(-1f, 1f) * 1500f)) & 0xFFFF;
            }
        }

        plan.Yaw = _lookYaw;
        plan.Pitch = 0;
        plan.Tolerance = 65536;
    }

    /// <summary>
    /// At the post: the stop of the patrol starts here (shorter with other objectives to walk on to), an objective
    /// without its traps is mined at once, and with a long open line the scope is planned for a few seconds of the stop.
    /// </summary>
    private void ArrivePost(float now)
    {
        _postReached = true;
        PostsReached++;
        _visited[_post!] = now;
        _lastPost = _post;
        float stay = (_candidates.Count > 1 ? 7f + Bot.Random.FRand() * 8f : 12f + Bot.Random.FRand() * 18f) * Bot.Personality.Patience * HoldFactor;
        // Ahead on the clock he stays longer, behind he is soon on his way again.
        stay *= 1f + (0.5f * Holding) - (0.35f * Hunting);
        if (CanTrap() && NeedsTrap(_post!))
        {
            _trapNext = MathF.Min(_trapNext, now);
        }

        _watchYaw = -1;
        FindWatchLines();
        // No overwatch with a spy believed close: the scoped view is narrow and a scoped merc can be grabbed.
        bool spyClose = false;
        foreach (AiContact known in Bot.Memory.Contacts)
        {
            if (known.Confidence > 0.3f && (known.Position - Pawn.Location).Size() < AiK.ScopeSafeRange) spyClose = true;
        }

        if (CanSnipe && !spyClose && Bot.Random.FRand() < Bot.Utility)
        {
            FVector eye = AiSight.Eye(Pawn);
            float best = 0f;
            int first = Bot.Random.Rand(16);
            for (int k = 0; k < 16; k++)
            {
                int i = (first + k) & 15;
                FVector direction = new FRotator(0, i * 4096, 0).Vector();
                float open = World.LineOpen(eye, eye + direction * 3400f) ? 3400f :
                    World.LineOpen(eye, eye + direction * 2600f) ? 2600f :
                    World.LineOpen(eye, eye + direction * AiK.OverwatchRange) ? AiK.OverwatchRange : 0f;
                if (open > best)
                {
                    best = open;
                    _watchYaw = i * 4096;
                }
            }

            if (_watchYaw >= 0)
            {
                _scopeFrom = now + 1.5f + Bot.Random.FRand() * 3f;
                _scopeTo = _scopeFrom + 4f + Bot.Random.FRand() * 3f;
                stay = MathF.Max(stay, _scopeTo - now + 1f);
            }
        }

        _postUntil = now + stay;
        if (SettingUp(now))
        {
            // No overwatch and no long stop while mines are owed: a few seconds to find a wall here, then on.
            _watchYaw = -1;
            _postUntil = now + 6f;
        }
    }

    /// <summary>
    /// The next stop: among the objectives of the sector (all that are left when the bot has none), first the nearest
    /// one still missing its traps while the bot carries one, then the one left alone the longest, not the one just
    /// left. A post a team mate holds is avoided, with teamwork.
    /// </summary>
    private void PickPost(float now)
    {
        // The sweep is under way: the pick is made when it ends, and nothing changes until then.
        if (WholeGraphCosts() is not { } costs)
        {
            return;
        }

        _patrolLeg++;
        DropCameraSpot();

        World.Teams[1].Release(Bot);
        _post = null;
        _postReached = false;
        _watchYaw = -1;
        SObjectiveTrigger? best = null;
        FVector bestPost = default;
        float bestScore = float.MaxValue;
        _candidates.Clear();
        foreach (SObjectiveTrigger t in _sector)
        {
            if (Defensible(t)) _candidates.Add(t);
        }

        if (_candidates.Count == 0)
        {
            foreach (SObjectiveTrigger t in World.Level.AllActors<SObjectiveTrigger>())
            {
                if (Defensible(t)) _candidates.Add(t);
            }
        }

        bool canTrap = CanTrap();
        foreach (SObjectiveTrigger t in _candidates)
        {
            if (!GuardSpot(t, out FVector spot) || !GuardPost(spot, costs, out FVector post))
            {
                // No place to stand by it: it counts as tried. Else its missing traps cut every stop elsewhere short
                // and the merc runs up and down the one post he has.
                _visited[t] = now;
                continue;
            }

            float distance = (t.Location - Pawn.Location).Size();
            float since = _visited.TryGetValue(t, out float at) ? now - at : 600f;
            // A stop there within the last 45 s already tried its walls: the patrol goes on rather than waiting at an
            // objective no trap can be put by.
            float score = canTrap && since > 45f && NeedsTrap(t)
                ? distance * 0.3f - 20000f
                : distance * 0.25f - MathF.Min(since, 120f) * 40f + Bot.Random.FRand() * 400f +
                    PatrolTaste.Of(((int)t.Location.X * 31) ^ (int)t.Location.Y) * PatrolPostTaste -
                    World.Patrol.Interest(post) * 180f * Bot.Personality.Curiosity;
            if (_candidates.Count > 1 && ReferenceEquals(t, _lastPost))
            {
                // One who likes to hold a place goes back to it, or stays. A wanderer never does.
                score += 6000f * (1f - Traits.Lean(AiTrait.Holding));
            }

            if (World.Teams[1].IsClaimedByOther(t, Bot))
            {
                score += 5000f * Difficulty.Teamwork;
            }

            if (World.QuietSeconds > 0f) score += distance * DowntimeK.PostWalk;

            if (score < bestScore)
            {
                bestScore = score;
                best = t;
                bestPost = post;
            }
        }

        if (best is null)
        {
            Follower.Clear();
            _postUntil = now + 5f;
            return;
        }

        _post = best;
        _postFloor = bestPost;
        // The walk there; the stop is timed from the arrival (ArrivePost).
        _postUntil = now + 30f + (bestPost - Pawn.Location).Size() / 80f;
        RollGuardLight();
        World.Teams[1].Claim(best, Bot);
    }

    private int _patrolLeg;
    private Func<int, float>? _patrolWay;

    /// <summary>How much of a walk's length the ways he does not like on this leg cost extra, and what he makes of a stop.</summary>
    private const float PatrolRouteTaste = 0.6f, PatrolPostTaste = 1100f;

    /// <summary>
    /// What he likes on this leg of his patrol: a merc may live the whole round, so a taste drawn once a life would
    /// have him walk one loop all the time.
    /// </summary>
    private AiTaste PatrolTaste => new(Bot.Taste.Seed ^ ((uint)_patrolLeg * 0x9E3779B1u));

    private float PatrolCost(int node) =>
        PatrolTaste.RouteCost(Follower.Graph.Node(node).Floor, Follower.Graph.Profile.Spacing, PatrolRouteTaste);

    private bool GuardSpot(SObjectiveTrigger objective, out FVector spot)
    {
        if (objective is SComputerObjectiveTrigger terminal) return UseSpot(terminal, out spot, out _);
        if (objective is SFlagDropZone { bPS2Objective: true } volume)
        {
            int floor = AiWorld.ZoneNode(Follower.Graph, volume);
            spot = floor < 0 ? default : Follower.Graph.Node(floor).Floor;
            return floor >= 0;
        }

        // The middle of a modem target is a point in the air. Its console stands on the floor.
        if (objective is SBombTargetObjectiveTrigger { bPS2Objective: true, Ps2Computer: { bDeleteMe: false } console } && UseSpot(console, out spot, out _)) return true;
        FVector location = objective is SDisk disk && disk.PickupInteraction is { } pickup ? pickup.Location :
            objective.InteractionObj?.Location ?? objective.Location;
        int node = Follower.Graph.NearestNode(location, 0f, 150f);
        if (node < 0) { spot = default; return false; }
        spot = new FVector(location.X, location.Y, Follower.Graph.Node(node).Floor.Z);
        return true;
    }

    private bool GuardPost(FVector spot, float[] costs, out FVector post)
    {
        // A terminal's nearest node can be on a desk. Guard it from a reachable floor nearby instead of
        // repeatedly walking to the frontier of an unreachable furniture island (Warehouse's Meeting Room).
        post = default;
        float postScore = float.MaxValue;
        var eyeLift = new FVector(0f, 0f, Follower.Graph.Profile.StandingHeight + AiK.EyeHeightStanding);
        var own = new List<FVector>();
        foreach (SMines mine in World.Level.AllActors<SMines>())
            if (!mine.bDeleteMe && ReferenceEquals(mine.PcOwner, Pc) && (mine.Location - spot).SizeSquared() < 500f * 500f) own.Add(mine.Location);
        foreach (int n in NodesAround(spot, 300f))
        {
            FVector f = Follower.Graph.Node(n).Floor;
            float d = NavFollower.Horizontal(f - spot);
            if (!float.IsFinite(costs[n]) || !Follower.Graph.Node(n).Standing ||
                !World.LineOpen(f + eyeLift, spot + eyeLift))
            {
                continue;
            }

            // Prefer 150 to 300 uu beside the use spot, with a closer reachable post only in cramped rooms.
            float s = MathF.Abs(d - 235f * (1f - (0.25f * Holding)) / Bot.Personality.Aggression) + (d < 150f ? 300f : 0f) +
                Bot.Random.FRand() * 60f + PatrolTaste.OfPlace(f, 130f) * 80f - World.Patrol.Interest(f) * 65f * Bot.Personality.Curiosity;
            // Of two places about as good, not the one beside his own mine.
            foreach (FVector mine in own)
                if (NavFollower.Horizontal(mine - f) < 180f) { s += 40f; break; }
            // Not back to a spot where something he could not see was in his way.
            if (World.Now < _feltAvoidUntil) s += 5f * MathF.Max(0f, MercAiK.FeltAvoidRadius - NavFollower.Horizontal(f - _feltAvoid));
            if (s < postScore)
            {
                postScore = s;
                post = f;
            }
        }

        return postScore < float.MaxValue;
    }

    // ---- cover ------------------------------------------------------------------------------------------------

    private FVector _clearSpot;
    private bool _clearSpotFound;
    private float _clearSpotAt = -10f;

    /// <summary>Ticks an engaging merc held its fire because the bullet's line was blocked (diagnostics).</summary>
    public int HeldShots { get; private set; }

    /// <summary>
    /// A standing spot within <see cref="AiK.ClearShotRadius"/> of <paramref name="contact"/> from which a bullet reaches
    /// his chest: reachable on the graph, not where the merc stands already, the nearest to him among up to 64 samples.
    /// </summary>
    private bool ClearShotSpot(AiContact contact, out FVector spot, out bool ready)
    {
        FVector target = contact.Position;
        spot = default;
        float best = float.MaxValue;
        NavGraph graph = Follower.Graph;
        float[]? costs = WholeGraphCosts();
        ready = costs is not null;
        if (costs is null)
        {
            return false;
        }

        var eyeLift = new FVector(0f, 0f, graph.Profile.StandingHeight + Pawn.DefaultObject.BaseEyeHeight);
        List<int> nodes = NodesAround(target, AiK.ClearShotRadius);
        int stride = Math.Max(1, nodes.Count / 64);
        for (int i = 0; i < nodes.Count; i += stride)
        {
            int n = nodes[i];
            if (!float.IsFinite(costs[n]) || !graph.Node(n).Standing || costs[n] >= best)
            {
                continue;
            }

            FVector floor = graph.Node(n).Floor;
            if (NavFollower.Horizontal(floor - Feet) < ClearSpotReached * 2f || BodyShotBlockedFrom(floor + eyeLift, contact, target))
            {
                continue;
            }

            best = costs[n];
            spot = floor;
        }

        return best < float.MaxValue;
    }

    private const float ClearSpotReached = 40f;

    /// <summary>
    /// Holds fire and walks to a spot with a clear shot at <paramref name="c"/>, watching him. With no such spot known he
    /// walks at him, which opens the line round any cover.
    /// </summary>
    private void Reposition(AiContact c, float now, ref AiPlan plan)
    {
        _burstStart = -1f;
        _trackSince = -1f;
        HeldShots++;
        bool walking = _clearSpotFound && (Feet - _clearSpot).Size() > ClearSpotReached;
        if (now - _clearSpotAt > (walking ? AiK.RepositionSeconds : 0.5f) || _clearSpotFound && (c.Position - _clearSpotFor).Size() > 80f)
        {
            // Asked again next tick while the sweep it reads is under way; the last spot stands meanwhile.
            bool found = ClearShotSpot(c, out FVector clear, out bool ready);
            if (ready)
            {
                _clearSpotAt = now;
                _clearSpotFound = found;
                _clearSpot = clear;
                _clearSpotFor = c.Position;
            }
        }

        MoveTo(_clearSpotFound ? _clearSpot : c.Position, now, ref plan, sneak: false);
        if (OpeningWay) return;
        LookAt(c.Position, ref plan);
    }

    private FVector _clearSpotFor;
    private Pawn? _fruitlessAt;
    private int _fruitlessHealth;
    private float _fruitlessSeconds;
    private float _fruitlessTick = -1f;
    private float _repositionUntil = -1f;

    /// <summary>
    /// Counts the time spent shooting at <paramref name="c"/> without a hit, as a player sees no blood and no hit mark.
    /// True when it is time to move: cover the bullet line does not show (a rail, a prop, a pose) is stopping them.
    /// </summary>
    private bool Fruitless(AiContact c, bool covered, float now)
    {
        if (!ReferenceEquals(_fruitlessAt, c.Pawn) || c.Pawn.Health < _fruitlessHealth || c.Velocity.Size() > AiK.StillSpeed)
        {
            _fruitlessSeconds = 0f;
        }

        _fruitlessAt = c.Pawn;
        _fruitlessHealth = c.Pawn.Health;
        float passed = now - _fruitlessTick;
        _fruitlessTick = now;
        // Reloads and the time before the first burst are not misses.
        if (passed < 0.5f && (_burstStart >= 0f || now < _pauseUntil)) _fruitlessSeconds += passed;
        if (_fruitlessSeconds < (covered ? AiK.FruitlessCoveredSeconds : AiK.FruitlessOpenSeconds) ||
            (c.Position - Pawn.Location).Size() > AiK.FruitlessRange)
        {
            return false;
        }

        _fruitlessSeconds = 0f;
        return true;
    }

    /// <summary>
    /// A point of <paramref name="c"/>'s body the bullets reach: the chest, the head, then a side that sticks out of his
    /// cover. False when cover takes them all.
    /// </summary>
    private bool OpenAim(AiContact c, FVector chest, out FVector aim, out bool covered)
    {
        _edgeOnly = false;
        aim = chest;
        covered = false;
        if (!BodyShotBlocked(c, chest)) return true;
        if (c.Pose is { Downed: true }) return false;
        covered = true;
        aim = c.Position + new FVector(0f, 0f, c.Pose is { } pose ? pose.CollisionHeight * 0.7f : 55f);
        if (!BodyShotBlocked(c, aim)) return true;
        if (!c.BodyVisible) return false;
        _edgeOnly = true;
        FVector to = c.Position - Pawn.Location;
        FVector across = new FRotator(0, to.Rotation().Yaw + 16384, 0).Vector() * AiK.PawnRadius;
        // As near his middle as the cover allows: the cylinder is wider than the body in it.
        for (float part = 0.25f; part < 0.7f; part += 0.2f)
        {
            aim = c.Position + across * part;
            if (!BodyShotBlocked(c, aim)) return true;
            aim = c.Position - across * part;
            if (!BodyShotBlocked(c, aim)) return true;
        }

        return false;
    }

    /// <summary>True when the last <see cref="OpenAim"/> found neither his chest nor his head, at best an edge beside his cover.</summary>
    private bool _edgeOnly;

    // ---- the scope -------------------------------------------------------------------------------------------

    /// <summary>
    /// The scope for a spy in sight: far enough (nearer once it is up), the merc not hurt in the last 2 s and no other
    /// spy believed close, since the scoped view is narrow and a scoped merc can be grabbed. An edge beside his cover is
    /// too thin for single shots: bursts and a walk closer do better.
    /// </summary>
    private bool ScopeWanted(AiContact target, float now)
    {
        if (!CanSnipe || _edgeOnly || now - Bot.HurtAt < 2f || Pawn.Physics != EPhysics.PHYS_Walking)
        {
            return false;
        }

        float distance = (target.Position - Pawn.Location).Size();
        if (distance < (Scoped || Pc.bBinocularVision ? AiK.ScopeLeaveRange : AiK.ScopeEnterRange))
        {
            return false;
        }

        foreach (AiContact other in Bot.Memory.Contacts)
        {
            if (!ReferenceEquals(other, target) && other.Confidence > 0.3f &&
                (other.Position - Pawn.Location).Size() < AiK.ScopeSafeRange)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// One shot through the scope when the view is on the target, not through a team mate: the scope fires single
    /// shots without spread, so the bot's own aim error decides the hit. An empty clip is reloaded inside the scope.
    /// </summary>
    private void ScopedShot(float now, AiContact contact, FVector target, float spread, ref AiPlan plan)
    {
        if (Pawn.MyWeapon is not SWeaponDefense rifle)
        {
            return;
        }

        if (rifle.ClipAmmo <= 0)
        {
            plan.Keys.bReload = 1;
            return;
        }

        if (now - _scopeShotAt < AiK.ScopeShotSeconds || AimErrorTo(target) > spread + AiK.ScopeAimSlack || TeammateInTheWay(target) ||
            BodyShotBlocked(contact, target))
        {
            return;
        }

        _scopeShotAt = now;
        ScopedShots++;
        plan.Keys.Press(AiCommand.Fire);
        plan.Keys.bFire = 1;
    }
}
