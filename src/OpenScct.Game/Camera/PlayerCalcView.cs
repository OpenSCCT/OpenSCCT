using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Camera;

/// <summary>
/// Where the view comes from each frame (spec/native/camera.md rules 1, 2, 4 and 5). Run <see cref="FrameView"/> after
/// the tick on the machine that draws.
/// </summary>
public static class PlayerCalcView
{
    private static readonly Name NAME_s_UseObject_Mirador = new("s_UseObject_Mirador");
    private static readonly Name NAME_s_UseObject_StickyCam_SmoothToPosition = new("s_UseObject_StickyCam_SmoothToPosition");
    private static readonly Name NAME_s_UseObject_StickyCam = new("s_UseObject_StickyCam");
    private static readonly Name NAME_s_UseObject_CamNetwork = new("s_UseObject_CamNetwork");
    private static readonly Name NAME_s_MultiSpectating = new("s_MultiSpectating");
    private static readonly Name NAME_s_Spectating_Visitor = new("s_Spectating_Visitor");
    private static readonly Name NAME_s_MultiSpectating_WhenKilled = new("s_MultiSpectating_WhenKilled");
    private static readonly Name NAME_s_PlayerFalling_OutOfWorld = new("s_PlayerFalling_OutOfWorld");
    private static readonly Name NAME_s_IntroCinematic = new("s_IntroCinematic");

    public enum EViewSource
    {
        Default,
        Mirador,
        StickyCamSmoothToPosition,
        StickyCam,
        Spectating,
        OutOfWorld,
    }

    /// <summary>
    /// How often the original solves the local view in one rendered frame, each time with the full m_dT. Every ease of
    /// the following camera moves this many steps per frame.
    /// </summary>
    [Provenance(ProvenanceKind.Measured, "Frida count on the running original (SCCT Versus, Play Level SteeE, 2026-10-29): in 5 s, 1200 scene draws (0x109ebb20), 3600 NativePlayerCalcView calls (0x10aafe70) all with bUpdate 1 from 0x109ebbb9, 0x109e3f35 and 0x10af8e07 (1200 each), and 3600 follow-solver runs (0x10a94e00)")]
    public const int ViewSolvesPerFrame = 3;

    /// <summary>
    /// The view solves of a frame while the HUD is in a state (sticky cam, camera network, binoculars). The Enhanced
    /// Reality markers (0x10af8e07) then make no third solve.
    /// </summary>
    [Provenance(ProvenanceKind.Measured, "Original sticky cam fly-in sampled by memory (TestRange, 2026-10-29, ~240 fps): 4000 uu/s steady = 2 x 2000 x m_dT per frame, 2640 uu/s (x0.66) for the first 0.145 s = Reloaded's timer drained by 2 calls a frame")]
    public const int HudStateViewSolvesPerFrame = 2;

    /// <summary>
    /// The view of one drawn frame, solved as often as in the original. The last solve is drawn. Without
    /// <paramref name="stickyCamShadowUpdate"/> the sticky cam fly-in skips one, as the original's shadow pass does.
    /// </summary>
    [PortOf("eng:ASPlayerController::NativePlayerCalcView", Spec = "spec/native/camera.md#1-calc-view-dispatch")]
    public static void FrameView(SPlayerController PC, out Actor? ViewActor, out FVector CameraLocation, out FRotator CameraRotation,
        bool stickyCamShadowUpdate = true)
    {
        ViewActor = null;
        CameraLocation = default;
        CameraRotation = default;
        int solves = PC.myHUD is SHud { StateNode: var hudState } && !ReferenceEquals(hudState, ActorState.None)
            ? HudStateViewSolvesPerFrame
            : ViewSolvesPerFrame;
        // Each call advances by the full m_dT, including Reloaded's slow-start timer. Skip a whole call and do not
        // scale the movement, so the timer and the arrival match too.
        if (SourceOf(PC) == EViewSource.StickyCamSmoothToPosition && !stickyCamShadowUpdate) solves--;
        for (int i = 0; i < solves; i++)
        {
            NativeGlobalPlayerCalcView(PC, out ViewActor, out CameraLocation, out CameraRotation);
        }
    }

