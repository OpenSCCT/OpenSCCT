using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Camera;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;

namespace OpenScct.Game.Combat;

/// <summary>
/// Natives the combat code depends on. Those marked Estimated are stand-ins behind <see cref="ICombatPorts"/>.
/// </summary>
public static class CombatNatives
{
    private static readonly Name NAME_s_PlayerWalkingSt0H = new("s_PlayerWalkingSt0H");
    private static readonly Name NAME_s_PlayerWalkingSt2H = new("s_PlayerWalkingSt2H");
    private static readonly Name NAME_s_PlayerWalkingCr0H = new("s_PlayerWalkingCr0H");
    private static readonly Name NAME_s_PlayerWalkingCr2H = new("s_PlayerWalkingCr2H");

    /// <summary>
    /// The merc's rifle FX bone at a frag's release, from the eye along the aim. Measured at pitches -30 to +3 degrees
    /// (spec/equipment/grenade-throw.md rule 4a).
    /// </summary>
    [Provenance(ProvenanceKind.Measured, "sandbox capture of four merc frag throws (local/reticle/capture2.py): spawn 25.3 forward, 11.0 right, 12.9 down of the eye, minus the decoded 40 along the aim")]
    public const float MercFxForward = -14.7f;

    [Provenance(ProvenanceKind.Measured, "as MercFxForward")]
    public const float MercFxRight = 11f;

    [Provenance(ProvenanceKind.Measured, "as MercFxForward")]
    public const float MercFxUp = -12.9f;

    /// <summary>
    /// The aimed merc rifle's FX bone from the eye along the aim. Measured at pitches -25 to +14 degrees
    /// (spec/equipment/merc-laser.md rule 9).
    /// </summary>
    [Provenance(ProvenanceKind.Measured, "sandbox capture local/lasers/capture.py --side merc: SLaserBeam Location + 50 along its Rotation, four aims, within 0.5 uu")]
    public const float MercAimFxForward = 65.4f;

    [Provenance(ProvenanceKind.Measured, "as MercAimFxForward")]
    public const float MercAimFxRight = 11.1f;

    [Provenance(ProvenanceKind.Measured, "as MercAimFxForward")]
    public const float MercAimFxUp = -13.0f;

    /// <summary>The aimed FX bone's direction against the aim: a little down and left.</summary>
    [Provenance(ProvenanceKind.Measured, "local/lasers/capture.py --side merc: beam pitch 82 to 98 units under MyDesiredRotation's, yaw 185 to 205 units left")]
    public const int MercAimFxPitch = -95;

    [Provenance(ProvenanceKind.Measured, "as MercAimFxPitch")]
    public const int MercAimFxYaw = -190;

    /// <summary>The FX bone of the merc's aimed rifle, for the laser, muzzle clearance and tracers.</summary>
    [UcNative("AActor::execGetBoneCoords")]
    [Provenance(ProvenanceKind.Measured, "local/lasers/capture.py --side merc (MercAimFx constants)")]
    public static FCoords MercAimFxCoords(Pawn merc, FRotator aim)
    {
        FCoords a = FCoords.FromRotator(aim);
        FCoords c = FCoords.FromRotator(new FRotator(aim.Pitch + MercAimFxPitch, aim.Yaw + MercAimFxYaw, aim.Roll));
        c.Origin = merc.Location + new FVector(0f, 0f, merc.EyeHeight) + (a.XAxis * MercAimFxForward) + (a.YAxis * MercAimFxRight) +
            (a.ZAxis * MercAimFxUp);
        return c;
    }

    /// <summary>The merc's rifle FX bone at a frag's release (grenade-throw.md rule 4a).</summary>
    [UcNative("AActor::execGetBoneCoords")]
    [Provenance(ProvenanceKind.Measured, "local/reticle/capture2.py (MercFx constants)")]
    public static FCoords MercThrowFxCoords(Pawn merc, FRotator aim)
    {
        FCoords c = FCoords.FromRotator(aim);
        c.Origin = merc.Location + new FVector(0f, 0f, merc.EyeHeight) + (c.XAxis * MercFxForward) + (c.YAxis * MercFxRight) +
            (c.ZAxis * MercFxUp);
        return c;
    }

