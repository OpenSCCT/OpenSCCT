using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>Tuning for a merc who keeps firing when the spy they aim at suddenly vanishes.</summary>
[Provenance(ProvenanceKind.Estimated, "Bot play choice: OpenSCCT's own numbers for firing at a spy who has just vanished")]
public static class BlindK
{
    /// <summary>A spy in the sights this recently was just lost (s).</summary>
    public const float JustLostSeconds = 0.35f;

    /// <summary>The merc counts as firing when the last burst was this recent (s).</summary>
    public const float FiringSeconds = 0.7f;

    /// <summary>A spy whose movement leaves the line within this time ran for cover (s).</summary>
    public const float CoverSeconds = 0.35f;

    /// <summary>How long the merc keeps firing where a spy vanished (s): worst and best shot.</summary>
    public const float VanishLeast = 0.8f, VanishMost = 2.4f;

    /// <summary>Aim error there at first (degrees), and its growth per second: worst and best shot.</summary>
    public const float VanishErrorWorst = 9f, VanishErrorBest = 1.2f, VanishGrowWorst = 9f, VanishGrowBest = 2.5f;

    /// <summary>Wild fire through cover: duration (s), first error and its growth a second (degrees).</summary>
    public const float WildLeast = 0.6f, WildMost = 1.6f, WildErrorWorst = 9f, WildErrorBest = 4f, WildGrow = 7f;

    /// <summary>Without wild fire the merc stops shooting after this long (s), drawn between the two.</summary>
    public const float StopLeast = 0.12f, StopMost = 0.6f;

    /// <summary>Chance of wild fire by <see cref="AiTrait.BlindFire"/>: none at 0, then the four skills.</summary>
    public static float WildChance(int blindFire)
    {
        ReadOnlySpan<float> at = [0f, 0.35f, 0.5f, 0.65f, 0.8f];
        int step = Math.Clamp(blindFire / 25, 0, 3);
        return SvmMath.Lerp(at[step], at[step + 1], SvmMath.Clamp((blindFire - (step * 25)) / 25f, 0f, 1f));
    }

    /// <summary>Share of its speed a vanished spy is assumed to lose per second.</summary>
    public const float DriftFade = 1.3f;

    /// <summary>Farthest range for blind fire (uu).</summary>
    public const float Range = 2200f;

    /// <summary>Seconds between new aim errors, and between checks that a bullet still gets there.</summary>
    public const float ScatterSeconds = 0.14f, CheckSeconds = 0.12f;

    /// <summary>Distance from which a merc who lost sight of a spy backs away from the place (uu).</summary>
    public const float BackOff = 320f;
}

public sealed partial class MercAi
{
    private enum BlindPhase : byte
    {
        None,

        /// <summary>Firing at the place, or along the path, of a spy who vanished in front of the merc.</summary>
        Vanished,

        /// <summary>Firing wildly at a spy seen through cover.</summary>
        Wild,

        /// <summary>Still firing for a moment before reacting.</summary>
        Stopping,
    }

    private AiContact? _aimedAt, _blindFor;
    private float _aimedSeenAt = -100f, _firedAt = -100f;
    private BlindPhase _blind;
    private float _blindSince, _blindFrom, _blindUntil, _blindErrorAt = -100f, _blindCheckAt = -100f;
    private bool _blindReaches;
    private FVector _blindAt, _blindWay;

    /// <summary>Times the merc kept firing at a vanished spy, fired wildly, and only stopped (diagnostics).</summary>
    public int VanishRuns { get; private set; }

    public int WildRuns { get; private set; }

    public int LateStops { get; private set; }

    /// <summary>Where the merc fires at a spy no longer seen, or null (tests).</summary>
    internal FVector? BlindPoint => _blind == BlindPhase.None ? null : BlindPlace(World.Now);

    /// <summary>How willing the merc is to shoot at unseen spies, from the skill or the host's setting.</summary>
    private float BlindWill => Traits[AiTrait.BlindFire] is { } set ? AiTraits.Between(set, 0f, d => ThroughK.Willingness(d.Skill)) : ThroughK.Willingness(Difficulty.Skill);

    /// <summary>A shot at the last seen body after smoke came up, within <paramref name="maxAge"/> s.</summary>
    private bool SmokeShot(AiContact c, float now, out FVector point, float maxAge = 2.5f)
    {
        point = default;
        if (Traits[AiTrait.BlindFire] is { } set)
        {
            if (set == 0) return false;
            maxAge *= SvmMath.Lerp(.25f, 1.25f, set / 100f);
        }

        return MercSmokeTactics.LastSeenShot(World, AiSight.Eye(Pawn), c, now, out point, maxAge);
    }