    /// <summary>NativeGlobalPlayerCalcView: the controller's calc view with bUpdate.</summary>
    [UcNative("ASPlayerController::execNativeGlobalPlayerCalcView", Editor = 0x111e74c0)]
    [PortOf("nat:SBase.SPlayerController.NativeGlobalPlayerCalcView", Spec = "spec/native/camera.md#1-calc-view-dispatch")]
    public static void NativeGlobalPlayerCalcView(SPlayerController PC, out Actor? ViewActor, out FVector CameraLocation,
        out FRotator CameraRotation) =>
        NativePlayerCalcView(PC, true, out ViewActor, out CameraLocation, out CameraRotation);

    /// <summary>
    /// The climbing input solves the view once more before PlayerMove, which advances the sticky cam fly-in even
    /// without input. Prediction replays must not do it.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "NativeComputeControlVariables 0x10aaf400: with Pawn and SBPawn, a non-merc outside physics 1/2/8/9 calls projection helper 0x10aafab0; its PlayerCalcView returns at 0x10aafb21, before the scene and shadow solves")]
    internal static void UpdateStickyCamForInputProjection(SPlayerController PC)
    {
        if (PC.Pawn is null || PC.SBPawn is null || PC.Player is not UViewport || PC.Level.NetMode == ENetMode.NM_DedicatedServer ||
            PC.XLevel.World.IsReplaying || SourceOf(PC) != EViewSource.StickyCamSmoothToPosition)
        {
            return;
        }

        NativeGlobalPlayerCalcView(PC, out _, out _, out _);
    }

    /// <summary>The view source the controller's state picks (rule 1.2).</summary>
    [PortOf("eng:ASPlayerController::NativePlayerCalcView", Spec = "spec/native/camera.md#1-calc-view-dispatch")]
    public static EViewSource SourceOf(SPlayerController PC)
    {
        Name state = PC.GetStateName();
        if (state == NAME_s_UseObject_Mirador)
        {
            return EViewSource.Mirador;
        }

        if (state == NAME_s_UseObject_StickyCam_SmoothToPosition)
        {
            return EViewSource.StickyCamSmoothToPosition;
        }

        if (state == NAME_s_UseObject_StickyCam || state == NAME_s_UseObject_CamNetwork)
        {
            return EViewSource.StickyCam;
        }

        if (state == NAME_s_MultiSpectating || state == NAME_s_Spectating_Visitor || state == NAME_s_MultiSpectating_WhenKilled)
        {
            return EViewSource.Spectating;
        }

        if (state == NAME_s_PlayerFalling_OutOfWorld && PC.Pawn is SPawnAttaque)
        {
            return EViewSource.OutOfWorld;
        }

        return EViewSource.Default;
    }

    /// <summary>
    /// NativePlayerCalcView: the view of the controller's state. Without bUpdate the cameras do not solve again.
    /// </summary>
    [UcNative("ASPlayerController::NativePlayerCalcView", Editor = 0x111f3e50)]
    [PortOf("eng:ASPlayerController::NativePlayerCalcView", Spec = "spec/native/camera.md#1-calc-view-dispatch")]
    public static void NativePlayerCalcView(SPlayerController PC, bool bUpdate, out Actor? ViewActor, out FVector CameraLocation,
        out FRotator CameraRotation)
    {
        // A view that bypasses the follow solver leaves its world-space anchor stale. Read-only queries must not reset
        // it, or they interrupt the following camera's smoothing.
        if (bUpdate) PC.m_camera?.BeginViewUpdate();
        // The cinematic free camera (Reloaded ToggleFreeCamera): the view is the camera's own spot while it flies.
        if (PC.FreeCameraFlying != 0)
        {
            ViewActor = PC;
            CameraLocation = PC.FreeCamLocation;
            CameraRotation = PC.FreeCamRotation;
            PC.vCamLocation = CameraLocation;
            PC.rCamRotation = CameraRotation;
            if (bUpdate) PC.m_camera?.EndViewUpdate();
            return;
        }

        switch (SourceOf(PC))
        {
            case EViewSource.Mirador:
                MiradorView(PC, bUpdate, out ViewActor, out CameraLocation, out CameraRotation);
                break;
            case EViewSource.StickyCamSmoothToPosition:
                SmoothToStickyView(PC, bUpdate, out ViewActor, out CameraLocation, out CameraRotation);
                break;
            case EViewSource.StickyCam:
                StickyCamView(PC, bUpdate, out ViewActor, out CameraLocation, out CameraRotation);
                break;
            case EViewSource.Spectating:
                SpectatingView(PC, bUpdate, out ViewActor, out CameraLocation, out CameraRotation);
                break;
            case EViewSource.OutOfWorld:
                ViewActor = PC.Pawn;
                CameraLocation = PC.vCamLocWhenFallingDead;
                CameraRotation = PC.Pawn is { } pawn ? (pawn.Location - CameraLocation).Rotation() : PC.Rotation;
                break;
            default:
                DefaultView(PC, bUpdate, out ViewActor, out CameraLocation, out CameraRotation);
                break;
        }

        PC.vCamLocation = CameraLocation;
        PC.rCamRotation = CameraRotation;
        if (bUpdate)
        {
            PC.m_camera?.EndViewUpdate();
            // Rule 1.3: the spy pistols' lasers follow the view (spec/equipment/spy-shocker.md).
            SBase.SWeaponAttaque.ViewUpdate(PC, CameraLocation);
        }
    }

