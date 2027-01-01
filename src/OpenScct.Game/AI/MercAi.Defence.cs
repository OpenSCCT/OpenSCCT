using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// Team defence: MercDefence shares out the objectives, each merc mines its sector first and then patrols it from post
// to post (docs/AI.md, "Defending the objectives"). The scope watches long sight lines and is raised on far spies.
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

    /// <summary>Guard posts reached.</summary>
    public int PostsReached { get; private set; }

    /// <summary>The post the merc guards or walks to (tests).</summary>
    internal FVector? PostFloor => _post is null ? null : _postFloor;

    /// <summary>True when the brain wants the scope this tick. The controller presses the key.</summary>
    public bool WantsScope(float now) => _scopeWantAt == now;

    /// <summary>True when the scope is up and the raise clip has ended.</summary>
    private bool Scoped =>
        Pc.bBinocularVision && Pc.GetStateName() == NameScope && Pc.FovAngle <= Equipment.K.ScopeFov1 + 1f;

    private bool CanSnipe => Difficulty.UsesGadgets && Pawn.MyWeapon is SWeaponDefense { bCanSnipe: true };

    /// <summary>Engagement range, longer with a scope to raise.</summary>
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

    /// <summary>True with a spy in sight or probably close. <paramref name="sure"/> leaves out hunches.</summary>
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

    /// <summary>True while the merc still lays mines in its sector and ignores noises and callouts.</summary>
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

    /// <summary>True for an unseen spy away from the merc's objectives with another merc closer.</summary>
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
        // This objective is mined and another is not: go there now.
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
                // Pick another post, but not every tick while the plan keeps failing.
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
            // Overwatch: sweep the scope a few degrees along the longest open line from the post.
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

    /// <summary>Finds the three longest open lines from the post, at least 45 degrees apart.</summary>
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

    /// <summary>Watches the ways in to the post in turn, with a glance at the objective now and then.</summary>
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

    /// <summary>Starts the stop at a post: mining, the scope on a long line, or a plain watch.</summary>
    private void ArrivePost(float now)
    {
        _postReached = true;
        PostsReached++;
        _visited[_post!] = now;
        _lastPost = _post;
        float stay = (_candidates.Count > 1 ? 7f + Bot.Random.FRand() * 8f : 12f + Bot.Random.FRand() * 18f) * Bot.Personality.Patience * HoldFactor;
        // Stay longer when ahead on the clock, shorter when behind.
        stay *= 1f + (0.5f * Holding) - (0.35f * Hunting);
        if (CanTrap() && NeedsTrap(_post!))
        {
            _trapNext = MathF.Min(_trapNext, now);
        }

        _watchYaw = -1;
        FindWatchLines();
        // No scope with a spy believed close: the view is narrow and a scoped merc can be grabbed.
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
            // While mines are owed only stop for a few seconds to find a wall.
            _watchYaw = -1;
            _postUntil = now + 6f;
        }
    }

    /// <summary>Picks the next stop: the nearest untrapped objective, else the one left alone longest.</summary>
    private void PickPost(float now)
    {
        // Wait for the sweep to end. Nothing changes until then.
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
                // No place to stand by it counts as tried. Otherwise its missing traps would cut every other stop
                // short.
                _visited[t] = now;
                continue;
            }

            float distance = (t.Location - Pawn.Location).Size();
            float since = _visited.TryGetValue(t, out float at) ? now - at : 600f;
            // A stop within the last 45 s already tried its walls, so go on with the patrol.
            float score = canTrap && since > 45f && NeedsTrap(t)
                ? distance * 0.3f - 20000f
                : distance * 0.25f - MathF.Min(since, 120f) * 40f + Bot.Random.FRand() * 400f +
                    PatrolTaste.Of(((int)t.Location.X * 31) ^ (int)t.Location.Y) * PatrolPostTaste -
                    World.Patrol.Interest(post) * 180f * Bot.Personality.Curiosity;
            if (_candidates.Count > 1 && ReferenceEquals(t, _lastPost))
            {
                // With a strong Holding trait the merc returns or stays. A wanderer never does.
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
        // Time for the walk. ArrivePost times the stop itself.
        _postUntil = now + 30f + (bestPost - Pawn.Location).Size() / 80f;
        RollGuardLight();
        World.Teams[1].Claim(best, Bot);
    }

    private int _patrolLeg;
    private Func<int, float>? _patrolWay;

    /// <summary>Extra cost of disliked ways on patrol, and the weight of taste in choosing a stop.</summary>
    private const float PatrolRouteTaste = 0.6f, PatrolPostTaste = 1100f;

    /// <summary>Taste for this patrol leg. One per life would repeat the same loop.</summary>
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

        // A modem target's centre is in mid-air. Its console stands on the floor.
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
        // A terminal's nearest node can be on a desk that cannot be reached (Warehouse's Meeting Room). Use a reachable
        // floor nearby.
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

            // Prefer 150 to 300 uu from the use spot. Go closer only in cramped rooms.
            float s = MathF.Abs(d - 235f * (1f - (0.25f * Holding)) / Bot.Personality.Aggression) + (d < 150f ? 300f : 0f) +
                Bot.Random.FRand() * 60f + PatrolTaste.OfPlace(f, 130f) * 80f - World.Patrol.Interest(f) * 65f * Bot.Personality.Curiosity;
            // Between two similar places avoid the one beside the merc's own mine.
            foreach (FVector mine in own)
                if (NavFollower.Horizontal(mine - f) < 180f) { s += 40f; break; }
            // Avoid a spot where the merc bumped into something invisible.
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

    /// <summary>Ticks a merc held fire because cover blocked the bullet's line (diagnostics).</summary>
    public int HeldShots { get; private set; }

    /// <summary>The nearest standing spot from which a bullet reaches the contact's chest.</summary>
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

    /// <summary>Walks to a spot with a clear shot at <paramref name="c"/>, else toward the spy.</summary>
    private void Reposition(AiContact c, float now, ref AiPlan plan)
    {
        _burstStart = -1f;
        _trackSince = -1f;
        HeldShots++;
        bool walking = _clearSpotFound && (Feet - _clearSpot).Size() > ClearSpotReached;
        if (now - _clearSpotAt > (walking ? AiK.RepositionSeconds : 0.5f) || _clearSpotFound && (c.Position - _clearSpotFor).Size() > 80f)
        {
            // Keep the last spot while the sweep runs, and ask again next tick.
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

    /// <summary>True when shooting at <paramref name="c"/> has had no visible effect for too long.</summary>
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

    /// <summary>A point of the body that bullets reach: chest, head, then a side. False when covered.</summary>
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
        // As close to the middle as the cover allows, because the cylinder is wider than the body.
        for (float part = 0.25f; part < 0.7f; part += 0.2f)
        {
            aim = c.Position + across * part;
            if (!BodyShotBlocked(c, aim)) return true;
            aim = c.Position - across * part;
            if (!BodyShotBlocked(c, aim)) return true;
        }

        return false;
    }

    /// <summary>True when the last <see cref="OpenAim"/> found at best an edge beside the cover.</summary>
    private bool _edgeOnly;

    // ---- the scope -------------------------------------------------------------------------------------------

    /// <summary>True when the scope suits a visible spy: far away, no recent hit, nobody else close.</summary>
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

    /// <summary>One shot through the scope with the view on the target. Reloads inside the scope.</summary>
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
