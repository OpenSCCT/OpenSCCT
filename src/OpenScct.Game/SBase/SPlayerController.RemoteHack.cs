using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Movement;
using OpenScct.Game.Objectives;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The player's side of a hack from a distance (docs/REMOTE-HACKING.md): the Use key, and the walk with the unit up.
public partial class SPlayerController
{
    internal static readonly Name CNAME_ServerRemoteHack = new("ServerRemoteHack");

    [Provenance(ProvenanceKind.Estimated, "how long the player's own machine shows a start or stop the server has not answered yet (s)")]
    private const float RemoteHackAnswer = 1f;

    [Provenance(ProvenanceKind.Estimated, "how fast the body turns to the target (rotator units a second)")]
    private const float RemoteHackTurnRate = 90000f;

    private Actor? _remoteAsked;
    private bool _remoteCamera;
    private ECamMode _remoteCameraMode;
    private float _remoteAskedUntil, _remoteStopUntil;

    /// <summary>The hack this machine shows for its own player: the server's, with a request or a stop on its way counted in.</summary>
    internal Actor? OwnRemoteHack(SPawnAttaque spy)
    {
        float now = Level.TimeSeconds;
        if (Role == ENetRole.ROLE_Authority)
        {
            return spy.RemoteHackTarget;
        }

        if (spy.RemoteHackTarget is not null)
        {
            _remoteAsked = null;
            return now < _remoteStopUntil ? null : spy.RemoteHackTarget;
        }

        _remoteStopUntil = 0f;
        return _remoteAsked is { bDeleteMe: false } && now < _remoteAskedUntil && spy.Health > 0 ? _remoteAsked : null;
    }

    /// <summary>Use was pressed: hacks what the spy aims at. False when there is nothing.</summary>
    public bool TryRemoteHack() => RemoteHacking.FindTarget(this) is { } target && AskRemoteHack(target);

    /// <summary>Asks the server to hack <paramref name="target"/>, or to stop with null.</summary>
    public bool AskRemoteHack(Actor? target)
    {
        if (Pawn is not SPawnAttaque spy)
        {
            return false;
        }

        if (Role == ENetRole.ROLE_Authority)
        {
            ServerRemoteHack(target);
            return target is null || ReferenceEquals(spy.RemoteHackTarget, target);
        }

        _remoteAsked = target;
        _remoteAskedUntil = Level.TimeSeconds + RemoteHackAnswer;
        _remoteStopUntil = target is null ? Level.TimeSeconds + RemoteHackAnswer : 0f;
        CombatServices.Net(this).ServerCall(this, new CombatCall(CNAME_ServerRemoteHack) { Actor1 = target });
        return true;
    }

    /// <summary>The owner's request on the server, which checks all of it (<see cref="RemoteHacking.Start"/>).</summary>
    private void ServerRemoteHack(Actor? target)
    {
        if (target is not null)
        {
            RemoteHacking.Start(this, target);
        }
        else if (Pawn is SPawnAttaque spy)
        {
            RemoteHacking.Stop(spy, true);
        }
    }

    /// <summary>
    /// The PlayerMove of a spy with the unit up: they walk in any direction no faster than the unit allows, with the body
    /// to the target. Use lowers the unit. A jump, a roll or a wall lowers it as well and then runs as always.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Double Agent execSpyWalkHacking_PawnMove 0x10bbb050 and execPawnWalkHacking_MixMovementAnimations 0x10c227b0: walk, crouch, turn to HackedActor")]
    [Provenance(ProvenanceKind.Estimated, "a second press of Use lowers the unit; Double Agent puts it away with the weapon key")]
    private bool RemoteHackMove(SBasePawn pawn, float DeltaTime)
    {
        if (pawn is not SPawnAttaque { RemoteHackSeen: { } target })
        {
            if (_remoteCamera)
            {
                _remoteCamera = false;
                MovementCamera(pawn.bIsCrouched ? ECamMode.ECM_WalkingCr : ECamMode.ECM_Walking);
            }

            return false;
        }

        bool use = bUsing != oldbUsing && bUsing != 0;
        if (use || bPressedJump || bRollAction || (bUseBackToWall != oldbUseBackToWall && bUseBackToWall != 0) || !RemoteHacking.CanHoldUnit(this))
        {
            AskRemoteHack(null);
            if (use)
            {
                // This press is spent.
                oldbUsing = bUsing;
                bToggleUsing = 0;
            }

            return false;
        }

        oldbUsing = bUsing;
        oldbUseBackToWall = bUseBackToWall;
        bToggleUsing = 0;
        bToggleBTW = 0;
        ProcessCrouch();
        ECamMode camera = pawn.bIsCrouched ? ECamMode.ECM_SecondPersonCr : ECamMode.ECM_SecondPerson;
        if (!_remoteCamera || _remoteCameraMode != camera)
        {
            // Over the shoulder, as with a weapon.
            _remoteCamera = true;
            _remoteCameraMode = camera;
            MovementCamera(camera);
        }

        ClampStick();
        MarioStickScale(pawn);
        GroundPitch = 0;
        eventUpdateRotation(DeltaTime, 1f);
        FRotator r = pawn.Rotation;
        float turn = FRotator.NormalizeAxis(MovementMath.Yaw(target.Location - pawn.Location) - r.Yaw);
        float step = RemoteHackTurnRate * DeltaTime;
        r.Yaw += MovementMath.Int(Math.Clamp(turn, -step, step));
        pawn.Rotation = r;

        MovementMath.FlatAxes(Rotation, out FVector x, out FVector y);
        FVector accel = x.SafeNormal() * ForwardRequest + y.SafeNormal() * StrafeRequest;
        accel.Z = 0f;
        float most = RemoteHacking.MaxSpeed * MovementK.SpeedDivisor / pawn.RunningSpeed;
        if (accel.Size() > most)
        {
            accel = accel.SafeNormal() * most;
        }

        MarioGroundSpeed(pawn, ref accel);
        pawn.ResetZones();
        SendMove(DeltaTime, accel);
        return true;
    }
}
