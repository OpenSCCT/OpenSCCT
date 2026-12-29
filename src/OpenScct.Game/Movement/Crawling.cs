using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Provenance;

namespace OpenScct.Game.Movement;

/// <summary>
/// A spy's crawl through the map's crawlspaces (docs/CRAWLSPACES.md). Entering, the speed and leaving depend only on
/// the move and the pawn, and run inside the move (<see cref="Step"/>). So the server, the owner's prediction and the
/// replay of a correction all come to the same body without a message of their own.
/// </summary>
public static partial class Crawling
{
    [Provenance(ProvenanceKind.Decoded, "Double Agent versus Engine.u, LevelInfo: the SpyHyperCrouch capsule's radius 38 (76 high)")]
    public const float HalfHeight = 38f;

    [Provenance(ProvenanceKind.Estimated, "Half a crouched run. The original takes the speed from its crawl animations (SCDA_Online.exe 0x10bc5877), which were not measured")]
    public const float Speed = 110f;

    [Provenance(ProvenanceKind.Decoded, "SCDA_Online.exe 0x10bbe4a7: the trace ahead")]
    public const float Reach = 50f;

    [Provenance(ProvenanceKind.Decoded, "SCDA_Online.exe 0x10bbe675 to 0x10bbe6f7, constant at 0x10fe7814: facing and wall against the push")]
    public const float Aligned = 0.7f;

    [Provenance(ProvenanceKind.Decoded, "SCDA_Online.exe 0x10bc5560: rotator units a second")]
    public const float TurnRate = 20000f;

    [Provenance(ProvenanceKind.Decoded, "SCDA_Online.exe 0x10bc55f3: a push this far behind the facing backs out")]
    public const float BackOut = -0.3f;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: the eye 60 uu above the floor, under the lowest ceiling")]
    public const float EyeHeight = 22f;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: how fast a spy at an opening is moved in line with it, in uu a second")]
    public const float LineUpSpeed = 120f;

    [Provenance(ProvenanceKind.Decoded, "Double Agent versus camera settings, [ECM_HyperCrouch]: minPitch and maxPitch")]
    public const int ViewPitchMin = -4500, ViewPitchMax = 3000;

    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: how fast a view outside those limits is brought inside when he goes down, in rotator units a second")]
    public const float ViewPitchSpeed = 16000f;

    /// <summary>
    /// The spy's unarmed view pitch after this frame's input: the usual limits, or the narrow ones of the crawl, into which
    /// a steeper view is brought without a jump.
    /// </summary>
    public static int ViewPitch(SBasePawn? pawn, int before, int wanted, float dt)
    {
        wanted = SvmMath.Clamp(wanted, MovementK.PitchMin, MovementK.PitchMax);
        if (pawn is not { IsCrawling: true })
        {
            return wanted;
        }

        int ease = MovementMath.Int(ViewPitchSpeed * dt);
        return SvmMath.Clamp(wanted, SvmMath.Min(ViewPitchMin, before + ease), SvmMath.Max(ViewPitchMax, before - ease));
    }

    /// <summary>The highest sill or drop at a mouth.</summary>
    public const float StepHeight = Physics.K.MAXSTEPHEIGHT;

    /// <summary>Kept between the body and a side wall when lining up.</summary>
    public const float SideMargin = 1f;

    /// <summary>The acceleration request of a full stick: it gives <see cref="Speed"/> by the walking formula.</summary>
    public static float FullRequest(SBasePawn pawn) => Speed * MovementK.SpeedDivisor / pawn.RunningSpeed;

    /// <summary>The crawl's part of a move, before the acceleration goes to the pawn.</summary>
    public static void Step(SPlayerController pc, SBasePawn pawn, ref FVector accel, float deltaTime)
    {
        if (pawn.XLevel.GetService<CrawlField>() is not { } field || pawn is not SPawnAttaque || pawn.Role == ENetRole.ROLE_SimulatedProxy)
        {
            return;
        }

        if (!pawn.IsCrawling)
        {
            TryEnter(pc, pawn, field, ref accel, deltaTime);
        }
        else if (!field.Contains(pawn.Feet) && FitsCrouched(pawn) && !GoesOnUnder(pawn, field, accel))
        {
            pawn.SetCrawling(false);
            return;
        }

        if (pawn.IsCrawling && pawn.Physics == EPhysics.PHYS_Walking)
        {
            if (field.Anywhere)
            {
                OntoSill(pawn, accel);
            }

            float most = FullRequest(pawn);
            if (accel.SizeSquared() > most * most)
            {
                accel = accel.SafeNormal() * most;
            }

            pawn.GroundSpeed = SPlayerController.GroundSpeedFor(pawn, accel);
        }
    }