    /// <summary>The pistol's pitch as a share of the view pitch (spec/equipment/spy-shocker.md rule 14a).</summary>
    [Provenance(ProvenanceKind.Measured, "sandbox capture local/spyhand/capture.py (SteeE lane, 72 frames): pistol pitch = 0.8498 view pitch + 1.7 crouched, + 22.1 standing; residual under 23 units")]
    public const float SpyPistolPitchShare = 0.85f;

    [Provenance(ProvenanceKind.Measured, "as SpyPistolPitchShare")]
    public const float SpyPistolCrouchedPitchOffset = 1.7f;

    [Provenance(ProvenanceKind.Measured, "as SpyPistolPitchShare")]
    public const float SpyPistolStandingPitchOffset = 22.1f;

    /// <summary>
    /// The pistol's place from Location in the view's yaw frame: forward, right, up, each a + b * view pitch.
    /// </summary>
    [Provenance(ProvenanceKind.Measured, "local/spyhand/capture.py: crouched forward -2.558 - 0.000808 p, right 16.243, up 38.407 + 0.001584 p")]
    public static readonly (float A, float B) SpyPistolCrouchedForward = (-2.558f, -0.000808f);

    [Provenance(ProvenanceKind.Measured, "as SpyPistolCrouchedForward")]
    public const float SpyPistolCrouchedRight = 16.243f;

    [Provenance(ProvenanceKind.Measured, "as SpyPistolCrouchedForward")]
    public static readonly (float A, float B) SpyPistolCrouchedUp = (38.407f, 0.001584f);

    [Provenance(ProvenanceKind.Measured, "local/spyhand/capture.py: standing forward -3.668 - 0.000977 p, right 14.705, up 46.344 + 0.001410 p")]
    public static readonly (float A, float B) SpyPistolStandingForward = (-3.668f, -0.000977f);

    [Provenance(ProvenanceKind.Measured, "as SpyPistolStandingForward")]
    public const float SpyPistolStandingRight = 14.705f;

    [Provenance(ProvenanceKind.Measured, "as SpyPistolStandingForward")]
    public static readonly (float A, float B) SpyPistolStandingUp = (46.344f, 0.001410f);

    /// <summary>The drawn spy pistol, where the shot and laser start (spy-shocker.md rules 9 and 14).</summary>
    [UcNative("AActor::execGetBoneCoords")]
    [Provenance(ProvenanceKind.Measured, "local/spyhand/capture.py: pistol Location and Rotation of a drawn spy, crouched and standing, 12 aims")]
    public static FCoords SpyPistolCoords(Pawn spy, FRotator view)
    {
        if (spy is SBasePawn { BTW: BTW_.BTWFireStandLeft or BTW_.BTWFireCrouchLeft or
                BTW_.BTWFireStandRight or BTW_.BTWFireCrouchRight } corner)
        {
            return BtwPistolCoords(corner, view);
        }

        int pitch = (short)view.Pitch;
        bool crouched = spy.bIsCrouched;
        (float A, float B) fwd = crouched ? SpyPistolCrouchedForward : SpyPistolStandingForward;
        (float A, float B) up = crouched ? SpyPistolCrouchedUp : SpyPistolStandingUp;
        float right = crouched ? SpyPistolCrouchedRight : SpyPistolStandingRight;
        FCoords yawFrame = FCoords.FromRotator(new FRotator(0, view.Yaw, 0));
        FCoords c = FCoords.FromRotator(new FRotator(SvmMath.Round((SpyPistolPitchShare * pitch) + (crouched ? SpyPistolCrouchedPitchOffset : SpyPistolStandingPitchOffset)), view.Yaw, 0));
        c.Origin = spy.Location + (yawFrame.XAxis * (fwd.A + (fwd.B * pitch))) + (yawFrame.YAxis * right) +
            (yawFrame.ZAxis * (up.A + (up.B * pitch)));
        return c;
    }