    private int BlindValue => Traits[AiTrait.BlindFire] ?? 25 * ((int)Difficulty.Skill + 1);

    /// <summary>How well the merc follows a vanished target's path, 0 to 1. The worst fire where the spy was.</summary>
    private float Steadiness => SvmMath.Clamp(Difficulty.LeadFactor, 0f, 1f);

    /// <summary>Notes that this spy is in the merc's sights now.</summary>
    private void KeepsAim(AiContact c, float now)
    {
        _aimedAt = c;
        _aimedSeenAt = now;
        if (_burstStart >= 0f || Pc.bFire != 0) _firedAt = now;
    }

    /// <summary>Tracks every spy the merc has made out, so blind fire also works outside a fight.</summary>
    private void NoteSeen(float now)
    {
        if (_blind != BlindPhase.None || Goal == GEngage && _aimedAt is { Visible: true }) return;
        AiContact? best = null;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (!c.BodyVisible || !c.Confirmed || c.Pose is { Alive: false } or { Downed: true }) continue;
            if (best is null || (c.Position - Pawn.Location).SizeSquared() < (best.Position - Pawn.Location).SizeSquared()) best = c;
        }

        if (best is null) return;
        _aimedAt = best;
        _aimedSeenAt = now;
    }

    private void DropBlindFire()
    {
        _blind = BlindPhase.None;
        _blindFor = null;
    }

    /// <summary>Reacts to a target that vanishes: fires along its last path, or wildly, or stops late.</summary>
    private bool BlindFire(float now, ref AiPlan plan)
    {
        if (_blind == BlindPhase.None && !BeginBlindFire(now)) return false;
        if (_blindFor is not { } c || c.Visible && c.Confirmed || now >= _blindUntil || Goal is GFrag or GFinish or GDefuse || _target is { Visible: true, Confirmed: true } ||
            OpeningWay || Pawn.Physics != EPhysics.PHYS_Walking || Pawn.MyWeapon is not SWeaponDefense { ClipAmmo: > 0 } gun)
        {
            EndBlindFire();
            return false;
        }

        // Somebody has heard the spy since: fire there.
        if (c.Time > _blindFrom && c.Source is not AiContactSource.Seen && c.Confidence >= ThroughK.HeardConfidence)
        {
            _blindFrom = c.Time;
            _blindAt = c.Position;
            _blindWay = c.Drift;
        }

        FVector place = BlindPlace(now);
        if (now - _blindCheckAt >= BlindK.CheckSeconds)
        {
            _blindCheckAt = now;
            FVector from = gun.GetFireStart();
            _blindReaches = _blind == BlindPhase.Stopping ? !ThroughShot.Harms(World, Pawn, from, place, _throughHits)
                : ThroughShot.Reaches(World, Pawn, from, place, _throughHits);
        }

        if (!_blindReaches || World.SmokeBetween(AiSight.Eye(Pawn), place))
        {
            EndBlindFire();
            return false;
        }

        float lost = now - _blindSince, steady = Steadiness;
        float error = _blind switch
        {
            BlindPhase.Vanished => SvmMath.Lerp(BlindK.VanishErrorWorst, BlindK.VanishErrorBest, steady) +
                (lost * SvmMath.Lerp(BlindK.VanishGrowWorst, BlindK.VanishGrowBest, steady)),
            BlindPhase.Wild => SvmMath.Lerp(BlindK.WildErrorWorst, BlindK.WildErrorBest, steady) + (lost * BlindK.WildGrow),
            _ => Difficulty.AimSettledDegrees + 1f,
        };
        if (now - _blindErrorAt >= BlindK.ScatterSeconds)
        {
            _blindErrorAt = _errorAt = now;
            _errorYaw = (Bot.Random.FRand() + Bot.Random.FRand() - 1f) * error;
            _errorPitch = (Bot.Random.FRand() + Bot.Random.FRand() - 1f) * error * 0.6f;
        }

        plan.Keys = default;
        plan.MoveYaw = null;
        Aim(place, ref plan);
        if (_blind == BlindPhase.Vanished && GoesAtPlace(place, now, ref plan)) return true;
        if (_blind != BlindPhase.Stopping && (place - Pawn.Location).Size() < BlindK.BackOff) plan.Keys.BT_Down = 1;
        // The merc had to make the spy out first, so a spy gone sooner gives a later shot.
        if (c.VisibleSince >= 0f && now - c.VisibleSince < Bot.ReactionTime) return true;
        Shoot(now, place, error, ref plan, reaches: true);
        return true;
    }

    private bool BeginBlindFire(float now)
    {
        if (_aimedAt is not { } c || c.Visible && c.Confirmed) return false;
        _aimedAt = null;
        FVector eye = AiSight.Eye(Pawn);
        if (now - _aimedSeenAt > BlindK.JustLostSeconds || AiMemory.IsDead(c.Pawn) || c.Pose is { Alive: false } or { Downed: true } ||
            (c.Position - eye).Size() > BlindK.Range || World.SmokeBetween(eye, c.Position)) return false;
        bool firing = _aimedSeenAt - _firedAt < BlindK.FiringSeconds;
        _blindFor = c;
        _blindSince = _blindFrom = c.LastConfirmedAt;
        _blindAt = c.Position - new FVector(0f, 0f, Bot.Personality.AimHeight);
        _blindWay = c.Velocity;
        _blindCheckAt = _blindErrorAt = -100f;
        _errorYaw = _errorPitch = 0f;
        float brave = 1f + (.25f * Traits.Lean(AiTrait.Aggression));
        int will = BlindValue;
        // Extend the last movement. A spy who would be behind a corner or crate by now is out of sight, not vanished.
        FVector by = c.Position + new FVector(c.Velocity.X, c.Velocity.Y, 0f) * BlindK.CoverSeconds;
        // At Blind fire 0 the merc only takes a moment to stop.
        if (will > 0 && World.LineOpen(eye, c.Position) && World.LineOpen(eye, by) && World.LineOpen(c.Position, by) &&
            AiSight.InView(c.Position - eye, Pc.Rotation, Pc.FovAngle))
        {
            // The place is in plain view and empty.
            _blind = BlindPhase.Vanished;
            VanishRuns++;
            _goesAtPlace = !LastLife && Difficulty.MeleeUse > 0f && Traits.Lean(AiTrait.Caution) < NoChargeCaution &&
                ProbeRandom.FRand() < Difficulty.MeleeUse * FightMelee;
            Suspect(c, c.Position, now);
            _blindUntil = now + (SvmMath.Lerp(BlindK.VanishLeast, BlindK.VanishMost, Steadiness) * Bot.Random.RandRange(.8f, 1.2f) * brave *
                (Traits[AiTrait.BlindFire] is null ? 1f : SvmMath.Lerp(.5f, 1.3f, will / 100f))) +
                SvmMath.Max(0f, Bot.ReactionTime - (now - c.VisibleSince));
            return true;
        }

        if (!firing)
        {
            _blindFor = null;
            return false;
        }

        if (Bot.Random.FRand() < BlindK.WildChance(will) * brave && !World.LineOpen(eye, by) && ThroughShot.Reaches(World, Pawn, eye, by, _throughHits))
        {
            _blind = BlindPhase.Wild;
            WildRuns++;
            _blindUntil = now + (Bot.Random.RandRange(BlindK.WildLeast, BlindK.WildMost) * brave);
            return true;
        }

        _blind = BlindPhase.Stopping;
        LateStops++;
        _blindUntil = now + SvmMath.Clamp(Bot.ReactionTime * Bot.Random.RandRange(.7f, 1.1f), BlindK.StopLeast, BlindK.StopMost);
        return true;
    }

    private void EndBlindFire()
    {
        // Anything heard or remembered later is handled by ThroughCover and the search.
        DropBlindFire();
        _burstStart = -1f;
    }

    /// <summary>Where the merc assumes the spy is: the last place plus some movement.</summary>
    private FVector BlindPlace(float now)
    {
        if (_blind == BlindPhase.Stopping) return _blindAt;
        float gone = SvmMath.Max(0f, now - _blindFrom);
        float share = _blind == BlindPhase.Vanished ? SvmMath.Lerp(.25f, 1f, Steadiness) : 1f;
        FVector way = new FVector(_blindWay.X, _blindWay.Y, 0f) * (share * (1f - SvmMath.Exp(-BlindK.DriftFade * gone)) / BlindK.DriftFade);
        if (way.SizeSquared() < 1f) return _blindAt;
        // Stop at walls.
        FVector on = _blindAt + way;
        return World.Collision.LineCheck(out FCheckResult hit, null, on, _blindAt, default, AiWorld.SightFlags)
            ? _blindAt + (way * SvmMath.Max(0f, hit.Time - .1f)) : on;
    }
}
