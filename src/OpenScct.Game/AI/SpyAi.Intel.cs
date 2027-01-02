using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// What a spy is told of the mercs, and the routes and waits that follow from it (docs/AI.md, "What the spies are told").
/// </summary>
public sealed partial class SpyAi
{
    private readonly List<(FVector Eye, FVector Ahead)> _views = new();
    private readonly Dictionary<(int View, int X, int Y, int Z), bool> _viewLines = new();

    /// <summary>True when the spy is told where the mercs are, at every moment (<see cref="KnowsLive"/>) or roughly.</summary>
    internal bool KnowsMercs => Difficulty.MercIntel > 0f && !World.FreeForAll;

    /// <summary>True when the spy knows at every moment where each merc is and looks.</summary>
    internal bool KnowsLive => Difficulty.MercIntel >= 1f && !World.FreeForAll;

    private IReadOnlyList<AiWorld.MercPlace> Mercs => World.MercPlaces(roughly: !KnowsLive);

    /// <summary>A merc as this spy knows them now.</summary>
    private readonly record struct MercView(FVector At, FVector Eye, FVector Velocity, FRotator Look)
    {
        /// <summary>True when the merc looks towards <paramref name="point"/> within the angle of this cosine, ignoring height.</summary>
        public bool Faces(FVector point, float cos)
        {
            FVector to = point - At, ahead = Look.Vector();
            to.Z = ahead.Z = 0f;
            float far = to.Size(), long_ = ahead.Size();
            return far < 1f || long_ > 0.01f && (to | ahead) > cos * far * long_;
        }
    }

    /// <summary>The merc as seen, when the spy has them in sight, otherwise as last reported.</summary>
    private MercView ViewOf(AiWorld.MercPlace place)
    {
        SPAWNDEFENSE merc = place.Merc;
        return KnowsLive || Bot.Memory.Find(merc) is { Visible: true, Confirmed: true }
            ? new MercView(merc.Location, AiSight.Eye(merc), merc.Velocity, merc.Rotation)
            : new MercView(place.Pose.Position, place.Eye, place.Pose.Velocity, place.Pose.Rotation);
    }

    /// <summary>Puts the reports into the bot's memory, where the rest of its play reads them.</summary>
    private void ReadIntel()
    {
        if (!KnowsMercs) return;
        foreach (AiWorld.MercPlace place in Mercs)
            Bot.Memory.Know(place.Merc, place.Pose, place.Told, KnowsLive ? 1f : SpyIntelK.ReportConfidence);
    }

    /// <summary>True when a merc would hear the unnoticed spy run here. Then the spy walks silently, in the light as well.</summary>
    private bool InEarshot(float now)
    {
        if (!KnowsMercs || _exposure > 0.25f || now - Bot.HurtAt < 2f || HuntedAt(now) || Nerve > SpyIntelK.HastyNerve) return false;
        foreach (AiWorld.MercPlace place in Mercs)
        {
            if (DisabledFor(place.Merc, now) > 1f) continue;
            MercView merc = ViewOf(place);
            float d2 = (merc.At + (merc.Velocity * 0.5f) - Pawn.Location).SizeSquared();
            if (d2 < SpyIntelK.EarshotWall * SpyIntelK.EarshotWall ||
                d2 < SpyIntelK.EarshotOpen * SpyIntelK.EarshotOpen && World.LineOpen(merc.Eye, Feet + new FVector(0f, 0f, 10f))) return true;
        }

        return false;
    }

    private Actor? _waitsAt;
    private float _waited;
    private float _waitTick = -100f;
    private float _waitAgainAt = -100f;

    /// <summary>Times this spy waited for a guard to walk off (diagnostics).</summary>
    internal int GuardsWaitedOut { get; private set; }

    /// <summary>
    /// Waits in the dark, out of sight, while a merc is at the objective or would be there at once. Mercs walk from post to
    /// post, and spies lose rounds by lives far more often than by the clock.
    /// </summary>
    private bool WaitForGuard(Actor objective, float now, ref AiPlan plan)
    {
        if (!KnowsMercs) return false;
        if (!ReferenceEquals(_waitsAt, objective))
        {
            _waitsAt = objective;
            _waited = 0f;
            _waitAgainAt = -100f;
        }

        float d = (objective.Location - Pawn.Location).Size();
        if (now < _waitAgainAt || d < SpyIntelK.WaitNear || d > SpyIntelK.WaitFar || Nerve > SpyIntelK.HastyNerve ||
            Pawn.Physics != EPhysics.PHYS_Walking || Follower.ActiveLink >= 0 || _exposure > 0.25f || now - Bot.HurtAt < 4f || HuntedAt(now) ||
            World.LightAround(Feet) > EvasionK.LitLevel) return false;
        bool guarded = objective is SComputerObjectiveTrigger terminal && UseSpot(terminal, out FVector use, out _) &&
            UndisturbedAt(terminal, use, now) < SvmMath.Min(HackSecondsLeft(terminal), SpyIntelK.WorthSeconds);
        foreach (AiWorld.MercPlace place in Mercs)
        {
            if (DisabledFor(place.Merc, now) > 1f) continue;
            MercView merc = ViewOf(place);
            // Too near to the spy to wait here.
            if ((merc.At - Pawn.Location).SizeSquared() < SpyIntelK.WaitNear * SpyIntelK.WaitNear) return false;
            if ((merc.At - objective.Location).SizeSquared() >= SpyIntelK.WaitGuard * SpyIntelK.WaitGuard) continue;
            if (World.LineOpen(merc.At, AiSight.Eye(Pawn))) return false;
            guarded = true;
        }

        if (!guarded) return false;
        if (_waited == 0f) GuardsWaitedOut++;
        _waited += now - _waitTick is > 0f and < 0.5f ? now - _waitTick : 0.01f;
        _waitTick = now;
        if (_waited > SpyIntelK.WaitSeconds * Traits.Factor(AiTrait.Patience))
        {
            _waited = 0f;
            _waitAgainAt = now + SpyIntelK.WaitAgainSeconds;
            return false;
        }

        plan.Crouched = true;
        LookAt(objective.Location, ref plan);
        _progressAt = _objectiveProgressAt = now;
        return true;
    }