    /// <summary>
    /// The default view (rule 2): the following view when the camera is in s_Following and the player is behind view,
    /// else the merc's debug camera or the first-person view.
    /// </summary>
    [UcNative("ASPlayerController::NativePlayerCalcView_Default", Exe = 0x10ab00e0, Editor = 0x111e3830)]
    [PortOf("eng:ASPlayerController::NativePlayerCalcView", Spec = "spec/native/camera.md#2-default-view-editor-0x111e3830")]
    [Provenance(ProvenanceKind.Decoded, "game 0x10ab00e0: view target reset without a pawn or view target; own view 0x10a98840: debug mode 1 for a merc shows the controller's spot, else first person outside s_IntroCinematic; behind view only in s_Following (0x10a96590)")]
    public static void DefaultView(SPlayerController PC, bool bUpdate, out Actor? ViewActor, out FVector CameraLocation,
        out FRotator CameraRotation)
    {
        if (PC.Pawn is not { bDeleteMe: false } || PC.ViewTarget is null || PC.ViewTarget.bDeleteMe)
        {
            PC.SetViewTarget(PC.Pawn is { bDeleteMe: false } p ? p : PC);
        }

        Actor target = PC.ViewTarget!;
        ViewActor = target;
        CameraLocation = target.Location;
        CameraRotation = PC.Rotation;
        SPlayerCam? camera = PlayerCamera.Of(PC);
        if (camera is null)
        {
            return;
        }

        float dt = PC.Level.m_dT;
        if (PC.SpyFirstPersonActive && PC.SBPawn is SPawnAttaque spy)
        {
            SpyPerspectiveCamera.TryConstrain(spy, SpyPerspectiveCamera.EyeLocation(spy), out CameraLocation);
            FRotator effects = bUpdate ? camera.UpdateView(PC.Rotation) : PC.Rotation;
            CameraRotation = new FRotator(effects.Pitch, effects.Yaw, 0);
        }
        else if (PC.bBehindView && !PC.bFirstPersonWithPawn)
        {
            if (camera.StateNode is SPlayerCam.IBehindView)
            {
                FollowingView(PC, camera, bUpdate, ref CameraLocation, ref CameraRotation);
            }
        }
        else if (camera.DebugCamMode == SPlayerCam.DCMFixed && PC.SPawnType == PawnType.SPAWNDEFENSE)
        {
            FollowingView(PC, camera, false, ref CameraLocation, ref CameraRotation);
        }
        else if (!camera.IsInState(NAME_s_IntroCinematic))
        {
            camera.FirstPersonView(PC, target, dt, out CameraLocation, out CameraRotation);
        }

        camera.m_PrevPosition = CameraLocation;
    }

