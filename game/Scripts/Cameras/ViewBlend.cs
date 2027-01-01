using System;
using OpenScct.Core;
using OpenScct.Game.Equipment;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Provenance;
using OpenScctGame.Play.Session;

namespace OpenScctGame.Cameras;

/// <summary>
/// Blends the location, rotation and FOV of the last two client ticks. Godot-free for the logic tests.
/// </summary>
public static class ViewBlend
{
    /// <summary>
    /// A camera move longer than this in one tick (uu) is a cut: a respawn or a change of view source. The fastest
    /// camera that moves on its own covers under 50 uu a tick.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "Render interpolation threshold; the original draws each frame's own view, so a change of view source is instant")]
    public const float CutDistance = 128f;

    /// <summary>True when the view from <paramref name="previous"/> to <paramref name="current"/> is drawn as a cut.</summary>
    public static bool IsCut(ViewSample previous, ViewSample current) =>
        !previous.Valid || previous.SpyFirstPerson != current.SpyFirstPerson
        || (current.Location - previous.Location).SizeSquared() > CutDistance * CutDistance;

    /// <summary>The camera <paramref name="alpha"/> of the way from <paramref name="a"/> to <paramref name="b"/>.</summary>
    public static (FVector Location, FRotator Rotation, float Fov) Blend(ViewSample a, ViewSample b, float alpha)
    {
        float t = Math.Clamp(alpha, 0f, 1f);
        FVector location = a.Location + ((b.Location - a.Location) * t);
        return (location, Blend(a.Rotation, b.Rotation, t), a.Fov + ((b.Fov - a.Fov) * t));
    }

    /// <summary>The rotation <paramref name="t"/> of the way from <paramref name="a"/> to <paramref name="b"/>, each axis the short way round.</summary>
    public static FRotator Blend(FRotator a, FRotator b, float t) => new(
        a.Pitch + (int)(FRotator.NormalizeAxis(b.Pitch - a.Pitch) * t),
        a.Yaw + (int)(FRotator.NormalizeAxis(b.Yaw - a.Yaw) * t),
        a.Roll + (int)(FRotator.NormalizeAxis(b.Roll - a.Roll) * t));
}

/// <summary>
/// Mouse look without a frame of delay. The original simulates once per rendered frame. Here the view is drawn between
/// two 60 Hz ticks, which would show a mouse move one to two ticks late.
/// The drawn rotation is <c>blend(previous, current) + (1 - alpha) x turn of the last tick + turn of the counts not yet
/// simulated</c>. The turns use the formulas of the next tick, so the view does not jump when the tick takes the
/// counts.
/// <para>It works only while the view turns by the plain mouse model: first person, the spy's following view, and cams
/// (<see cref="CamTurn"/>). Each tick that took mouse counts checks this: its turn must equal the prediction exactly.
/// Otherwise nothing is added. A scope, a roll and recentring at a wall always opt out.</para>
/// </summary>
public sealed class LookAhead
{
    private FRotator _before;
    private FRotator _predicted;
    private bool _hadCounts;
    private FRotator _tickTurn;
    private FRotator _lagTurn;
    private FRotator _lastTurn;
    private Name _state;
    private bool _stateChanged;
    private bool _recenteringBefore;
    private int _misses;
    private bool _follow;
    private static readonly Name NAME_s_Following = new("s_Following");

    /// <summary>Ticks in a row whose turn may differ from the prediction before the look-ahead stops (a kick on top of the turn).</summary>
    public const int MissesAllowed = 1;

    /// <summary>True while the last tick that took mouse counts turned exactly as predicted.</summary>
    public bool Active { get; private set; }

    /// <summary>
    /// The turn of the mouse counts not yet simulated, from the last <see cref="Offset"/>. The local pawn's arm aims at
    /// the controller's rotation plus this (SimPawnView.DrawnView).
    /// </summary>
    public FRotator Pending { get; private set; }

    /// <summary>The input turn of the last tick, drawn ahead of the blend for the rest of the tick.</summary>
    public FRotator TickTurn => _tickTurn;

    /// <summary>Before a client tick, after its input is filled: the counts the tick will take, and the rotation before it.</summary>
    public void BeforeTick(SPlayerController? pc, MouseLook mouse, float countsX, float countsY)
    {
        ArgumentNullException.ThrowIfNull(mouse);
        _hadCounts = pc is not null && (countsX != 0f || countsY != 0f);
        _recenteringBefore = pc is not null && BtwRecentering(pc);
        if (pc is null)
        {
            return;
        }

        _before = pc.Rotation;
        Name state = pc.GetStateName();
        _stateChanged = state != _state;
        _state = state;
        _predicted = Turn(pc, mouse, countsX, countsY, pc.Level?.m_dT ?? Sim.DeltaTime);
    }

