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

    /// <summary>How sure a puff of dust, and a laser, make him that a spy is there.</summary>
    public const float DustConfidence = 0.65f, LaserConfidence = 0.6f;

    /// <summary>The laser's dot is a small thing: no further than this (uu) from him.</summary>
    public const float DotRange = 1500f;

    /// <summary>A break in the laser shorter than this (s) is the same laser.</summary>
    public const float LaserGapSeconds = 1.5f;

    /// <summary>He watches the dot this long (s) before he looks for the hand behind it.</summary>
    public const float DotWatchSeconds = 0.7f;

    /// <summary>How far off his guess at the laser's source is, as a share of the distance.</summary>
    public const float SourceBlur = 0.15f;

    /// <summary>He keeps his eyes on a sign for this long (s) after it was last there.</summary>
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
/// laser of his pistol. Both are judged from the merc's own view, as a player would notice them (docs/AI.md, "Signs").
/// </summary>
public sealed partial class AiController
{
    private SBasePawn? _laserFrom;
    private float _laserSince = -100f, _laserLast = -100f, _dustJudged = -100f;
    private FVector _laserBlur;

    /// <summary>When the last sign was seen, and where he looks because of it.</summary>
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
    /// The laser of the spy's pistol: its red dot near him, which every machine draws, or the laser on himself from
    /// somewhere in his view. He watches the dot, then looks along it for the spy; where that is he can only guess.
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

        float distance = (start - eye).Size();
        if (!ReferenceEquals(_laserFrom, spy) || now - _laserLast > SignK.LaserGapSeconds)
        {
            _laserFrom = spy;
            _laserSince = now;
            float blur = distance * SignK.SourceBlur;
            _laserBlur = new FVector(Random.RandRange(-blur, blur), Random.RandRange(-blur, blur), 0f);
            LasersSeen++;
        }

        _laserLast = now;
        float watched = now - _laserSince;
        if (watched < ReactionTime) return;
        FVector source = start + _laserBlur;
        SignAt = now;
        SignPosition = onMe || watched > ReactionTime + SignK.DotWatchSeconds ? source : shown;
        Memory.Report(spy, source, now, SignK.LaserConfidence, AiContactSource.Sign);
    }
}
