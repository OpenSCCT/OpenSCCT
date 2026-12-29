using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.Svm;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

public partial class SPlayerController
{
    /// <summary>
    /// The PlayerMove of a crawling spy: he turns toward the push and crawls along his facing, or backs out when the
    /// push is behind him. Every other request of the walk is dropped. In a crawlspace a push roughly along it turns
    /// him exactly along it, so he does not scrape the walls.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "SCDA_Online.exe execSpyHyperCrouch_PawnMove 0x10bc5490: turn rate, backing out, no other action (docs/CRAWLSPACES.md)")]
    private void CrawlMove(SBasePawn pawn, float DeltaTime)
    {
        ClampStick();
        eventUpdateRotation(DeltaTime, 1f);
        bPressedJump = false;
        bRollAction = false;
        bToggleUsing = 0;
        oldbUsing = bUsing;
        bToggleBTW = 0;
        oldbUseBackToWall = bUseBackToWall;
        _ = TakeGrabOnly();

        MovementMath.FlatAxes(Rotation, out FVector x, out FVector y);
        FVector push = x.SafeNormal() * aForward + y.SafeNormal() * aStrafe;
        push.Z = 0f;
        float stick = push.Size() / MovementK.StickFullScale;
        FVector accel = default;
        if (stick > 0.05f)
        {
            push = push.SafeNormal();
            FVector facing = new FRotator(0, pawn.Rotation.Yaw, 0).Vector();
            bool back = (facing | push) < Crawling.BackOut;
            FVector heading = back ? -push : push;
            if (pawn.XLevel.GetService<CrawlField>()?.Along(pawn.Feet, heading) is { } space)
            {
                heading = (space.Axis | heading) > 0f ? space.Axis : -space.Axis;
            }

            FRotator r = pawn.Rotation;
            float turn = FRotator.NormalizeAxis(MovementMath.Yaw(heading) - r.Yaw);
            float step = Crawling.TurnRate * DeltaTime;
            r.Yaw += MovementMath.Int(Math.Clamp(turn, -step, step));
            pawn.Rotation = r;
            facing = new FRotator(0, r.Yaw, 0).Vector();
            float along = MathF.Max(0f, facing | heading);
            accel = facing * ((back ? -along : along) * SvmMath.Min(stick, 1f) * Crawling.FullRequest(pawn));
        }

        pawn.GroundSpeed = GroundSpeedFor(pawn, accel);
        SendMove(DeltaTime, accel);
    }
}
