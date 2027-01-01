using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>Small habits: reloading in a quiet moment and shooting a spy camera the merc notices.</summary>
public sealed partial class MercAi
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: nobody about for this long before a half full clip is changed")]
    private const float QuietSeconds = 3f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a sticky camera is noticed and shot from this far")]
    private const float CamShotNear = 130f, CamShotFar = 1300f;

    private const int CamShotTries = 4;

    private float _quietSince = -1f, _reloadNext = -100f;
    private SStickyCam? _stickySeen, _stickyLeft;
    private float _stickySeenAt = -100f, _stickyLookNext = -100f, _stickyLastSeen = -100f;
    private int _stickyShots;
    private float _smallAimSince = -1f, _smallShotAt = -10f;

    /// <summary>Clips changed before they were empty, and shots at spy cameras (diagnostics).</summary>
    public int EarlyReloads { get; private set; }

    public int CamShots { get; private set; }

    /// <summary>Reloads a partly used clip when nothing is going on. Better mercs do it with a fuller clip.</summary>
    private void TacticalReload(float now, ref AiPlan plan)
    {
        bool quiet = Goal is GGuard or GErrand && _alert is null && _bomb is null && !_trapApproach && !Pc.bBinocularVision && now - Bot.HurtAt > 6f;
        foreach (AiContact c in Bot.Memory.Contacts) quiet &= !c.Visible && c.Confidence < 0.3f;
        if (!quiet)
        {
            _quietSince = -1f;
            return;
        }

        if (_quietSince < 0f) _quietSince = now;
        if (now - _quietSince < QuietSeconds * Bot.Personality.Tempo || now < _reloadNext ||
            Pawn.MyWeapon is not SWeaponDefense { ClipAmmo: > 0 } gun || gun.Ammo <= gun.ClipAmmo ||
            gun.ClipAmmo >= gun.ClipMaxAmmo * (0.3f + (0.15f * (int)Difficulty.Skill)) || !GrenadeWeaponReady()) return;
        _reloadNext = now + 5f;
        plan.Keys.bReload = 1;
        EarlyReloads++;
    }

    /// <summary>Fires single shots at a visible sticky camera. Noticing it is rolled once per camera.</summary>
    private bool ShootStickyCam(float now, ref AiPlan plan)
    {
        if (_target is not null || _alert is not null || _bomb is not null || Goal is not (GGuard or GInvestigate or GErrand) || _trapApproach || OpeningWay ||
            _investigating is { Visible: true } || Pawn.Physics != EPhysics.PHYS_Walking || now - Bot.HurtAt < 2f || Pc.bBinocularVision ||
            Pawn.MyWeapon is not SWeaponDefense { ClipAmmo: > 0 })
        {
            _stickySeen = null;
            return false;
        }

        if (now >= _stickyLookNext)
        {
            _stickyLookNext = now + 0.3f;
            LookForCam(now);
        }

        if (_stickySeen is not { bDeleteMe: false } cam || now - _stickySeenAt < Bot.CameraReactionTime(now) * 2f) return false;
        if (now - _stickyLastSeen > 1.5f || _stickyShots >= CamShotTries)
        {
            _stickyLeft = cam;
            _stickySeen = null;
            return false;
        }

        Follower.Clear();
        plan.Keys = default;
        if (!ShootSmall(cam.Location, now, ref plan)) return true;
        _stickyShots++;
        CamShots++;
        return true;
    }

    private void LookForCam(float now)
    {
        FVector eye = AiSight.Eye(Pawn);
        SStickyCam? best = null;
        float bestD = CamShotFar;
        foreach (SStickyCam cam in World.Level.DynamicActors<SStickyCam>())
        {
            float d = (cam.Location - eye).Size();
            if (cam is SCamNetwork || cam.bDeleteMe || ReferenceEquals(cam, _stickyLeft) || d < CamShotNear || d >= bestD ||
                !AiSight.InView(cam.Location - eye, Pc.Rotation, Pc.FovAngle) || ShotBlocked(cam.Location) || World.SmokeBetween(eye, cam.Location)) continue;
            best = cam;
            bestD = d;
        }

        if (best is null) return;
        if (!ReferenceEquals(best, _stickySeen))
        {
            if (Bot.Random.FRand() >= 0.3f + (0.2f * (int)Difficulty.Skill))
            {
                _stickyLeft = best;
                return;
            }

            _stickySeen = best;
            _stickySeenAt = now;
            _stickyShots = 0;
            _smallAimSince = -1f;
        }

        _stickyLastSeen = now;
    }

    /// <summary>Fires one aimed shot at a small target. True on the tick of the shot.</summary>
    private bool ShootSmall(FVector at, float now, ref AiPlan plan)
    {
        plan.MoveYaw = null;
        LookAt(at, ref plan);
        float d = (at - AiSight.Eye(Pawn)).Size();
        if (AimErrorTo(at) > MathF.Max(0.35f, SvmMath.Atan2(AiK.BombHalfSize, d) * (180f / MathF.PI)))
        {
            _smallAimSince = -1f;
            return false;
        }

        if (_smallAimSince < 0f) _smallAimSince = now;
        if (now - _smallAimSince < Bot.ReactionTime || now - _smallShotAt < AiK.ScopeShotSeconds || TeammateInTheWay(at)) return false;
        _smallShotAt = now;
        plan.Keys.Press(AiCommand.Fire);
        plan.Keys.bFire = 1;
        return true;
    }
}
