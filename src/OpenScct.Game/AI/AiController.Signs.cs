using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>What gives a spy away on a merc's screen without showing him (play choices).</summary>
public static class SignK
{
    /// <summary>A puff of ceiling dust can be made out for this long (s), and from no further than this (uu).</summary>
    public const float DustSeconds = 0.8f, DustRange = 1800f;

    /// <summary>The tile a puff falls through is no thicker than this (uu).</summary>
    public const float TileDepth = 48f;

    /// <summary>How sure a puff of dust makes him that a spy is there.</summary>
    public const float DustConfidence = 0.65f;

    /// <summary>The laser's dot is a small thing: no further than this (uu) from him.</summary>
    public const float DotRange = 1500f;

    /// <summary>A break in the laser shorter than this (s) is the same laser.</summary>
    public const float LaserGapSeconds = 1.5f;

    /// <summary>A laser on his screen makes him quicker with a spy camera for this long (s), by this share of his reaction time.</summary>
    public const float LaserAlertSeconds = 4f, LaserAlertShare = 0.75f;

    /// <summary>He keeps his eyes on the dust for this long (s) after it was last there.</summary>
    public const float LookSeconds = 1.6f;

    /// <summary>How often a puff of dust in view is noticed.</summary>
    public static float DustNotice(AiSkill skill) => skill switch
    {
        AiSkill.Easy => 0.25f,
        AiSkill.Normal => 0.5f,
        AiSkill.Hard => 0.75f,
        _ => 0.9f,
    };
}

/// <summary>
/// Signs of a spy a merc sees without seeing the spy: the dust his running feet shake out of a thin ceiling, and the
/// laser of his pistol. He looks up at the dust; the laser only makes him quicker with a spy camera. Both are judged from the merc's own view, as a player would notice them (docs/AI.md, "Signs").
/// </summary>
public sealed partial class AiController
{
    private float _laserAt = -100f, _dustJudged = -100f;

    /// <summary>When the last dust was seen, and where he looks because of it.</summary>
    public float SignAt { get; private set; } = -100f;

    public FVector SignPosition { get; private set; }

    /// <summary>Puffs of dust and lasers noticed (diagnostics).</summary>
    public int DustSeen { get; private set; }

    public int LasersSeen { get; private set; }

    private void SeeSigns(FVector eye, FRotator view, AiVisionMode mode, float now)
    {
        foreach (Pawn enemy in Enemies)
        {
            // In plain sight he needs no sign of him.
            if (enemy is not SPawnAttaque { Health: > 0, bDeleteMe: false } spy || Memory.Find(spy) is { Visible: true, Confirmed: true }) continue;
            SeeDust(spy, eye, view, mode, now);
            SeeLaser(spy, eye, view, now);
        }
    }

    private void SeeDust(SPawnAttaque spy, FVector eye, FRotator view, AiVisionMode mode, float now)
    {
        // EMF draws no particles; cold dust does not show in thermal.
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

    /// <summary>An open line to the dust, or to the underside of the tile it falls from.</summary>
    private bool DustInLine(FVector eye, FVector dust)
    {
        if (!World.Collision.LineCheck(out FCheckResult hit, null, dust, eye, default, AiWorld.SightFlags)) return true;
        return !hit.bFakeBackdrop && (ESurfaceType)hit.SurfaceType == ESurfaceType.SURFACE_FakeCeiling &&
            NavFollower.Horizontal(hit.Location - dust) < 2f * SignK.TileDepth && MathF.Abs(hit.Location.Z - dust.Z) < SignK.TileDepth;
    }

    /// <summary>
    /// The laser of the spy's pistol on his screen: its red dot near him, which every machine draws, or the laser on himself
    /// from somewhere in his view. He need not look at it, and he does not turn to it. It only makes him expect a spy camera.
    /// </summary>
    private void SeeLaser(SPawnAttaque spy, FVector eye, FRotator view, float now)
    {
        if (spy.WeaponDummy is not SWeaponAttaque { bLaserOn: true, bDeleteMe: false } pistol) return;
        FCoords hand = CombatServices.Ports(pistol).BoneCoords(pistol, SWeaponDefense.FxBone);
        FVector start = SWeaponAttaque.LaserStartOn(hand, spy.WeaponLoaded == 7);
        (FVector dot, Actor? on) = pistol.LaserHit(spy, start, start + hand.XAxis * pistol.ShootingRange);
        // A hand's width off the wall, so that the wall itself is not in the way.
        FVector shown = dot - (dot - start).SafeNormal() * 6f;
        bool onMe = ReferenceEquals(on, _pawn);
        FVector seen = onMe ? start : shown;
        FVector to = seen - eye;
        if (!onMe && (on is null || to.SizeSquared() > SignK.DotRange * SignK.DotRange) || !AiSight.InView(to, view, Controller.FovAngle) ||
            !World.LineOpen(eye, seen) || World.SmokeBetween(eye, seen)) return;

        if (now - _laserAt > SignK.LaserGapSeconds) LasersSeen++;
        _laserAt = now;
    }

    /// <summary>His reaction time to a spy camera and its gas: a little shorter with a laser on his screen just now.</summary>
    internal float CameraReactionTime(float now) => ReactionTime * LaserAlert(now);

    /// <summary>The share of his usual reaction time he takes over a spy camera.</summary>
    internal float LaserAlert(float now) => now - _laserAt < SignK.LaserAlertSeconds ? SignK.LaserAlertShare : 1f;
}
