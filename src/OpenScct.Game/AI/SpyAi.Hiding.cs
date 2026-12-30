using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Getting out of the mercs' sight: where to, and what to do until that is known.</summary>
public sealed partial class SpyAi
{
    private const int MaxHideEyes = 4;

    private readonly FVector[] _hideEyes = new FVector[MaxHideEyes];
    private int _hideEyeCount;
    private FVector _hideSpot;
    private float _hideSpotAt = -100f;
    private bool _hasHideSpot;

    /// <summary>The next evasion looks for its own spot. The last one may be on the other side of the map.</summary>
    private void ForgetHideSpot()
    {
        _hasHideSpot = false;
        _hideSpotAt = -100f;
    }

    /// <summary>Where the spy runs to, when that is known (tests).</summary>
    internal FVector? HideSpot => _hasHideSpot ? _hideSpot : null;

    private bool AtHideSpot => _hasHideSpot && NavFollower.Horizontal(Feet - _hideSpot) < 40f && MathF.Abs(Feet.Z - _hideSpot.Z) < 60f;

    private void Evade(float now, ref AiPlan plan)
    {
        GetAway(now, ref plan);
        // Turning round first costs half a second on the spot. A player just presses the other keys and turns on the run.
        if ((_fromFrag || HuntedAt(now)) && Pawn.Physics == EPhysics.PHYS_Walking && plan.Keys.BT_Up != 0 && plan.MoveYaw is null &&
            plan.Yaw is { } way && NavFollower.YawError(Pc.Rotation.Yaw & 0xFFFF, way) > plan.Tolerance) plan.MoveYaw = way;
    }

    private void GetAway(float now, ref AiPlan plan)
    {
        FVector threatEye = (_threat is not null ? Bot.Memory.Find(_threat)?.BelievedEye : null) ??
            Bot.Memory.Best()?.BelievedEye ?? Pawn.Location;
        CollectEyes(threatEye);

        if (_fromFrag)
        {
            if ((now - _hideSpotAt > SpyAiK.HideLookSeconds || !_hasHideSpot) && (!_hasHideSpot || BlastReaches(_hideSpot)) &&
                (BlastExit(threatEye) ?? StepAway(_fragAt)) is { } exit)
            {
                _hideSpot = exit;
                _hideSpotAt = now;
                _hasHideSpot = true;
            }

            plan.Crouched = false;
            if (_hasHideSpot && !MoveTo(_hideSpot, now, ref plan, sneak: false)) _hasHideSpot = false;
            return;
        }

        bool there = AtHideSpot;
        bool hunted = HuntedAt(now);
        // On the way to cover he does not change his mind while it is still cover. In a merc's line, on arrival or
        // when the merc has come round, it is no hiding place: another one at once.
        // With the merc on his heels he does not wait for him to come round the corner.
        bool open = _hasHideSpot && (EyesOn(there ? AiSight.BodyCenter(Pawn) : _hideSpot + new FVector(0f, 0f, 60f)) ||
            FragLive && BlastReaches(_hideSpot) || there && hunted && Pressed(threatEye, now));
        // The route ends a step short of the spot, which may still be in the merc's view: that step as well.
        if (_hasHideSpot && hunted && NavFollower.Horizontal(_hideSpot - Feet) is > 15f and < 90f && MathF.Abs(Feet.Z - _hideSpot.Z) < 60f &&
            Pawn.Physics == EPhysics.PHYS_Walking && !EyesOn(_hideSpot + new FVector(0f, 0f, 60f)) && !(FragLive && BlastReaches(_hideSpot)) &&
            now - _hideSpotAt < 4f && Follower.Clear(Feet, _hideSpot, crouched: false))
        {
            SteerTo(_hideSpot, ref plan);
            return;
        }

        // Out of the line is not away: the merc comes to look there. After a breath he goes on, away from him, unless no
        // merc can follow him in here.
        if (there && hunted && !open && now - _hideSpotAt > SpyAiK.HuntedBreath && !_hideSpotSafe &&
            (threatEye - Pawn.Location).SizeSquared() < SpyAiK.HuntedLeaveRange * SpyAiK.HuntedLeaveRange) open = true;

        // Nobody waits in his corner for a merc who comes walking up to it.
        if (there && !_hideSpotSafe && MercComing(now)) open = true;

        float keep = open ? SpyAiK.HideLookSeconds : there ? (hunted ? 1f : Resting ? 60f : SpyAiK.HideStaySeconds) : hunted ? 4f : 1.5f;
        if (now - _hideSpotAt > keep || now < _hideSpotAt)
        {
            if (FindHideSpot(threatEye, hunted, there && open) is { } spot)
            {
                _hideSpot = spot;
                _hideSpotAt = now;
                _hasHideSpot = true;
                there = AtHideSpot;
            }
            else if ((!_hasHideSpot || there && open) && (StepAway(threatEye) ?? (hunted ? Farther(threatEye) : null)) is { } step)
            {
                // The sweep that says where he can walk is under way: a few steps out of the line meanwhile.
                _hideSpot = step;
                _hasHideSpot = true;
                there = AtHideSpot;
            }
        }

        if (there || !_hasHideSpot)
        {
            // There, or nowhere to go: still, with an eye on where he comes from. Low only once the hunt is over: getting
            // up again costs half a second.
            plan.Crouched = !hunted;
            if (Resting) plan.Keys = default;
            FVector watch = _leftTerminal is { } left && now < _awayUntil ? left.Location : threatEye;
            if ((watch - Pawn.Location).SizeSquared() > 100f * 100f) LookAt(watch, ref plan);
            return;
        }

        // A gun out slows him to a walk. Crouched it is put away in a third of a second; standing up first takes longer.
        if (Pawn.WeaponLoaded != 0 && Pawn.bIsCrouched)
        {
            plan.Crouched = true;
            return;
        }

        // Run unless the follower requires a crouch to fit through its escape route.
        plan.Crouched = false;
        if (!MoveTo(_hideSpot, now, ref plan, sneak: false, stealth: Difficulty.Stealth * 0.5f, WayCost(1f)))
        {
            // No way there: another place next tick.
            _hasHideSpot = false;
            _hideSpotAt = SvmMath.Min(_hideSpotAt, now - 4f + SpyAiK.HideLookSeconds);
            _blockedWay = (_hideSpot - Feet).SafeNormal();
            _blockedUntil = now + 3f;
            plan.Crouched = !hunted;
            if (hunted) RunStraight(threatEye, now, ref plan);
        }
        else if (hunted)
        {
            if (Follower.Arrived && !plan.Keys.Moving && !Follower.Searching) ForgetHideSpot();
            WatchProgress(now, plan.Keys.Moving);
        }
    }