    /// <summary>After the tick and its calc view: whether the tick turned as predicted.</summary>
    public void AfterTick(SPlayerController? pc, ViewSample view)
    {
        // The cam views draw the cam actor, which takes the controller's angles a tick later (its view is the rotation
        // before this tick while turning): that tick of turn is drawn ahead too.
        bool cam = pc is not null && !OwnView(pc, view) && CamView(pc, view);
        bool lagging = cam && view.Rotation != pc!.Rotation;
        _follow = pc is not null && FollowView(pc, view);
        if (pc is null || ScopeOwnsView(pc) || RollLocksView(pc) || _recenteringBefore || BtwRecentering(pc)
            || !(cam || _follow || OwnView(pc, view)))
        {
            Active = false;
            _tickTurn = default;
            _lagTurn = default;
            _lastTurn = default;
            _hadCounts = false;
            return;
        }

        if (_hadCounts)
        {
            FRotator r = pc.Rotation;
            int yaw = FRotator.NormalizeAxis(r.Yaw - _before.Yaw), pitch = FRotator.NormalizeAxis(r.Pitch - _before.Pitch);
            if (yaw == _predicted.Yaw && pitch == _predicted.Pitch)
            {
                Active = true;
                _misses = 0;
            }
            else if (_stateChanged || (yaw == 0 && pitch == 0) || ++_misses > MissesAllowed)
            {
                // The plain model does not hold in a new state, in a view that ignores the mouse (a roll), or after a
                // second miss in a row.
                Active = false;
            }
        }

        FRotator turn = Active && _hadCounts ? _predicted : default;
        _tickTurn = lagging ? _lastTurn : turn;
        _lagTurn = lagging ? turn : default;
        _lastTurn = turn;
        _hadCounts = false;
    }

    /// <summary>
    /// What to add to the blended rotation this frame: the rest of the last tick's turn and the turn of the counts not
    /// yet simulated. A cam view trails the controller by a tick, so it gets that tick's turn too.
    /// </summary>
    public FRotator Offset(SPlayerController? pc, MouseLook mouse, float pendingX, float pendingY, float alpha)
    {
        ArgumentNullException.ThrowIfNull(mouse);
        if (!Active || pc is null || ScopeOwnsView(pc) || RollLocksView(pc) || BtwRecentering(pc))
        {
            Pending = default;
            return default;
        }

        float rest = 1f - Math.Clamp(alpha, 0f, 1f);
        // A cam turns only past its dead zone in a tick. In a steady turn, draw the counts so far as the turn they will
        // make.
        FRotator pending = pendingX != 0f || pendingY != 0f
            ? Turn(pc, mouse, pendingX, pendingY, pc.Level?.m_dT ?? Sim.DeltaTime, _lastTurn.Yaw != 0, _lastTurn.Pitch != 0)
            : default;
        Pending = pending;
        return new FRotator((int)(_tickTurn.Pitch * rest) + _lagTurn.Pitch + pending.Pitch,
            (int)(_tickTurn.Yaw * rest) + _lagTurn.Yaw + pending.Yaw, 0);
    }

    /// <summary>
    /// How far in front of the camera its target is while the look-ahead turns the spy's following view, or 0. The
    /// drawn camera orbits the target by this distance (spec/native/camera.md rule 3.11).
    /// </summary>
    public float OrbitDistance(SPlayerController? pc) =>
        Active && _follow && pc is { SpyFirstPersonActive: false, m_camera: { } cam } && !RollLocksView(pc) && !BtwRecentering(pc)
            ? cam.m_prevDistance : 0f;

    // A tick without mouse input cannot disprove the previous look prediction. Check the roll lock explicitly
    // so entering a roll or disabling free look cannot leave a pending render-only turn that snaps back next tick.
    private static bool RollLocksView(SPlayerController pc) =>
        pc.StateNode is SPlayerController.s_PlayerRolling && !pc.SpyRollFreeLook;

    // The scope chases MyDesiredRotation and adds breath and kick (ScopeUpdateRotation). A plain mouse turn drawn ahead
    // would snap back next tick, so reject it even when one tick happens to match the plain model.
    private static bool ScopeOwnsView(SPlayerController pc) => pc.StateNode is SPlayerController.s_Binoculars_Def;