    /// <summary>Notes the mercs' views for the next route search.</summary>
    private void GatherViews(float now)
    {
        _views.Clear();
        _viewLines.Clear();
        if (!KnowsMercs) return;
        foreach (AiWorld.MercPlace place in Mercs)
        {
            if (DisabledFor(place.Merc, now) > 1.5f) continue;
            MercView merc = ViewOf(place);
            _views.Add((merc.Eye + (merc.Velocity * 0.5f), new FRotator(0, merc.Look.Yaw, 0).Vector()));
        }
    }

    /// <summary>
    /// What a step at <paramref name="node"/> costs on the way to an objective. A floor in a merc's line costs many times its
    /// length, more when it is near, lit or looked at. A turned back still counts: a merc is round in half a second.
    /// </summary>
    private float TripDanger(int node)
    {
        if (_views.Count == 0 || _wayScale <= 0f) return 0f;
        NavGraph graph = Follower.Graph;
        FVector floor = graph.Node(node).Floor;
        float cost = 0f, light = -1f;
        for (int i = 0; i < _views.Count; i++)
        {
            (FVector eye, FVector ahead) = _views[i];
            FVector body = floor + new FVector(0f, 0f, AiK.SpyCrouchHeight), to = body - eye;
            float d = to.Size();
            if (d >= SpyIntelK.ViewRange) continue;
            if (d < SpyIntelK.EarshotWall) cost += (1f - (d / SpyIntelK.EarshotWall)) * SpyIntelK.NearStepCost;
            if (!InView(i, eye, body)) continue;
            if (light < 0f) light = graph.HasLight ? SvmMath.Clamp(graph.LightOf(node), 0f, 1f) : SpyIntelK.UnknownLight;
            float cos = d > 1f ? (to | ahead) / d : 1f;
            cost += (1f - (d / SpyIntelK.ViewRange)) * (SpyIntelK.DarkShare + ((1f - SpyIntelK.DarkShare) * AiSight.LitStrength(light, d, Difficulty))) *
                (cos > 0.6f ? 1f : cos > -0.2f ? 0.6f : 0.35f) * SpyIntelK.ViewStepCost;
        }

        return cost * _wayScale;
    }

    /// <summary><see cref="TripDanger"/> at full caution with fresh views (tests).</summary>
    internal float TripCostAt(int node, float now)
    {
        _wayScale = 1f;
        _wayBuiltScale = -1f;
        GatherViews(now);
        return TripDanger(node);
    }

    /// <summary>The line from a merc's eye to a place, traced once for each block and look.</summary>
    private bool InView(int view, FVector eye, FVector body)
    {
        const float cell = SpyIntelK.LineCell;
        var key = (view, (int)MathF.Floor(body.X / cell), (int)MathF.Floor(body.Y / cell), (int)MathF.Floor(body.Z / cell));
        if (_viewLines.TryGetValue(key, out bool open)) return open;
        World.ChargeWork(AiK.TraceWork);
        return _viewLines[key] = World.LineOpen(eye, body);
    }
}

/// <summary>Constants of what the spies are told and of the views they avoid (play choices).</summary>
[Provenance(ProvenanceKind.Estimated, "Bot play choice: OpenSCCT's own help for spy bots, no game values")]
public static class SpyIntelK
{
    /// <summary>Contact confidence of a rough report.</summary>
    public const float ReportConfidence = 0.6f;

    /// <summary>Spies keep quiet within these distances of a merc, with an open line and through walls (uu).</summary>
    public const float EarshotOpen = 1300f, EarshotWall = 620f;

    /// <summary>Above this nerve a spy neither walks quietly nor waits for a guard.</summary>
    public const float HastyNerve = 0.8f;

    /// <summary>Spies wait for a guard between these distances from the objective (uu).</summary>
    public const float WaitNear = 700f, WaitFar = 2000f;

    /// <summary>A merc this near to the objective counts as its guard (uu).</summary>
    public const float WaitGuard = 900f;

    /// <summary>A hack shorter than this is not worth the alarm (s).</summary>
    public const float WorthSeconds = 2.5f;

    /// <summary>The longest wait, and the time until the spy may wait there again (s).</summary>
    public const float WaitSeconds = 20f, WaitAgainSeconds = 40f;

    /// <summary>Reach of a merc's view (uu).</summary>
    public const float ViewRange = 2500f;

    /// <summary>Largest extra cost of a step in a merc's view, and of one beside a merc but out of sight (uu).</summary>
    public const float ViewStepCost = 300f, NearStepCost = 60f;

    /// <summary>The share of the view cost that is left in full darkness, and the light assumed on a map without light data.</summary>
    public const float DarkShare = 0.1f, UnknownLight = 0.6f;

    /// <summary>One line is traced for each block of this size (uu).</summary>
    public const float LineCell = 96f;
}