    /// <summary>The merc after him was seen or heard within the last second, near and coming on.</summary>
    private bool Pressed(FVector threatEye, float now) =>
        (threatEye - Pawn.Location).SizeSquared() < SpyAiK.HuntedPressRange * SpyAiK.HuntedPressRange &&
        (_threat is not null ? Bot.Memory.Find(_threat) : Bot.Memory.Best()) is { } on && now - on.Time < 1f &&
        (on.Velocity | (Pawn.Location - on.Position).SafeNormal()) > SpyGadgetK.ClosingSpeed;

    /// <summary>No cover and no straight way out of here: with a merc after him he still does not stand and wait, he runs on.</summary>
    private FVector? Farther(FVector threatEye)
    {
        List<int> nodes = NodesAround(Pawn.Location, SpyAiK.HideRange);
        FVector? best = null;
        float bestScore = float.MaxValue;
        FVector toThreat = (threatEye - Pawn.Location).SafeNormal();
        bool blocked = World.Now < _blockedUntil;
        int stride = Math.Max(1, nodes.Count / 32);
        for (int i = 0; i < nodes.Count; i += stride)
        {
            FVector floor = Follower.Graph.Node(nodes[i]).Floor, way = floor - Feet;
            if (way.SizeSquared() < 150f * 150f) continue;
            FVector to = way.SafeNormal();
            float score = -(floor - threatEye).Size() / 400f + SvmMath.Max(0f, to | toThreat) * 2f +
                (blocked && (to | _blockedWay) > 0.5f ? 1.5f : 0f);
            if (score < bestScore && World.LineOpen(threatEye, floor + new FVector(0f, 0f, 60f))) score += 2f;
            if (score >= bestScore) continue;
            bestScore = score;
            best = floor;
        }

        return best;
    }