    /// <summary>The crouched body fits with its feet where the crawling pawn's are.</summary>
    public static bool FitsCrouched(SBasePawn pawn)
    {
        FVector up = pawn.Location + new FVector(0f, 0f, pawn.CrouchHeight - pawn.CollisionHeight);
        return !Blocked(pawn, up, up, pawn.CrouchHeight);
    }

    /// <summary>The state and the hands a crawl starts from.</summary>
    private static bool MayEnter(SPlayerController pc, SBasePawn pawn) =>
        pawn.bIsCrouched && pawn.Health > 0 && pawn.Physics == EPhysics.PHYS_Walking && pawn.WeaponLoaded == 0 && pawn.HandItem is null &&
        !pawn.bWeaponTransit && !pawn.bIsRolling && !pawn.bStickyShocking && !pc.bTazered && pawn.BTW == BTW_.NOBTW &&
        pc.GetStateName() == MovementStateNames.s_PlayerWalkingCr0H;

    private static void TryEnter(SPlayerController pc, SBasePawn pawn, CrawlField field, ref FVector accel, float deltaTime)
    {
        var push = new FVector(accel.X, accel.Y, 0f);
        if (push.SizeSquared() < 1f || !MayEnter(pc, pawn))
        {
            return;
        }

        push = push.SafeNormal();
        if ((new FRotator(0, pawn.Rotation.Yaw, 0).Vector() | push) <= Aligned)
        {
            return;
        }

        FVector feet = pawn.Feet;
        for (int i = 0; i < field.Spaces.Count; i++)
        {
            CrawlSpace space = field.Spaces[i];
            float along = space.Axis | push;
            if (MathF.Abs(along) <= Aligned)
            {
                continue;
            }

            FVector ahead = space.Axis * (along > 0f ? Reach : -Reach);
            float sill = space.Location.Z - feet.Z;
            if (MathF.Abs(sill) > StepHeight + 2.5f || !space.Contains(feet + ahead) ||
                !Blocked(pawn, pawn.Location, pawn.Location + ahead, pawn.CollisionHeight))
            {
                continue;
            }

            // Off to one side of the opening: the push slides him in line with it first.
            FVector local = space.Local(feet);
            float room = space.SideRoom(pawn.CollisionRadius);
            if (MathF.Abs(local.Y) > room)
            {
                float off = local.Y > 0f ? room - local.Y : -room - local.Y;
                float slide = Math.Clamp(off, -LineUpSpeed * deltaTime, LineUpSpeed * deltaTime);
                Shift(pawn, new FVector(-space.Axis.Y, space.Axis.X, 0f) * slide);
                accel = default;
                return;
            }

            float lift = MathF.Max(0f, sill) + 1f;
            FVector low = pawn.Location + new FVector(0f, 0f, lift - (pawn.CollisionHeight - HalfHeight));
            if (Blocked(pawn, low, low + ahead, HalfHeight))
            {
                continue;
            }

            pawn.SetCrawling(true);
            if (sill > 2.5f)
            {
                // The walk's step up would lift him against the lintel, so he goes onto the sill here.
                Shift(pawn, new FVector(0f, 0f, lift));
                Shift(pawn, ahead * 0.2f);
            }

            return;
        }

        if (field.Anywhere && pc.Player is not AiViewport)
        {
            TryEnterAnywhere(pawn, push, ref accel, deltaTime);
        }
    }

    private static void Shift(SBasePawn pawn, FVector delta) =>
        MovementNatives.Driver(pawn)?.MoveActor(pawn, delta, pawn.Rotation, out _);

    private static bool Blocked(SBasePawn pawn, FVector from, FVector to, float halfHeight) =>
        MovementNatives.Driver(pawn) is { } driver && driver.BodyBlocked(pawn, from, to, halfHeight);
}
