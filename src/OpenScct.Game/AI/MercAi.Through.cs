using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>Firing and looking through thin cover. These are bot choices unless a value says otherwise.</summary>
public static class ThroughK
{
    /// <summary>How long after the last sign a burst through cover is worthwhile (s), seen and heard.</summary>
    public const float SeenSeconds = 2.5f, HeardSeconds = 1.5f;

    /// <summary>Lowest confidence of a heard or reported place.</summary>
    public const float HeardConfidence = 0.5f;

    /// <summary>Farthest blind burst (uu). Falloff and aim error leave little beyond it.</summary>
    public const float Range = 1800f;

    /// <summary>Bullets fly on, so what stands within this distance behind the spy counts too (uu).</summary>
    public const float BeyondRange = 700f;

    /// <summary>An object with at most this many hit points breaks in a burst, so the merc shoots through it.</summary>
    public const int BreakableHitPoints = 60;

    /// <summary>How long a decision to shoot through cover, or not to, holds (s).</summary>
    public const float RollSeconds = 4f;

    /// <summary>Seconds between checks whether EMF would show more than the normal view.</summary>
    public const float EmfLookSeconds = 0.25f;

    /// <summary>A contact older than this is no reason to look through cover (s).</summary>
    public const float EmfContactSeconds = 8f;

    /// <summary>A spy heard this recently in plain view, but not visible, may be cloaked (s).</summary>
    public const float HeardNearSeconds = 2f;

    /// <summary>Light at which an empty place where somebody was heard is suspicious.</summary>
    public const float LitPlace = 0.4f;

    /// <summary>Chance that a merc shoots through cover when possible.</summary>
    public static float Willingness(AiSkill skill) => skill switch
    {
        AiSkill.Easy => 0.1f,
        AiSkill.Normal => 0.35f,
        AiSkill.Hard => 0.7f,
        _ => 0.95f,
    };

    /// <summary>Bursts spent on it.</summary>
    public static int Bursts(AiSkill skill) => 1 + (int)skill;
}