    // Recentring is automatic motion per tick. Predicting it for even one pending mouse count would add an
    // entire recenter step to a partial frame and make the view jump as input starts and stops.
    private static bool BtwRecentering(SPlayerController pc)
    {
        if (!pc.TryGetBtwViewLimits(out CameraWindow window, out int reference)) return false;
        int yaw = FRotator.NormalizeAxis(pc.Rotation.Yaw - reference);
        int pitch = FRotator.NormalizeAxis(pc.Rotation.Pitch);
        return yaw < window.MinYaw || yaw > window.MaxYaw || pitch < window.MinPitch || pitch > window.MaxPitch;
    }

    /// <summary>True for the following view (SPlayerCam s_Following) while it has the controller's rotation.</summary>
    public static bool FollowView(SPlayerController pc, ViewSample view)
    {
        ArgumentNullException.ThrowIfNull(pc);
        return view.Valid && !pc.SpyFirstPersonActive && pc.bBehindView && pc.Pawn is not null && pc.m_camera is { } cam && cam.GetStateName() == NAME_s_Following
            && view.Rotation.Yaw == pc.Rotation.Yaw && view.Rotation.Pitch == pc.Rotation.Pitch;
    }

    /// <summary>The camera is the pawn's own first-person view, turned by the controller rotation.</summary>
    public static bool OwnView(SPlayerController pc, ViewSample view)
    {
        ArgumentNullException.ThrowIfNull(pc);
        return view.Valid && (!pc.bBehindView || pc.SpyFirstPersonActive) && pc.Pawn is { } pawn && ReferenceEquals(pc.ViewTarget ?? pawn, pawn)
            && view.Rotation.Yaw == pc.Rotation.Yaw && view.Rotation.Pitch == pc.Rotation.Pitch;
    }

    /// <summary>
    /// True for a sticky cam or network camera the controller turns. Its rotation is the controller's now or before
    /// this tick (<see cref="AfterTick"/>).
    /// </summary>
    private bool CamView(SPlayerController pc, ViewSample view)
    {
        ArgumentNullException.ThrowIfNull(pc);
        FRotator v = view.Rotation;
        return view.Valid && pc.SBPawn?.UsedObject is SOrientableObject && GadgetStates.InStickyCamViewState(pc)
            && v.Roll == 0 && ((v.Yaw == pc.Rotation.Yaw && v.Pitch == pc.Rotation.Pitch) || (v.Yaw == _before.Yaw && v.Pitch == _before.Pitch));
    }

    /// <summary>
    /// One tick's turn of a cam view (<c>s_UseObject.UpdateRotation</c>), clamped to the object's limits. An axis turns
    /// only past the dead zone, unless <paramref name="turning"/> or <paramref name="lookingUp"/> says it is already
    /// turning.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "spec/equipment/sticky-cam.md (using a cam) and spec/devices/cam-network.md rule 7, as SPlayerController.UseObjectUpdateRotation ports them")]
    public static FRotator CamTurn(SPlayerController pc, SOrientableObject o, float turn, float lookUp, float dt,
        bool turning = false, bool lookingUp = false)
    {
        ArgumentNullException.ThrowIfNull(pc);
        ArgumentNullException.ThrowIfNull(o);
        int pitch = o.iPitch;
        int yaw = o.iYaw;
        // The dead zone is on aTurn and aLookUp, the turn by fTurnValue and fLookUpValue (0.75 of them).
        float scale = K.CamTurnScale * MouseLook.SensibiliteFor(pc) * dt * pc.DesiredFOV / K.CamTurnFovReference;
        if (turning || SvmMath.Abs(turn) > K.CamInputDeadZone)
        {
            yaw += SvmMath.Trunc(scale * turn * MovementK.LookScale);
        }

        if (lookingUp || SvmMath.Abs(lookUp) > K.CamInputDeadZone)
        {
            pitch += SvmMath.Trunc(scale * lookUp * MovementK.LookScale);
        }

        pitch &= 65535;
        yaw &= 65535;
        if (o.PitchConstraint.Y != 0f && o.PitchConstraint.Z != 0f)
        {
            pitch = SPlayerController.ClampRotation(SvmMath.Trunc(o.PitchConstraint.X), pitch, SvmMath.Trunc(o.PitchConstraint.Y), SvmMath.Trunc(o.PitchConstraint.Z));
        }

        if (o.YawConstraint.Y != 0f && o.YawConstraint.Z != 0f)
        {
            yaw = SPlayerController.ClampRotation(SvmMath.Trunc(o.YawConstraint.X), yaw, SvmMath.Trunc(o.YawConstraint.Y), SvmMath.Trunc(o.YawConstraint.Z));
        }

        return new FRotator(FRotator.NormalizeAxis(pitch - o.iPitch), FRotator.NormalizeAxis(yaw - o.iYaw), 0);
    }