    /// <summary>
    /// The camera's s_Following view (game 0x10a96590) of SBPawn, else SpecTarget. Without a solve it is the
    /// controller's spot, where the last solve put it.
    /// </summary>
    [PortOf("eng:ASPlayerController::NativePlayerCalcView", Spec = "spec/native/camera.md#3-following-camera-splayercam-s_following-editor-0x111f6af0-and-the-solver-0x111f56a0")]
    [Provenance(ProvenanceKind.Decoded, "game 0x10a96590: pawn = SBPawn ?? SpecTarget, solve with bUpdate and no pause, m_rotatedSam cleared, view = controller Location and Rotation")]
    public static void FollowingView(SPlayerController PC, SPlayerCam camera, bool bUpdate, ref FVector CameraLocation, ref FRotator CameraRotation)
    {
        SBasePawn? pawn = PC.SBPawn is { bDeleteMe: false } own ? own : PC.SpecTarget;
        if (pawn is null || (camera.DebugCamMode == SPlayerCam.DCMFixed && PC.SPawnType == PawnType.SPAWNOFFENSE))
        {
            return;
        }

        if (bUpdate && !IsPaused(PC))
        {
            camera.SolveFollowing(PC, pawn, PC.Level.m_dT, out CameraLocation, out CameraRotation);
            camera.m_rotatedSam = false;
            return;
        }

        if (bUpdate) camera.KeepFollowingPosition(); // Pausing freezes the active follow view's smoothing.
        CameraLocation = PC.Location;
        CameraRotation = PC.Rotation;
    }

    /// <summary>Spectating (rule 4.1): behind view at the view target.</summary>
    [UcNative("ASPlayerController::NativePlayerCalcView_MultiSpectating", Exe = 0x10ab08d0, Editor = 0x111e3990)]
    [PortOf("eng:ASPlayerController::NativePlayerCalcView", Spec = "spec/native/camera.md#4-object-and-spectating-views")]
    [Provenance(ProvenanceKind.Decoded, "game 0x10ab08d0")]
    public static void SpectatingView(SPlayerController PC, bool bUpdate, out Actor? ViewActor, out FVector CameraLocation,
        out FRotator CameraRotation)
    {
        ViewActor = PC.ViewTarget;
        CameraLocation = PC.Location;
        CameraRotation = PC.Rotation;
        if (PC.ViewTarget is not { } target)
        {
            ViewActor = PC;
            return;
        }

        CameraLocation = target.Location;
        PC.bBehindView = true;
        if (PlayerCamera.Of(PC) is { } camera)
        {
            if (camera.StateNode is SPlayerCam.IBehindView)
            {
                FollowingView(PC, camera, bUpdate, ref CameraLocation, ref CameraRotation);
            }

            camera.m_PrevPosition = CameraLocation;
        }
    }

    /// <summary>
    /// Sticky cam and camera network (rule 4.2), just in front of the object. The sticky cam's 3 uu follow its mount
    /// rotation, the network's extra 5 its current one.
    /// </summary>
    [UcNative("ASPlayerController::NativePlayerCalcView_StickyCam", Exe = 0x10ab04f0, Editor = 0x111e7600)]
    [PortOf("eng:ASPlayerController::NativePlayerCalcView", Spec = "spec/native/camera.md#4-object-and-spectating-views")]
    [Provenance(ProvenanceKind.Decoded, "game 0x10ab04f0: rotation (int(PitchConstraint.X), int(YawConstraint.X), int(RollConstraint.X)) for the 3 uu; +5 along Rotation in controller state s_UseObject_CamNetwork")]
    public static void StickyCamView(SPlayerController PC, bool bUpdate, out Actor? ViewActor, out FVector CameraLocation,
        out FRotator CameraRotation)
    {
        if (PC.SBPawn?.UsedObject is not { bDeleteMe: false } used)
        {
            DefaultView(PC, bUpdate, out ViewActor, out CameraLocation, out CameraRotation);
            return;
        }

        FRotator mount = used is SOrientableObject o
            ? new FRotator(SvmMath.Trunc(o.PitchConstraint.X), SvmMath.Trunc(o.YawConstraint.X), SvmMath.Trunc(o.RollConstraint.X))
            : used.Rotation;
        ViewActor = used;
        CameraLocation = used.Location + mount.Vector() * CameraK.StickyCamOffset;
        if (PC.GetStateName() == NAME_s_UseObject_CamNetwork)
        {
            CameraLocation += used.Rotation.Vector() * CameraK.CamNetworkExtraOffset;
        }

        CameraRotation = used.Rotation;
    }