/// <summary>What a bullet meets on its way (docs/AI.md, "Seeing and shooting through cover").</summary>
public static class ThroughShot
{
    /// <summary>True when a burst reaches the target through thin cover without hitting a device.</summary>
    public static bool Reaches(AiWorld world, Actor shooter, FVector from, FVector target, List<FCheckResult> hits)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(hits);
        FVector way = target - from;
        float distance = way.Size();
        if (distance < 1f) return false;
        FVector dir = way * (1f / distance);
        FVector end = target + dir * ThroughK.BeyondRange;
        FVector start = from;
        bool ceilingPassed = false;
        while (true)
        {
            world.ChargeWork(AiK.TraceWork);
            world.Collision.MultiLineCheck(hits, shooter, end, start, default, Combat.TraceHitZones.WorldFlags);
            bool again = false;
            foreach (FCheckResult hit in hits)
            {
                if (Forbidden(hit.Actor)) return false;
                bool before = ((hit.Location - from) | dir) < distance - AiK.PawnRadius;
                if (hit.Actor is SGamePlayObject o && Breaks(o)) continue;
                // Anything behind the target should stop the bullets.
                if (!before) return true;
                if (ceilingPassed || hit.bFakeBackdrop || (ESurfaceType)hit.SurfaceType != ESurfaceType.SURFACE_FakeCeiling) return false;
                ceilingPassed = true;
                start = hit.Location - hit.Normal * K.FakeCeilingExit;
                again = true;
                break;
            }

            if (!again) return true;
        }
    }

    /// <summary>True when a burst breaks <paramref name="o"/> without doing harm.</summary>
    public static bool Breaks(SGamePlayObject o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return o.HitPoints <= ThroughK.BreakableHitPoints && !Blows(o) && NavOpenings.Opens(o) && NavOpenings.BrokenBy(o, spy: false);
    }

    /// <summary>True when a shot would hit something in <see cref="Forbidden"/>.</summary>
    public static bool Harms(AiWorld world, Actor shooter, FVector from, FVector target, List<FCheckResult> hits)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(hits);
        world.ChargeWork(AiK.TraceWork);
        world.Collision.MultiLineCheck(hits, shooter, target, from, default, Combat.TraceHitZones.WorldFlags);
        foreach (FCheckResult hit in hits)
        {
            if (Forbidden(hit.Actor)) return true;
        }

        return false;
    }

    /// <summary>Never shot at on a guess: explosives and the objectives' own devices.</summary>
    public static bool Forbidden(Actor? actor) => actor is SObjectiveTrigger || actor is SGamePlayObject o && Blows(o);

    private static bool Blows(SGamePlayObject o)
    {
        if (!o.bDamageable || o.HitPoints <= 0) return false;
        if (o.bCanDamageActor && o.DamageActorRange > 0) return true;
        foreach (FSpawnInfo spawn in o.SpawnableObjects)
        {
            if (spawn.SpawnClass.ToString().Contains("Explosion", StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }
}

public sealed partial class MercAi
{
    private readonly List<FCheckResult> _throughHits = new();
    private AiContact? _throughFor;
    private float _throughRollUntil = -100f, _throughSince = -1f, _throughAt = -100f;
    private int _throughLeft;
    private float _emfLookAt = -100f;
    private FVector _emfSpot;
    private bool _emfAtSpot;

    /// <summary>Bursts fired through cover at a hidden spy (diagnostics).</summary>
    public int ThroughBursts { get; private set; }

    /// <summary>EMF looks started at a place behind something see-through (diagnostics).</summary>
    public int ThroughSweeps { get; private set; }

    /// <summary>Thin cover between the merc and a spy: fires through it, or looks through it in EMF.</summary>
    private bool ThroughCover(float now, ref AiPlan plan)
    {
        if (Goal is not (GInvestigate or GRespond or GGuard or GAlarm) || OpeningWay || Pawn.Physics != EPhysics.PHYS_Walking) return false;
        if (_investigating is { Visible: false } c && ShootThrough(c, now, ref plan)) return true;
        if (_emfAtSpot && now < _emfUntil && Goal == GInvestigate && _investigating is { Visible: false })
        {
            // A short look through the cover: stand still and watch it.
            LookAt(_emfSpot, ref plan);
            return true;
        }

        return false;
    }

    private bool ShootThrough(AiContact c, float now, ref AiPlan plan)
    {
        if (!ReferenceEquals(c, _throughFor))
        {
            _throughFor = c;
            _throughRollUntil = -100f;
            _throughSince = -1f;
        }

        if (!RememberedPlace(c, now, out FVector target))
        {
            _throughSince = -1f;
            return false;
        }

        bool rolled = now < _throughRollUntil;
        if (rolled && _throughLeft <= 0 && _burstStart < 0f || Pawn.MyWeapon is not SWeaponDefense { ClipAmmo: > 0 } gun) return false;
        if (now - _throughAt >= ThroughK.EmfLookSeconds)
        {
            _throughAt = now;
            FVector eye = AiSight.Eye(Pawn);
            FVector beyond = target + (target - eye).SafeNormal() * ThroughK.BeyondRange;
            // On an open line the merc can see that nobody is there.
            bool worth = !World.LineOpen(eye, target) && !World.SmokeBetween(eye, target) && !TeammateInTheWay(beyond) &&
                ThroughShot.Reaches(World, Pawn, gun.GetFireStart(), target, _throughHits);
            if (worth && !rolled)
            {
                // Only roll when there is a real chance.
                _throughRollUntil = now + ThroughK.RollSeconds;
                _throughLeft = Bot.Random.FRand() < BlindWill ? ThroughK.Bursts(Difficulty.Skill) : 0;
                if (_throughLeft == 0) return false;
            }

            if (!worth) _throughSince = -1f;
            else if (_throughSince < 0f) _throughSince = now;
        }

        if (_throughSince < 0f || _throughLeft <= 0 && _burstStart < 0f) return false;
        float spread = Spread(now);
        Aim(target, ref plan);
        if (now - _throughSince < Bot.ReactionTime) return true;
        int before = Bursts;
        Shoot(now, target, spread, ref plan, reaches: true);
        if (Bursts > before)
        {
            ThroughBursts++;
            _throughLeft--;
        }

        return true;
    }

    /// <summary>Where <paramref name="c"/> was a moment ago, as the merc knows it. Never the real position.</summary>
    private bool RememberedPlace(AiContact c, float now, out FVector place)
    {
        place = default;
        if (c.Pose is { Alive: true } pose && now - c.PoseTime <= ThroughK.SeenSeconds) place = pose.Body;
        else if (!(Goal == GGuard && SettingUp(now)) && c.Source is AiContactSource.Heard or AiContactSource.Told or AiContactSource.Sign &&
                 now - c.Time <= ThroughK.HeardSeconds && c.Confidence >= ThroughK.HeardConfidence) place = c.Position;
        else return false;
        return (place - Pawn.Location).SizeSquared() < ThroughK.Range * ThroughK.Range;
    }

    /// <summary>True when EMF is worth a look: behind see-through cover, or a noise with nobody in view.</summary>
    private bool EmfWouldShow(AiContact c, float now)
    {
        if (now - _emfLookAt < ThroughK.EmfLookSeconds) return false;
        _emfLookAt = now;
        FVector eye = AiSight.Eye(Pawn);
        if (now - c.Time < ThroughK.EmfContactSeconds && BehindSeeThrough(eye, c.Position)) return true;
        if (BehindSeeThrough(eye, _searchFloor + new FVector(0f, 0f, AiK.SpyCrouchHeight))) return true;
        return c.Source == AiContactSource.Heard && now - c.Time < ThroughK.HeardNearSeconds &&
            (c.Position - eye).Size() < MercAiK.VanishRange && AiSight.InView(c.Position - eye, Pc.Rotation, Pc.FovAngle) &&
            World.LightAround(c.Position - new FVector(0f, 0f, AiK.SpyCrouchHeight)) > ThroughK.LitPlace &&
            World.LineOpen(eye, c.Position) && !World.SmokeBetween(eye, c.Position);
    }

    private bool BehindSeeThrough(FVector eye, FVector place)
    {
        // The merc turns to a known place for the look, in view or not.
        if ((place - eye).Size() > AiEmfView.FogStart || World.LineOpen(eye, place) || World.SmokeBetween(eye, place) ||
            World.EmfThrough(eye, place) <= 0f) return false;
        _emfSpot = place;
        _emfAtSpot = true;
        ThroughSweeps++;
        return true;
    }
}