    /// <summary>
    /// The yaw and pitch these mouse counts turn the controller by in one tick of <paramref name="dt"/> seconds, from
    /// its rotation now. Pitch is clamped as the model clamps it.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "spec/movement/input-and-rotation.md, UpdateRotationAttaquant_Mouse and UpdateCamRotation: int(input x ratio x sensitivity x dt x 50) per axis, the pitch clamps and the armed spy's pitch repulsion")]
    public static FRotator Turn(SPlayerController pc, MouseLook mouse, float countsX, float countsY, float dt,
        bool camTurning = false, bool camLookingUp = false)
    {
        ArgumentNullException.ThrowIfNull(pc);
        ArgumentNullException.ThrowIfNull(mouse);
        (_, _, float aTurn, float aLookUp) = mouse.Axes(pc, countsX, countsY);
        if (pc.SBPawn?.UsedObject is SOrientableObject cam && GadgetStates.InStickyCamViewState(pc))
        {
            return CamTurn(pc, cam, aTurn, aLookUp, dt, camTurning, camLookingUp);
        }

        // fTurnValue and fLookUpValue (ControlInput).
        float turn = aTurn * MovementK.LookScale;
        float lookUp = aLookUp * MovementK.LookScale;
        if (pc.TryGetBtwViewLimits(out CameraWindow window, out int yawReference))
        {
            FRotator limited = pc.CalculateLimitedRotation(dt, turn, lookUp, window.MinYaw, window.MaxYaw,
                window.MinPitch, window.MaxPitch, yawReference, 0);
            return new FRotator(FRotator.NormalizeAxis(limited.Pitch - pc.Rotation.Pitch),
                FRotator.NormalizeAxis(limited.Yaw - pc.Rotation.Yaw), 0);
        }

        float r = pc.bBinocularVision ? MovementK.BinocularRotationRatio : 1f;
        float sens = MouseLook.SensibiliteFor(pc);
        float k = MovementK.RotationRateScale;
        if (pc.SBPawn is SPAWNDEFENSE)
        {
            // UpdateRotation starts from LocalMyDesiredRotation.
            FRotator v = pc.LocalMyDesiredRotation;
            int yaw = MovementMath.Int(turn * r * sens * dt * k);
            int pitch = FRotator.NormalizeAxis(v.Pitch + MovementMath.Int(lookUp * r * sens * dt * k));
            pitch = Math.Clamp(pitch, MovementK.PitchMin, MovementK.PitchMax);
            return new FRotator(pitch - FRotator.NormalizeAxis(v.Pitch), yaw, 0);
        }

        FRotator c0 = pc.Rotation.Normalize();
        if (pc.SBPawn is SPawnAttaque { WeaponLoaded: 2 })
        {
            float c = 1f;
            int abs = Math.Abs(c0.Pitch);
            if (abs > MovementK.ArmedPitchRepulsionStart)
            {
                c = 1f - (abs - MovementK.ArmedPitchRepulsionStart) / MovementK.ArmedPitchRepulsionSpan;
            }

            if ((c0.Pitch > 0 && lookUp < 0f) || (c0.Pitch < 0 && lookUp > 0f))
            {
                c = 1f;
            }

            int pitch = FRotator.NormalizeAxis(c0.Pitch + MovementMath.Int(r * c * lookUp * dt * sens * k));
            pitch = Math.Clamp(pitch, MovementK.PitchMin, MovementK.ArmedPitchMax);
            return new FRotator(pitch - c0.Pitch, MovementMath.Int(r * turn * dt * sens * k), 0);
        }

        float s = pc.bInvertHorizontalAxisCamSpy ? -1f : 1f;
        int p = FRotator.NormalizeAxis(c0.Pitch + MovementMath.Int(r * sens * k * dt * lookUp));
        p = Crawling.ViewPitch(pc.SBPawn, c0.Pitch, p, dt);
        return new FRotator(p - c0.Pitch, MovementMath.Int(r * sens * k * dt * s * turn), 0);
    }
}
