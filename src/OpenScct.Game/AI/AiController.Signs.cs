using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>Signs that give a spy away without showing them. These are bot choices, not game values.</summary>
public static class SignK
{
    /// <summary>How long (s) and how far (uu) a puff of ceiling dust can be seen.</summary>
    public const float DustSeconds = 0.8f, DustRange = 1800f;

    /// <summary>Thickest tile that dust falls through (uu).</summary>
    public const float TileDepth = 48f;

    /// <summary>Confidence a puff of dust gives that a spy is there.</summary>
    public const float DustConfidence = 0.65f;

    /// <summary>Farthest a laser dot is noticed (uu).</summary>
    public const float DotRange = 1500f;

    /// <summary>A break shorter than this (s) still counts as the same laser.</summary>
    public const float LaserGapSeconds = 1.5f;

    /// <summary>How long a laser speeds up the reaction to a spy camera (s), and the share of the time left.</summary>
    public const float LaserAlertSeconds = 4f, LaserAlertShare = 0.75f;

    /// <summary>How long the merc keeps looking at the dust (s).</summary>
    public const float LookSeconds = 1.6f;

    /// <summary>Chance of noticing a puff of dust in view.</summary>
    public static float DustNotice(AiSkill skill) => skill switch
    {
        AiSkill.Easy => 0.25f,
        AiSkill.Normal => 0.5f,
        AiSkill.Hard => 0.75f,
        _ => 0.9f,
    };
}

/// <summary>Thin-ceiling dust and a spy pistol's laser in the merc's own view (docs/AI.md, "Signs").</summary>
public sealed partial class AiController
{
    private float _laserAt = -100f, _dustJudged = -100f;

    /// <summary>When dust was last seen, and where to look because of it.</summary>
    public float SignAt { get; private set; } = -100f;

    public FVector SignPosition { get; private set; }

    /// <summary>Puffs of dust and lasers noticed (diagnostics).</summary>
    public int DustSeen { get; private set; }

    public int LasersSeen { get; private set; }

    private void SeeSigns(FVector eye, FRotator view, AiVisionMode mode, float now)
    {
        foreach (Pawn enemy in Enemies)
        {
            // A visible spy needs no signs.
            if (enemy is not SPawnAttaque { Health: > 0, bDeleteMe: false } spy || Memory.Find(spy) is { Visible: true, Confirmed: true }) continue;
            SeeDust(spy, eye, view, mode, now);
            SeeLaser(spy, eye, view, now);
        }
    }

    private void SeeDust(SPawnAttaque spy, FVector eye, FRotator view, AiVisionMode mode, float now)
    {
        // EMF draws no particles, and cold dust does not show in thermal.
        if (mode is AiVisionMode.Emf or AiVisionMode.Thermal || spy.CeilingDustTime <= _dustJudged || now - spy.CeilingDustTime > SignK.DustSeconds) return;
        FVector dust = spy.CeilingDustAt;
        FVector to = dust - eye;
        if (to.SizeSquared() > SignK.DustRange * SignK.DustRange || !AiSight.InView(to, view, Controller.FovAngle) ||
            !DustInLine(eye, dust) || World.SmokeBetween(eye, dust)) return;
        _dustJudged = spy.CeilingDustTime;
        if (Random.FRand() >= SignK.DustNotice(Difficulty.Skill)) return;
        DustSeen++;
        FVector place = dust + new FVector(0f, 0f, AiK.SpyCrouchHeight);
        Memory.Report(spy, place, now, SignK.DustConfidence, AiContactSource.Sign);
        SignAt = now;
        SignPosition = place;
    }

    /// <summary>True with an open line to the dust or to the underside of its tile.</summary>
    private bool DustInLine(FVector eye, FVector dust)
    {
        if (!World.Collision.LineCheck(out FCheckResult hit, null, dust, eye, default, AiWorld.SightFlags)) return true;
        return !hit.bFakeBackdrop && (ESurfaceType)hit.SurfaceType == ESurfaceType.SURFACE_FakeCeiling &&
            NavFollower.Horizontal(hit.Location - dust) < 2f * SignK.TileDepth && MathF.Abs(hit.Location.Z - dust.Z) < SignK.TileDepth;
    }

    /// <summary>Notices a spy's laser dot or beam. The merc does not turn to it.</summary>
    private void SeeLaser(SPawnAttaque spy, FVector eye, FRotator view, float now)
    {
        if (spy.WeaponDummy is not SWeaponAttaque { bLaserOn: true, bDeleteMe: false } pistol) return;
        FCoords hand = CombatServices.Ports(pistol).BoneCoords(pistol, SWeaponDefense.FxBone);
        FVector start = SWeaponAttaque.LaserStartOn(hand, spy.WeaponLoaded == 7);
        (FVector dot, Actor? on) = pistol.LaserHit(spy, start, start + hand.XAxis * pistol.ShootingRange);
        // Slightly off the wall, so the wall does not block the trace.
        FVector shown = dot - (dot - start).SafeNormal() * 6f;
        bool onMe = ReferenceEquals(on, _pawn);
        FVector seen = onMe ? start : shown;
        FVector to = seen - eye;
        if (!onMe && (on is null || to.SizeSquared() > SignK.DotRange * SignK.DotRange) || !AiSight.InView(to, view, Controller.FovAngle) ||
            !World.LineOpen(eye, seen) || World.SmokeBetween(eye, seen)) return;

        if (now - _laserAt > SignK.LaserGapSeconds) LasersSeen++;
        _laserAt = now;
    }

    /// <summary>Reaction time to a spy camera and its gas. Shorter just after seeing a laser.</summary>
    internal float CameraReactionTime(float now) => ReactionTime * LaserAlert(now);

    /// <summary>Share of the usual reaction time used for a spy camera.</summary>
    internal float LaserAlert(float now) => now - _laserAt < SignK.LaserAlertSeconds ? SignK.LaserAlertShare : 1f;
}
