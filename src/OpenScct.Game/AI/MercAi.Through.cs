using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>The merc bots' use of thin cover (play choices unless said otherwise).</summary>
public static class ThroughK
{
    /// <summary>Seconds after a spy was last in sight, or last heard or called out, in which a burst through his cover is worth it.</summary>
    public const float SeenSeconds = 2.5f, HeardSeconds = 1.5f;

    /// <summary>A heard or told place has to be this sure.</summary>
    public const float HeardConfidence = 0.5f;

    /// <summary>No blind bursts further than this (uu): the falloff and the aim error leave little of them.</summary>
    public const float Range = 1800f;

    /// <summary>A bullet flies on behind the spy: what stands within this (uu) of him counts too.</summary>
    public const float BeyondRange = 700f;

    /// <summary>An object with no more hit points than this breaks in a burst; the merc shoots on through it.</summary>
    public const int BreakableHitPoints = 60;

    /// <summary>Seconds one decision to shoot at a contact through cover, or not to, holds.</summary>
    public const float RollSeconds = 4f;

    /// <summary>Seconds between looks at whether EMF would show what the normal view does not.</summary>
    public const float EmfLookSeconds = 0.25f;

    /// <summary>A contact older than this (s) is no reason for a look through its cover.</summary>
    public const float EmfContactSeconds = 8f;

    /// <summary>A spy heard this lately (s) in a place in plain view, and not to be seen there, may be in his suit.</summary>
    public const float HeardNearSeconds = 2f;

    /// <summary>The light a place needs before nobody in it is strange.</summary>
    public const float LitPlace = 0.4f;

    /// <summary>How often a merc who could shoot through cover does.</summary>
    public static float Willingness(AiSkill skill) => skill switch
    {
        AiSkill.Easy => 0.1f,
        AiSkill.Normal => 0.35f,
        AiSkill.Hard => 0.7f,
        _ => 0.95f,
    };

    /// <summary>The bursts he spends on it.</summary>
    public static int Bursts(AiSkill skill) => 1 + (int)skill;
}

/// <summary>
/// What a bullet of the mercs meets on its way to a place out of sight, by the shot's own trace (docs/AI.md, "Seeing
/// and shooting through cover").
/// </summary>
public static class ThroughShot
{
    /// <summary>
    /// True when a burst from <paramref name="from"/> reaches <paramref name="target"/>: along the way only what the
    /// shot passes (the trace leaves out bBulletGoTru actors; one fake ceiling) or breaks in a burst. Never where it
    /// would hit something that blows up or an objective's device, up to <see cref="ThroughK.BeyondRange"/> behind the
    /// target.
    /// </summary>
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
                // Whatever else stops it: a wall behind him is where the bullets should end.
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

    /// <summary>A mercs' burst clears <paramref name="o"/> out of the way, and it does no harm going.</summary>
    public static bool Breaks(SGamePlayObject o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return o.HitPoints <= ThroughK.BreakableHitPoints && !Blows(o) && NavOpenings.Opens(o) && NavOpenings.BrokenBy(o, spy: false);
    }

    /// <summary>A shot from <paramref name="from"/> towards <paramref name="target"/> would hit something that is never shot at on a guess.</summary>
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

    /// <summary>Never shot at on a guess: what blows up, and the objectives' own devices.</summary>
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

    /// <summary>Bursts fired through cover at a spy out of sight (diagnostics).</summary>
    public int ThroughBursts { get; private set; }

    /// <summary>EMF looks begun at a place behind something see-through (diagnostics).</summary>
    public int ThroughSweeps { get; private set; }

    /// <summary>
    /// Thin cover between him and a spy: burst through it at a spy who was there a moment ago, or stand and look through it
    /// in EMF. True while it has the merc.
    /// </summary>
    private bool ThroughCover(float now, ref AiPlan plan)
    {
        if (Goal is not (GInvestigate or GRespond or GGuard or GAlarm) || OpeningWay || Pawn.Physics != EPhysics.PHYS_Walking) return false;
        if (_investigating is { Visible: false } c && ShootThrough(c, now, ref plan)) return true;
        if (_emfAtSpot && now < _emfUntil && Goal == GInvestigate && _investigating is { Visible: false })
        {
            // The short look through the cover: he stands and keeps it in view.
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
            // In the open he can see the place, and nobody is there.
            bool worth = !World.LineOpen(eye, target) && !World.SmokeBetween(eye, target) && !TeammateInTheWay(beyond) &&
                ThroughShot.Reaches(World, Pawn, gun.GetFireStart(), target, _throughHits);
            if (worth && !rolled)
            {
                // Only a real chance is rolled for.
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

    /// <summary>
    /// Where <paramref name="c"/> was a moment ago, as the merc knows it: the body he last saw, or a place he heard or
    /// was told (not while he sets up his mines, which noises do not draw him off). Never where the spy is now.
    /// </summary>
    private bool RememberedPlace(AiContact c, float now, out FVector place)
    {
        place = default;
        if (c.Pose is { Alive: true } pose && now - c.PoseTime <= ThroughK.SeenSeconds) place = pose.Body;
        else if (!(Goal == GGuard && SettingUp(now)) && c.Source is AiContactSource.Heard or AiContactSource.Told or AiContactSource.Sign &&
                 now - c.Time <= ThroughK.HeardSeconds && c.Confidence >= ThroughK.HeardConfidence) place = c.Position;
        else return false;
        return (place - Pawn.Location).SizeSquared() < ThroughK.Range * ThroughK.Range;
    }

    /// <summary>
    /// A reason to look through EMF on the way: the place the spy was at, or the one the search is at, is
    /// behind something EMF sees through; or he was heard a moment ago in a lit place in plain view with nobody to be
    /// seen in it.
    /// </summary>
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
        // In view or not: he knows the place, and turns to it for the look.
        if ((place - eye).Size() > AiEmfView.FogStart || World.LineOpen(eye, place) || World.SmokeBetween(eye, place) ||
            World.EmfThrough(eye, place) <= 0f) return false;
        _emfSpot = place;
        _emfAtSpot = true;
        ThroughSweeps++;
        return true;
    }
}
