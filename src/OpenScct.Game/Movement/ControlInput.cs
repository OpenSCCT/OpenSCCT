using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Movement;

/// <summary>
/// SPlayerController.NativeComputeControlVariables: turns the stored input bytes and axes into the controller's control
/// variables each frame (spec/native/input.md rules 1 to 3).
/// <para>
/// The iMove direction bits are relative to the camera but measured along the pawn's axes. With the pawn facing the
/// camera, the left key moves it to its right.
/// </para>
/// </summary>
public static class ControlInput
{
    [UcNative("ASPlayerController::execNativeComputeControlVariables", Exe = 0x10aaf400, Editor = 0x111f37d0)]
    [PortOf("nat:SBase.SPlayerController.NativeComputeControlVariables", Spec = "spec/native/input.md#3-imove-bits")]
    [Provenance(ProvenanceKind.Decoded, "editor 0x111f37d0 (iMove bits), 0x111e6460 (input mapping): 6000 x k per key, 2100 on a ledge or fence, 3000 stick up and down, camera-relative 2100 sideways, 4500 forward (3000 held)")]
    [Provenance(ProvenanceKind.Decoded, "editor 0x111f3956..0x111f3b18: projection weight is cameraForward.Z * abs(trunc(cameraForward.Z)); normal views retain screen-up, exactly vertical views use the projected pawn-forward direction")]
    [PortOf("rl:fix.slow_strafe", Spec = "spec/native/input.md#1-input-mapping-the-shared-body-editor-0x111e6460-game-0x10aaa910")]
    [PortOf("rl:input.ledgeassist", Spec = "spec/movement/ledge.md#reloaded-ledge-assist")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x1001ab50 (hooked at game 0x10aaa973): a standing spy's diagonal scaled by 0.70710677 per axis; fNormePadMove capped to 0.4 while bUsing in slow mode (not bFastSpeed)")]
    [PortOf("rl:input.pad", Spec = "spec/native/input.md#1-input-mapping-the-shared-body-editor-0x111e6460-game-0x10aaa910")]
    [Provenance(ProvenanceKind.Estimated, "the analog stick path: aForward and aStrafe = stick x 6000 x speed mode, fNormePadMove = stick length x speed mode (Reloaded's pad hook and the console path are not decoded; the stick reaches the native's outputs as the keys do)")]
    public static void Compute(SPlayerController pc, float dt, ref bool lastUse)
    {
        float mode = pc.GetSpeedMode();
        float forward;
        float strafe;
        float norm;
        if (pc.bPadStickMove)
        {
            // The analog stick (rl:input.pad), as the console pad path feeds the same native: any direction, and a part
            // push walks slower. Reloaded's diagonal fix is for keys only.
            forward = Clamp1(pc.PadStickForward);
            strafe = Clamp1(pc.PadStickStrafe);
            // Clamp the merc's stick length before the walk speed applies, so diagonals cannot exceed it.
            float length = SvmMath.Sqrt(forward * forward + strafe * strafe);
            if (pc.Pawn is SPAWNDEFENSE && length > 1f)
            {
                forward /= length;
                strafe /= length;
            }
            pc.aForward = forward * MovementK.StickFullScale * mode;
            pc.aStrafe = strafe * MovementK.StickFullScale * mode;
            norm = SvmMath.Sqrt((forward * forward) + (strafe * strafe)) * mode;
        }
        else
        {
            forward = Axis(pc.BT_Up, pc.BT_Down);
            strafe = Axis(pc.BT_Right, pc.BT_Left);
            float diagonal = DiagonalScale(pc, forward, strafe);
            pc.aForward = forward * MovementK.StickFullScale * mode * diagonal;
            pc.aStrafe = strafe * MovementK.StickFullScale * mode * diagonal;
            norm = ((SvmMath.Abs(strafe) * diagonal) + (SvmMath.Abs(forward) * diagonal)) * mode;
        }

        pc.fNormePadMove = norm > 1f ? 1f : norm;
        if (pc.bUsing != 0 && pc.fNormePadMove > MovementK.LedgeAssistNorm && !pc.bFastSpeed)
        {
            // Reloaded's ledge assist: Use held in slow mode keeps the move slow enough for MyFalling's fNormePadMove <
            // 0.7 test. Walking off an edge then grabs it even with a diagonal stick.
            pc.fNormePadMove = MovementK.LedgeAssistNorm;
        }

        pc.fTurnValue = pc.aTurn * MovementK.LookScale;
        pc.fLookUpValue = pc.aLookUp * MovementK.LookScale;
        float cam = SvmMath.Sqrt(pc.aTurn * pc.aTurn + pc.aLookUp * pc.aLookUp) / MovementK.StickFullScale;
        pc.fNormePadCam = cam > 1f ? 1f : cam;

        bool use = pc.bUsing != 0;
        pc.BT_UseJusteAppuye = use && !lastUse;
        lastUse = use;

        if (pc.iDontUpdatePadInput != 0)
        {
            Freeze(pc);
        }

        int last = pc.iMove;
        pc.iMove = MoveBits(pc, last);
    }

    /// <summary>
    /// The input freeze of a sticky shock (spec/native/input.md rule 2.2). fNormePadMove keeps its value.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "NativeComputeControlVariables editor 0x111f37d0: iDontUpdatePadInput zeroes aForward, aStrafe, aLookUp, aTurn, fLookUpValue, fTurnValue, fNormePadCam, fNormePadCamSmoothee, bPressedJump, bHoldBreath, bFireMode, bUsing, bUseGadget, bUnCrouchAndUnDraw, bUseBackToWall")]
    private static void Freeze(SPlayerController pc)
    {
        pc.aForward = 0f;
        pc.aStrafe = 0f;
        pc.aLookUp = 0f;
        pc.aTurn = 0f;
        pc.fLookUpValue = 0f;
        pc.fTurnValue = 0f;
        pc.fNormePadCam = 0f;
        pc.fNormePadCamSmoothee = 0f;
        pc.bPressedJump = false;
        pc.bHoldBreath = 0;
        pc.bCloak = 0;
        pc.bFireMode = 0;
        pc.bUsing = 0;
        pc.bUseGadget = 0;
        pc.bUnCrouchAndUnDraw = 0;
        pc.bUseBackToWall = 0;
    }

    /// <summary>The iMove mask (spec/native/input.md rule 3).</summary>
    private static int MoveBits(SPlayerController pc, int last)
    {
        if (pc.SBPawn is not { } pawn)
        {
            return SPlayerController.cMoveNone;
        }

        int move = SPlayerController.cMoveNone;
        if (pawn.Physics is EPhysics.PHYS_OnVerticalPlane or EPhysics.PHYS_Ledge)
        {
            if (pc.aForward > MovementK.LedgeStick)
            {
                move |= SPlayerController.cMoveForward;
            }
            else if (pc.aForward < -MovementK.LedgeStick)
            {
                move |= SPlayerController.cMoveBack;
            }

            if (pc.aStrafe > MovementK.LedgeStick)
            {
                move |= SPlayerController.cMoveRight;
            }
            else if (pc.aStrafe < -MovementK.LedgeStick)
            {
                move |= SPlayerController.cMoveLeft;
            }

            return move;
        }

        if (pawn.Physics is EPhysics.PHYS_Walking or EPhysics.PHYS_Falling || pc.SPawnType == PawnType.SPAWNDEFENSE)
        {
            if (pc.aForward > SPlayerController.cMinPadValue)
            {
                move |= SPlayerController.cMoveUp;
            }
            else if (pc.aForward < -SPlayerController.cMinPadValue)
            {
                move |= SPlayerController.cMoveDown;
            }
        }
        else
        {
            Camera.PlayerCalcView.UpdateStickyCamForInputProjection(pc);
            // A climbing spy: the stick is normalised against the screen direction of the climb, so the speed mode does
            // not matter.
            float up = ClimbStickUp(pc);
            if (up > MovementK.ClimbStickCos)
            {
                move |= SPlayerController.cMoveUp;
            }
            else if (up < -MovementK.ClimbStickCos)
            {
                move |= SPlayerController.cMoveDown;
            }
        }

        // The move in the camera's flattened axes, measured along the pawn's facing and its left axis (F x Up).
        pc.Rotation.GetAxes(out FVector cx, out FVector cy, out _);
        FVector x = Flat(cx);
        FVector y = Flat(cy);
        FVector m = x * pc.aForward + y * pc.aStrafe;
        FVector f = pawn.Rotation.Vector();
        FVector left = f ^ new FVector(0f, 0f, 1f);
        float side = m | left;
        float along = (m.X * f.X + m.Y * f.Y) / SvmMath.Sqrt(f.X * f.X + f.Y * f.Y);
        if (side < -MovementK.SideStick)
        {
            move |= SPlayerController.cMoveRight;
        }

        if (side > MovementK.SideStick)
        {
            move |= SPlayerController.cMoveLeft;
        }

        float ahead = (last & SPlayerController.cMoveForward) != 0 ? MovementK.ForwardStickHeld : MovementK.ForwardStick;
        if (along > ahead)
        {
            move |= SPlayerController.cMoveForward;
        }

        if (along < -MovementK.ForwardStick)
        {
            move |= SPlayerController.cMoveBack;
        }

        return move;
    }

    /// <summary>
    /// How far the stick points up the climb on screen, -1 to 1. The native truncates its projection weight, so the
    /// pawn's facing only counts with an exactly vertical camera.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "NativeComputeControlVariables editor 0x111f37d0: stick (aStrafe, -aForward, 0.01) normalised, dot with a normalised screen direction, +-0.45")]
    [Provenance(ProvenanceKind.Decoded, "editor 0x111f3967/0x111f3a99 call CRT truncation at 0x1123fb80; direction = -projectedPawnForward * weight + screenUp * (1 - abs(trunc(weight)))")]
    internal static float ClimbStickUp(SPlayerController pc)
    {
        pc.Rotation.GetAxes(out FVector forward, out FVector right, out FVector up);
        float weight = forward.Z * SvmMath.Abs(SvmMath.Trunc(forward.Z));
        FVector direction = new(0f, -1f, 0f);
        if (weight != 0f && pc.Pawn is { } pawn)
        {
            // The native projects controllerLocation + cameraForward + pawnForward. At vertical pitch the
            // camera-forward term does not move on screen, and normalizing cancels the perspective factor.
            FVector facing = pawn.Rotation.Vector();
            FVector projected = new FVector(facing | right, -(facing | up), 0f).SafeNormal();
            direction = (-projected * weight + direction * (1f - SvmMath.Abs(SvmMath.Trunc(weight)))).SafeNormal();
        }
        FVector stick = new(pc.aStrafe, -pc.aForward, MovementK.ClimbStickDepth);
        return stick.SafeNormal() | direction;
    }

    private static FVector Flat(FVector v)
    {
        return new FVector(v.X, v.Y, 0f).SafeNormal();
    }

    /// <summary>Reloaded's scale of a key diagonal: 1/sqrt(2) for a standing spy. OpenSCCT scales mercs too.</summary>
    private static float DiagonalScale(SPlayerController pc, float forward, float strafe) =>
        forward != 0f && strafe != 0f && pc.Pawn is (SPAWNDEFENSE or SPawnAttaque { bIsCrouched: false }) ? MovementK.DiagonalAxisScale : 1f;

    private static float Axis(byte positive, byte negative) => (positive != 0 ? 1f : 0f) - (negative != 0 ? 1f : 0f);

    private static float Clamp1(float v) => v > 1f ? 1f : v < -1f ? -1f : float.IsNaN(v) ? 0f : v;
}