    private bool _fromFrag;
    private FVector _progressFrom;
    private float _progressFromAt = -100f;
    private FVector _blockedWay;
    private float _blockedUntil = -100f;

    private FVector? _straightTo;
    private float _straightAt = -100f;

    /// <summary>No route from where he stands (off the graph after a fall or a blow): straight over the open floor.</summary>
    private void RunStraight(FVector threatEye, float now, ref AiPlan plan)
    {
        if (now - _straightAt > SpyAiK.HideLookSeconds || now < _straightAt)
        {
            _straightAt = now;
            _straightTo = StepAway(threatEye);
        }

        if (_straightTo is { } to && NavFollower.Horizontal(to - Feet) >= 30f) SteerTo(to, ref plan);
    }

    private void SteerTo(FVector to, ref AiPlan plan)
    {
        plan.Yaw = NavFollower.YawTo(Pawn.Location, to);
        plan.Keys.BT_Up = 1;
        plan.Keys.FastSpeed = true;
        plan.Crouched = false;
    }

    /// <summary>Against something on the run to cover: another place, not that way.</summary>
    private void WatchProgress(float now, bool moving)
    {
        if (!moving || !NavFollower.OnHisFeet(Pawn) || now - _progressFromAt > 2f || now < _progressFromAt ||
            NavFollower.Horizontal(Pawn.Location - _progressFrom) > 40f)
        {
            _progressFrom = Pawn.Location;
            _progressFromAt = now;
            return;
        }

        if (now - _progressFromAt < SpyAiK.HuntedStuckSeconds) return;
        IReadOnlyList<NavStep> path = Follower.Path;
        FVector to = Follower.NextIndex < path.Count ? path[Follower.NextIndex].Point : _hideSpot;
        _blockedWay = (to - Feet).SafeNormal();
        _blockedUntil = now + 3f;
        _progressFromAt = now;
        Follower.AvoidAhead();
        ForgetHideSpot();
        Follower.Clear();
    }

    // ---- hunted ----------------------------------------------------------------------------------------------

    private float _huntedUntil = -100f;
    private Pawn? _hunter;

    /// <summary>
    /// A merc who hit him, or looked at him and noticed him, is after him for some seconds more, whether he sees that
    /// merc or not. It is what he felt and saw himself; where the merc is comes from his memory as ever.
    /// </summary>
    internal bool Hunted => HuntedAt(World.Now);

    private bool HuntedAt(float now) => now < _huntedUntil && now > _huntedUntil - (2f * SpyAiK.HuntSeconds) &&
        !(_hunter is { } h && (h.Health <= 0 || DisabledFor(h, now) > 1f));

    /// <summary>He was hit after <paramref name="since"/> and has had the time to feel it.</summary>
    internal bool HitSince(float since, float now) => Bot.HurtAt > since && now - Bot.HurtAt >= Bot.ReactionTime;

    private void NoteHunt(float now, Pawn? threat, float distance, bool facing, float exposure)
    {
        // The better the spy, the longer he keeps it in mind. With the clock running out nobody waits.
        float scale = Difficulty.Stealth * (1f - (0.6f * Rush)) * SvmMath.Min(1.9f, Traits.Factor(AiTrait.Patience));
        float until = -100f;
        if (now - Bot.HurtAt < 1.5f) until = Bot.HurtAt + (SpyAiK.HuntSeconds * scale);
        else if (exposure > 0.25f && threat is not null && NoticedBy(threat, distance, facing, now)) until = now + (SpyAiK.HuntSeenSeconds * scale);
        if (until < 0f) return;
        if (threat is not null) _hunter = threat;
        else if (!HuntedAt(now)) _hunter = Bot.Memory.Best()?.Pawn;
        _huntedUntil = SvmMath.Max(until, _huntedUntil > now + (2f * SpyAiK.HuntSeconds) ? until : _huntedUntil);
    }

    private Pawn? _eyesOf;
    private float _eyesFrom;