    /// <summary>
    /// The pistol while firing round a corner, at the corner camera's target. The walking fit would put it behind the
    /// wall.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "BTW pistol without skeletal data: decoded BTW FP camera target (15 forward, +/-60 sideways, CollisionHeight - 20 - 10 high) holds the weapon beyond the wall end; right corner uses the left hand")]
    private static FCoords BtwPistolCoords(SBasePawn spy, FRotator view)
    {
        bool left = spy.BTW is BTW_.BTWFireStandLeft or BTW_.BTWFireCrouchLeft;
        FCoords wallFrame = FCoords.FromRotator(new FRotator(0, spy.Rotation.Yaw, 0));
        FCoords result = FCoords.FromRotator(new FRotator(view.Pitch, view.Yaw, 0));
        result.Origin = spy.Location + wallFrame.XAxis * 15f + wallFrame.YAxis * (left ? 60f : -60f) +
            new FVector(0f, 0f, spy.CollisionHeight - 30f);
        return result;
    }

    /// <summary>Weapon muzzle offset in front of the eye for the estimated FX bone.</summary>
    [Provenance(ProvenanceKind.Estimated, "FX bone of the first-person weapon, about 60 uu in front of the eye")]
    public const float EstimatedMuzzleForward = 60f;

    /// <summary>The downed flags of the KO actions (execute-action.md cases 320 and 11).</summary>
    [UcNative("ASBasePawn::execExecuteAction", Exe = 0x10ad6800)]
    [PortOf("nat:SBase.SBasePawn.ExecuteAction", Spec = "spec/native/execute-action.md#4-cases")]
    [Provenance(ProvenanceKind.Decoded, "execute-action.md cases 320 and 11 (ANSWERS-actions 11): no team test on bCanBeTerminated, bSleeping only while Health > 0")]
    public static void ApplyActionFlags(SBasePawn Pawn, int Action)
    {
        switch (Action)
        {
            case SBasePawn.SA_REMOVE_COLLISION:
                Pawn.m_AttackedBy = null;
                Pawn.m_AttackTarget = null;
                Pawn.bCanBeTerminated = true;
                Pawn.bLyingOnGround = true;
                if (Pawn.Health > 0)
                {
                    Pawn.bSleeping = true;
                }

                Pawn.SetCollision(true, false, false);
                break;
            case SBasePawn.SA_STANDUP:
                Pawn.bSleeping = false;
                Pawn.bCanBeTerminated = false;
                break;
        }
    }

    /// <summary>The walking state GotoWaitingState picks: by stance, and by side and weapon for the hands.</summary>
    [Provenance(ProvenanceKind.Estimated, "GotoWaitingState walking state by side, stance and weapon (movement spec owns it)")]
    public static Name WaitingStateFor(SPlayerController PC)
    {
        SBasePawn? pawn = PC.SBPawn;
        bool crouched = pawn?.bIsCrouched ?? false;
        bool armed = pawn is not null && (pawn.SPawnType == PawnType.SPAWNDEFENSE ? pawn.WeaponLoaded != 0 : pawn.WeaponLoaded > 1);
        if (crouched)
        {
            return armed ? NAME_s_PlayerWalkingCr2H : NAME_s_PlayerWalkingCr0H;
        }

        return armed ? NAME_s_PlayerWalkingSt2H : NAME_s_PlayerWalkingSt0H;
    }