    /// <summary>The mirador (rule 4.3): the used object's CameraOffset and rotation.</summary>
    [UcNative("ASPlayerController::NativePlayerCalcView_Mirador", Exe = 0x10ab06f0, Editor = 0x111e7850)]
    [PortOf("eng:ASPlayerController::NativePlayerCalcView", Spec = "spec/native/camera.md#4-object-and-spectating-views")]
    [Provenance(ProvenanceKind.Decoded, "game 0x10ab06f0: the vector at +0x3a8 of the used object (SProjoFixe.CameraOffset) rotated by its Rotation")]
    public static void MiradorView(SPlayerController PC, bool bUpdate, out Actor? ViewActor, out FVector CameraLocation, out FRotator CameraRotation)
    {
        if (PC.SBPawn?.UsedObject is not { bDeleteMe: false } used)
        {
            DefaultView(PC, bUpdate, out ViewActor, out CameraLocation, out CameraRotation);
            return;
        }

        FVector offset = used is SProjoFixe projo ? projo.CameraOffset : default;
        ViewActor = used;
        CameraLocation = used.Location + CameraMath.Rotate(offset, used.Rotation);
        CameraRotation = used.Rotation;
    }

    /// <summary>
    /// The fly-in to the sticky cam (rule 4.4). Within 80 uu of the object the controller changes to
    /// s_UseObject_StickyCam.
    /// </summary>
    [UcNative("ASPlayerController::NativePlayerCalcView_StickyCamSmoothToPosition", Exe = 0x10ab01e0, Editor = 0x111f1400)]
    [PortOf("eng:ASPlayerController::NativePlayerCalcView", Spec = "spec/native/camera.md#4-object-and-spectating-views")]
    public static void SmoothToStickyView(SPlayerController PC, bool bUpdate, out Actor? ViewActor, out FVector CameraLocation, out FRotator CameraRotation)
    {
        SPlayerCam? camera = PlayerCamera.Of(PC);
        if (PC.SBPawn?.UsedObject is not { bDeleteMe: false } used || camera is null)
        {
            DefaultView(PC, bUpdate, out ViewActor, out CameraLocation, out CameraRotation);
            return;
        }

        FVector target = used.Location + PC.Rotation.Vector() * CameraK.SmoothStickyLead;
        ViewActor = used;
        float step = SvmMath.Min(FVector.Dist(camera.m_PrevPosition, target), CameraK.SmoothStickySpeed * PC.Level.m_dT);
        step *= SmoothStickySlowStart(PC, camera);
        CameraLocation = CameraMath.Approach(camera.m_PrevPosition, target, step);
        CameraRotation = PC.Pawn is { } pawn ? (pawn.Location - used.Location).Rotation() : used.Rotation;
        camera.m_PrevPosition = CameraLocation;

        // The arrival (decoded 0x111f1400, sticky-cam.md rule 10).
        if (FVector.Dist(CameraLocation, used.Location) < CameraK.SmoothStickyArrive)
        {
            PC.eventChangeState(NAME_s_UseObject_StickyCam, Name.None, true);
        }
    }

    /// <summary>
    /// Reloaded's slow start of the fly-in (camera.md rule 4.4), as a scale of this call's step: about 0.15 s at x
    /// 0.66. Time going back, or a gap of more than 4 x m_dT, marks a new fly-in.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded 0x1001a880 (timer set), 0x1001a950 / 0x1001a8f0 (drain and x0.66 on the capped step); the frame time global 0x1036e2bc is read here as Level.m_dT x 1000")]
    private static float SmoothStickySlowStart(SPlayerController PC, SPlayerCam camera)
    {
        float now = PC.Level.TimeSeconds;
        float dt = PC.Level.m_dT;
        if (camera.SmoothStickyLastTime > now || now - camera.SmoothStickyLastTime > dt * CameraK.SmoothStickySlowGap)
        {
            camera.SmoothStickySlowTimer = CameraK.SmoothStickySlowTimer;
        }

        camera.SmoothStickyLastTime = now;
        if (camera.SmoothStickySlowTimer == 0f)
        {
            return 1f;
        }

        camera.SmoothStickySlowTimer -= dt * 1000f * CameraK.SmoothStickySlowDrain;
        if (!(camera.SmoothStickySlowTimer > 0f))
        {
            camera.SmoothStickySlowTimer = 0f;
        }

        return CameraK.SmoothStickySlowScale;
    }

    private static bool IsPaused(SPlayerController PC) => PC.Level.Pauser is not null;
}