    /// <summary>
    /// He senses it when a merc has had him in view for a moment, also one behind him: without that he sat on in a corner, or
    /// in his suit, while the merc took aim. From then on that merc is after him. It is the one thing about a merc he
    /// knows without seeing or hearing it (docs/AI.md, "When a merc is after him").
    /// </summary>
    private void FeelEyes(float now)
    {
        if (Difficulty.Stealth < EvasionK.MinStealth) return;
        Pawn? by = null;
        float near = float.MaxValue;
        foreach (SPAWNDEFENSE merc in World.Level.DynamicActors<SPAWNDEFENSE>())
        {
            if (merc.bDeleteMe || merc.Health <= 0 || DisabledFor(merc, now) > 0.5f) continue;
            float d = (merc.Location - Pawn.Location).Size();
            if (d < near && HasNoticed(merc, d)) (by, near) = (merc, d);
        }

        if (by is null || !ReferenceEquals(by, _eyesOf))
        {
            _eyesOf = by;
            _eyesFrom = now;
            return;
        }

        if (now - _eyesFrom < Bot.ReactionTime + ((1f - Difficulty.Stealth) * SpyAiK.EyesFeltLate)) return;
        Bot.Memory.Report(by, by.Location, now, 0.6f, AiContactSource.Told);
        _threat ??= by;
        _hunter = by;
        _huntedUntil = SvmMath.Max(_huntedUntil, now + (SpyAiK.HuntSeenSeconds * Difficulty.Stealth));
    }

    /// <summary>A bot has made him out. A person's screen cannot be read: his view rests on a spy who can be seen.</summary>
    private bool HasNoticed(SPAWNDEFENSE merc, float distance)
    {
        if (merc.Controller is not { } mind) return false;
        if (World.BotOf(mind) is { } bot) return bot.Memory.Find(Pawn) is { Visible: true, Confirmed: true };
        FVector eye = AiSight.Eye(merc);
        FVector to = AiSight.BodyCenter(Pawn) - eye;
        return distance < SpyAiK.EyesRange && (to.SafeNormal() | mind.Rotation.Vector()) > SpyAiK.EyesCos && !SuitHidesFrom(eye) &&
            World.LineOpen(eye, AiSight.BodyCenter(Pawn)) && (distance < SpyAiK.TouchNotice || World.LightOn(Pawn, eye) > EvasionK.LitLevel);
    }

    /// <summary>Hit since the shock began, by a merc beyond the range at which it is sure.</summary>
    private bool ShotOutOfShock() => HitSince(_shockStart, World.Now) && _shockTarget is { } target &&
        Bot.Memory.Find(target) is { } at && (at.Position - Pawn.Location).Size() > SpyAiK.ShockUnderFireRange;

    /// <summary>One of the eyes he hides from has a line to <paramref name="body"/>.</summary>
    private bool EyesOn(FVector body)
    {
        for (int e = 0; e < _hideEyeCount; e++)
            if (World.LineOpen(_hideEyes[e], body)) return true;
        return false;
    }

