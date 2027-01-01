using System;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Movement;

namespace OpenScct.Game.Camera;

/// <summary>The optional first-person view of a spy, kept inside the body and out of walls.</summary>
public static class SpyPerspectiveCamera
{
    /// <summary>Default clearance for the renderer's 2 uu near plane. Renderers can pass their own.</summary>
    public const float DefaultClearance = 8f;

    // Blocks on moving doors and props, but not on pawns or triggers. Does not ask for bBlockCamera: a wall that blocks
    // players must hide the view too. Queries pass no source actor, because traversal switches its collision off.
    private const ETraceFlags TraceFlags = CameraK.CameraTraceFlags;

    /// <summary>An eye inside the current collision body, also right after entering a low vent.</summary>
    public static FVector EyeLocation(SPawnAttaque pawn, float clearance = DefaultClearance)
    {
        float height = MathF.Max(0f, pawn.CollisionHeight - clearance);
        // Not EyeHeight: the original camera's vertical smoothing can leave it below the body's centre after a climb or
        // a correction. Rendering already interpolates between eye samples.
        return pawn.Location + new FVector(0f, 0f, Math.Clamp(pawn.BaseEyeHeight, 0f, height));
    }

    /// <summary>
    /// Checks the final camera against walls. <paramref name="withinBody"/> keeps it inside the collision body, else it
    /// sweeps from a safe eye. False means no safe place exists and the caller must hide the world.
    /// </summary>
    public static bool TryConstrain(SPawnAttaque pawn, FVector desired, out FVector safe,
        float clearance = DefaultClearance, bool withinBody = true)
    {
        safe = pawn.Location;
        if (!float.IsFinite(clearance) || clearance <= 0f ||
            !float.IsFinite(desired.X) || !float.IsFinite(desired.Y) || !float.IsFinite(desired.Z) ||
            pawn.XLevel?.PhysicsDriver is not PhysicsDriver driver) return false;

        ICollisionWorld world = driver.Collision;
        var extent = new FVector(clearance, clearance, clearance);
        if (world.PointCheck(out _, null, safe, extent, TraceFlags)) return false;

        if (withinBody)
        {
            // The square sweep box must fit inside the pawn's cylinder even at a corner.
            float radius = MathF.Max(0f, pawn.CollisionRadius - clearance * MathF.Sqrt(2f));
            float height = MathF.Max(0f, pawn.CollisionHeight - clearance);
            FVector offset = desired - pawn.Location;
            float horizontal = MathF.Sqrt(offset.X * offset.X + offset.Y * offset.Y);
            if (horizontal > radius && horizontal > 0f)
            {
                offset.X *= radius / horizontal;
                offset.Y *= radius / horizontal;
            }
            offset.Z = Math.Clamp(offset.Z, -height, height);
            desired = pawn.Location + offset;
        }
        else
        {
            safe = Sweep(world, safe, EyeLocation(pawn, clearance), extent);
        }

        safe = Sweep(world, safe, desired, extent);
        return !world.PointCheck(out _, null, safe, extent, TraceFlags);
    }

    private static FVector Sweep(ICollisionWorld world, FVector start, FVector end, FVector extent)
    {
        if (start == end || !world.LineCheck(out FCheckResult hit, null, end, start, extent, TraceFlags)) return end;
        FVector delta = end - start;
        float distance = delta.Size();
        // Pull back slightly from contact. Not every collision provider has a margin in its hit time.
        float fraction = Math.Clamp(hit.Time - (distance > 0f ? 0.1f / distance : 0f), 0f, 1f);
        return start + delta * fraction;
    }
}