    /// <summary>
    /// ChooseDeathAnimation (native 1405, game 0x10acd3e0, editor 0x11212f30): falls along the momentum where there is
    /// room. Zero momentum dies in place.
    /// </summary>
    [UcNative("ASBasePawn::execChooseDeathAnimation", Exe = 0x10acd390, Editor = 0x11212f30)]
    [PortOf("nat:SBase.SBasePawn.ChooseDeathAnimation", Spec = "spec/combat/damage-pipeline.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "ASBasePawn::ChooseDeathAnimation game 0x10acd3e0: thresholds 0.7, side test >= 0, then GetValidDeathDirection")]
    public static EDeathDirection ChooseDeathAnimation(SBasePawn Pawn, FVector Momentum)
    {
        if (Momentum.X == 0f && Momentum.Y == 0f && Momentum.Z == 0f)
        {
            return EDeathDirection.DIE_InPlace;
        }

        return ValidDeathDirection(Pawn, DeathDirectionOf(Pawn.Rotation, Momentum));
    }

    /// <summary>The direction ChooseDeathAnimation asks for, before the room check (momentum not zero).</summary>
    public static EDeathDirection DeathDirectionOf(FRotator PawnRotation, FVector Momentum)
    {
        FVector m = Momentum.SafeNormal();
        PawnRotation.GetAxes(out FVector f, out _, out _);
        float a = f.X * m.X + m.Y * f.Y + f.Z * m.Z;
        if (a <= 0f)
        {
            if (a <= -K.DeathFrontBack)
            {
                return EDeathDirection.DIE_Backward;
            }
        }
        else if (K.DeathFrontBack <= a)
        {
            return EDeathDirection.DIE_Forward;
        }

        return 0f <= m.X * f.Y - m.Y * f.X ? EDeathDirection.DIE_Left : EDeathDirection.DIE_Right;
    }

    /// <summary>
    /// GetValidDeathDirection (game 0x10acd4d0, editor 0x11206c00): the asked direction, its opposite, then the other
    /// axis. Dies in place when none has room.
    /// </summary>
    [UcNative("ASBasePawn::GetValidDeathDirection", Exe = 0x10acd4d0, Editor = 0x11206c00)]
    [PortOf("nat:SBase.SBasePawn.ChooseDeathAnimation", Spec = "spec/combat/damage-pipeline.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "GetValidDeathDirection: the try order and the room test of each direction")]
    public static EDeathDirection ValidDeathDirection(SBasePawn Pawn, EDeathDirection Asked)
    {
        ICollisionWorld? world = TraceHitZones.CollisionOf(Pawn);
        if (world is null)
        {
            return Asked;
        }

        EDeathDirection dir = Asked;
        for (int tries = 0; tries <= 3; tries++)
        {
            if (dir is >= EDeathDirection.DIE_Forward and <= EDeathDirection.DIE_Right && HasRoomToFall(world, Pawn, dir))
            {
                return dir;
            }

            if (tries is 0 or 2)
            {
                dir = dir switch
                {
                    EDeathDirection.DIE_Forward => EDeathDirection.DIE_Backward,
                    EDeathDirection.DIE_Backward => EDeathDirection.DIE_Forward,
                    EDeathDirection.DIE_Left => EDeathDirection.DIE_Right,
                    EDeathDirection.DIE_Right => EDeathDirection.DIE_Left,
                    _ => dir,
                };
            }
            else if (tries == 1)
            {
                dir = Asked is EDeathDirection.DIE_Forward or EDeathDirection.DIE_Backward ? EDeathDirection.DIE_Left : EDeathDirection.DIE_Forward;
            }
        }

        return EDeathDirection.DIE_InPlace;
    }

    /// <summary>
    /// The room test of a direction D: the box (R + 20, R + 20, H - 15) at Location + 2R D is clear, with floor within
    /// 1.25 H below Location + 1.5R D and + 2.5R D (flags 0x2df).
    /// </summary>
    private static bool HasRoomToFall(ICollisionWorld World, SBasePawn Pawn, EDeathDirection Dir)
    {
        Pawn.Rotation.GetAxes(out FVector x, out FVector y, out _);
        FVector d = Dir switch
        {
            EDeathDirection.DIE_Forward => x,
            EDeathDirection.DIE_Backward => -x,
            EDeathDirection.DIE_Left => -y,
            _ => y,
        };

        float r = Pawn.CollisionRadius;
        FVector loc = Pawn.Location;
        FVector extent = new(r + K.DeathRoomExtentGrow, r + K.DeathRoomExtentGrow, Pawn.CollisionHeight - K.DeathRoomExtentShrinkZ);
        FVector down = new(0f, 0f, Pawn.CollisionHeight * -K.DeathFloorDepth);
        FVector box = new(d.X * r + d.X * r + loc.X, d.Y * r + d.Y * r + loc.Y, d.Z * r + d.Z * r + loc.Z);
        if (World.PointCheck(out _, null, box, extent, ETraceFlags.TRACE_Level))
        {
            return false;
        }

        return HasFloor(World, Pawn, d * r * K.DeathFloorNear + loc, down) && HasFloor(World, Pawn, d * r * K.DeathFloorFar + loc, down);
    }

    private static bool HasFloor(ICollisionWorld World, SBasePawn Pawn, FVector Start, FVector Down) =>
        World.LineCheck(out _, Pawn, Start + Down, Start, default, (ETraceFlags)K.DeathFloorTraceFlags);

    /// <summary>
    /// Turns the armed spy's pistol at the first surface or pawn on the camera's line. Null without a camera.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "The pistol bone follows the aim animation toward the reticle; here it is turned straight at the camera's target")]
    public static FRotator? AimedAtCameraTarget(SPlayerController pc, Pawn owner, FVector muzzle)
    {
        if (!pc.bBehindView || PlayerCamera.Of(pc) is not { } camera || camera.m_PrevPosition.IsZero())
        {
            return null;
        }

        PlayerCalcView.NativePlayerCalcView(pc, false, out _, out FVector from, out FRotator look);
        FVector end = from + look.Vector() * Equipment.K.TraceLength;
        FVector target = GadgetWorld.Line(owner, end, from, ETraceFlags.TRACE_World | ETraceFlags.TRACE_Pawns, out FCheckResult hit)
            ? hit.Location
            : end;
        return TurnTowardCameraTarget(muzzle, look, target);
    }

    /// <summary>
    /// The turn toward the camera's target. Null when it is not far enough ahead of the muzzle, or a pawn behind the
    /// muzzle would turn the pistol back.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "The animated pistol never points behind the reticle's direction; a target behind or at the estimated muzzle keeps the camera's direction")]
    public static FRotator? TurnTowardCameraTarget(FVector muzzle, FRotator look, FVector target)
    {
        FVector d = target - muzzle;
        return (d | look.Vector()) < MinCameraTargetDistance ? null : d.Rotation();
    }

    /// <summary>Below this the camera's target is too close to turn the pistol toward.</summary>
    [Provenance(ProvenanceKind.Estimated, "Keeps the camera's own direction for targets at the muzzle")]
    public const float MinCameraTargetDistance = 16f;

    /// <summary>
    /// The placement of a weapon's FX bone without the skeleton: measured for an aimed merc rifle and a spy's pistol,
    /// else in front of the owner's eye.
    /// </summary>
    [UcNative("AActor::execGetBoneCoords")]
    [Provenance(ProvenanceKind.Estimated, "FX bone placement without the skeletal mesh: eye point plus 60 uu along the aim")]
    public static FCoords EstimatedBoneCoords(Actor Actor)
    {
        if (Actor is Inventory { Instigator: { } owner })
        {
            // A merc's mouse moves the desired rotation (the rifle's aim). A spy's moves only the camera, which the
            // drawn pistol follows.
            FRotator aim = owner.Controller is SPlayerController pc
                ? owner is SPawnAttaque ? pc.Rotation : pc.MyDesiredRotation
                : owner.Rotation;
            if (owner.Controller is null)
            {
                // A spy on another machine: the view comes packed in iYawPitchFromView (SBasePawn.TurnHead). The pawn's
                // own rotation has no pitch.
                aim = owner is SPawnAttaque { iYawPitchFromView: not 0 } remoteSpy
                    ? new FRotator((short)(remoteSpy.iYawPitchFromView >> 16), remoteSpy.iYawPitchFromView & 0xffff, 0)
                    : owner.Rotation;
            }

            FCoords c = FCoords.FromRotator(aim);
            c.Origin = owner.Location + new FVector(0f, 0f, owner.EyeHeight) + c.XAxis * EstimatedMuzzleForward;
            if (owner is SPAWNDEFENSE && owner.Controller is SPlayerController)
            {
                // The measured FX bone of the aimed rifle, where the laser starts.
                return MercAimFxCoords(owner, aim);
            }

            if (owner is SPawnAttaque spyPawn && Actor is SWeaponAttaque)
            {
                return SpyPistolCoords(spyPawn, aim);
            }

            return c;
        }

        FCoords coords = FCoords.FromRotator(Actor.Rotation);
        coords.Origin = Actor.Location;
        return coords;
    }
}