    /// <summary>The eyes to hide from: the threat first, then the other mercs believed near who can act.</summary>
    private void CollectEyes(FVector threatEye)
    {
        _hideEyes[0] = threatEye;
        _hideEyeCount = 1;
        float now = World.Now;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (_hideEyeCount == MaxHideEyes) return;
            if (ReferenceEquals(c.Pawn, _threat) || c.Confidence < 0.3f || DisabledFor(c.Pawn, now) > 2f ||
                (c.Position - Pawn.Location).SizeSquared() > 2500f * 2500f || (c.BelievedEye - threatEye).SizeSquared() < 50f * 50f) continue;
            _hideEyes[_hideEyeCount++] = c.BelievedEye;
        }
    }

    /// <summary>
    /// The best spot within 900 uu the spy can walk to: out of the line of every merc he knows of, dark, away from the
    /// threat, above it, and with more than one way out. With a merc after him the nearest cover on the far side counts
    /// more than the dark. Null while the sweep it reads is under way, and with nowhere to walk.
    /// </summary>
    private FVector? FindHideSpot(FVector threatEye, bool hunted, bool found)
    {
        NavGraph g = Follower.Graph;
        if (WholeGraphCosts() is not { } reach || HideNodes(reach) is not { Count: > 0 } nodes) return null;

        FVector? best = null;
        FVector toThreat = (threatEye - Pawn.Location).SafeNormal();
        bool onHisHeels = hunted && (found || (threatEye - Pawn.Location).SizeSquared() < SpyAiK.HuntedCloseRange * SpyAiK.HuntedCloseRange);
        bool blocked = World.Now < _blockedUntil;
        float bestScore = float.MaxValue;
        bool bestSafe = false;
        int stride = Math.Max(1, nodes.Count / (hunted ? 96 : 48));
        FVector? near = _ambush && World.Now < _awayUntil ? _leftTerminal?.Location : null;
        for (int i = 0; i < nodes.Count; i += stride)
        {
            FVector floor = g.Node(nodes[i]).Floor;
            float light = (g.HasLight ? SvmMath.Max(0f, g.LightOf(nodes[i])) : 0.3f) + World.FlareLight(floor);
            float away = (floor - threatEye).Size();
            float score = light * 2f - away / 1500f + (floor - Pawn.Location).Size() / 1200f;
            if (hunted)
            {
                // The time in his line is what kills: by the way to walk, never past him, and on from where he stands.
                FVector step = floor - Feet;
                score = light * 0.5f - away / 1500f + reach[nodes[i]] / SpyAiK.HuntedWalk +
                    SvmMath.Max(0f, step.SafeNormal() | toThreat) * 2f;
                // This place is found out: the next node to it is no other place.
                if (found && step.SizeSquared() < 150f * 150f) continue;
                if (onHisHeels && step.SizeSquared() < SpyAiK.HuntedSamePlace * SpyAiK.HuntedSamePlace) score += 0.8f;
                if (FragLive)
                {
                    if (BlastReaches(floor)) continue;
                    score += SvmMath.Max(0f, step.SafeNormal() | (_fragAt - Feet).SafeNormal()) * 2f;
                }

                if (blocked && (step.SafeNormal() | _blockedWay) > 0.5f) score += 1.5f;
                // A place the merc is at first.
                if (away * SpyAiK.MercFirst < reach[nodes[i]]) score += 0.8f;
            }

            // Where no merc can walk up to him he can stay.
            bool safe = World.BeyondMercs(nodes[i]);
            if (safe) score -= SpyAiK.SafeSpot * Difficulty.Stealth;
            // People look along the level: a spot well above them is found last.
            if (floor.Z - threatEye.Z > SpyAiK.HideAbove) score -= 0.3f;
            // Waiting for him by the terminal: near enough to reach his back.
            if (near is { } terminal) score += SvmMath.Max(0f, (floor - terminal).Size() - SpyAiK.AmbushRange) / 300f + (away / 1500f);
            if (score >= bestScore) continue;
            var body = floor + new FVector(0f, 0f, 60f);
            if (World.LineOpen(threatEye, body)) score += 3f;
            else if (hunted && score < bestScore && CoverEnds(threatEye, body)) score += 1.2f;
            for (int e = 1; e < _hideEyeCount && score < bestScore; e++)
                if (World.LineOpen(_hideEyes[e], body)) score += 1.5f;
            if (score < bestScore && DeadEnd(body)) score += SpyAiK.DeadEndCost * Difficulty.Stealth;
            if (score < bestScore) score += WayPastThreat(g, reach, nodes[i], threatEye) * Difficulty.Stealth;
            if (score < bestScore)
            {
                bestScore = score;
                best = floor;
                bestSafe = safe;
            }
        }

        _hideSpotSafe = bestSafe;
        return best;
    }

    /// <summary>
    /// What the way to a hiding place costs for leading toward the threat or through its view: the walk is followed back
    /// from the place to the spy.
    /// </summary>
    private float WayPastThreat(NavGraph g, float[] reach, int node, FVector threatEye)
    {
        float from = SvmMath.Max(1f, (Feet - threatEye).Size());
        float nearest = from;
        int seen = 0;
        for (int step = 0; step < SpyAiK.WayBackSteps && node >= 0 && reach[node] > 60f; step++)
        {
            FVector at = g.Node(node).Floor;
            nearest = SvmMath.Min(nearest, (at - threatEye).Size());
            if (step % 3 == 0 && World.LineOpen(threatEye, at + new FVector(0f, 0f, 60f))) seen++;
            node = g.StepBack(reach, node);
        }

        return ((1f - (nearest / from)) * SpyAiK.TowardThreat) + (seen * SpyAiK.SeenOnTheWay);
    }

    /// <summary>
    /// A merc he sees or heard a moment ago is near and walks his way. The spy goes before he is there.
    /// </summary>
    private bool MercComing(float now)
    {
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (c.Pawn is not SPAWNDEFENSE || c.Confidence < 0.4f || now - c.Time > 1.5f || DisabledFor(c.Pawn, now) > 1f) continue;
            FVector to = Pawn.Location - c.Position;
            float d = to.Size();
            if (d > SpyAiK.ComingRange * (0.4f + (0.6f * Difficulty.Stealth)) * (1f - (0.4f * Rush)) || MathF.Abs(to.Z) > 250f) continue;
            if (((c.Velocity + c.Drift) | to.SafeNormal()) > SpyGadgetK.ClosingSpeed) return true;
        }

        return false;
    }

    private readonly List<int> _hideNodes = new();
    private bool _hideSpotSafe;

    /// <summary>The floors near enough to run to, on his level and on those above and below it.</summary>
    private List<int> HideNodes(float[] reach)
    {
        _hideNodes.Clear();
        foreach (float up in HideLevels)
        {
            List<int> level = NodesAround(Pawn.Location + new FVector(0f, 0f, up), Hunted ? SpyAiK.HuntedHideRange : SpyAiK.HideRange);
            foreach (int n in level)
                if (reach[n] <= SpyAiK.HideSpotCost) _hideNodes.Add(n);
        }

        return _hideNodes;
    }

    // Each look covers 120 uu up and down.
    private static readonly float[] HideLevels = [0f, 240f, -240f, 480f, -480f];

    // ---- rest ------------------------------------------------------------------------------------------------

    /// <summary>He sits out his wounds: health comes back to a spy who stands still for a while.</summary>
    private bool Resting { get; set; }

    /// <summary>Badly hurt, nobody after him and the time for it: he rests before he goes on.</summary>
    private bool WantsRest(float now)
    {
        if (Pawn is not SPawnAttaque { NbPointsRefillable: > 5 } spy || Pawn.CarriedFlag is not null || HuntedAt(now)) return false;
        int until = Resting ? SpyAiK.RestedHealth : SpyAiK.RestHealth;
        if (Pawn.Health >= until) return false;
        float needs = spy.MinTimeHealthRefill + ((SpyAiK.RestedHealth - Pawn.Health) / (float)Math.Max(1, (int)spy.NbPointsRefilledPerSecond));
        return World.Match.SecondsLeft > (needs * 2f) + SpyAiK.RestLeavesSeconds;
    }

    /// <summary>A step to either side of <paramref name="body"/> is in the line of <paramref name="eye"/>.</summary>
    private bool CoverEnds(FVector eye, FVector body)
    {
        FVector to = body - eye;
        FVector side = new FVector(-to.Y, to.X, 0f).SafeNormal() * SpyAiK.CoverWidth;
        return World.LineOpen(eye, body + side) || World.LineOpen(eye, body - side);
    }

    /// <summary>At most one of four ways from here is open: a merc who comes in has the spy cornered.</summary>
    private bool DeadEnd(FVector at)
    {
        int open = 0;
        for (int i = 0; i < 4; i++)
        {
            FVector way = new FRotator(0, 8192 + (i * 16384), 0).Vector();
            if (World.LineOpen(at, at + (way * SpyAiK.WayOutLength)) && ++open > 1) return false;
        }

        return true;
    }

    /// <summary>
    /// A near floor with a straight clear walk to it, away from the threat and out of its line when there is one. Needs
    /// no sweep of the graph.
    /// </summary>
    private FVector? StepAway(FVector threatEye)
    {
        NavGraph g = Follower.Graph;
        List<int> nodes = NodesAround(Pawn.Location, SpyAiK.StepAwayRange);
        FVector? best = null;
        FVector feet = Feet;
        float bestScore = float.MaxValue;
        int stride = Math.Max(1, nodes.Count / 24);
        for (int i = 0; i < nodes.Count; i += stride)
        {
            FVector floor = g.Node(nodes[i]).Floor;
            if (MathF.Abs(floor.Z - feet.Z) > 60f || (floor - feet).SizeSquared() < 100f * 100f) continue;
            float score = -(floor - threatEye).Size() / 400f + (World.LineOpen(threatEye, floor + new FVector(0f, 0f, 60f)) ? 2f : 0f);
            if (score < bestScore && Follower.Clear(feet, floor, crouched: true))
            {
                bestScore = score;
                best = floor;
            }
        }

        return best;
    }
}
