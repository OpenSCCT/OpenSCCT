using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Movement;

namespace OpenScct.Server;

/// <summary>
/// The server's check of a reposition target (vVandammePos). The walk to it ends with a snap that ignores the world, so
/// an unchecked target is a teleport. An OpenSCCT addition: the original takes any.
/// </summary>
public static class RepositionCheck
{
    /// <summary>
    /// The longest honest walks: 350 uu to a pawn to terminate, 300 to a terminal, 130 back and 297 down from a hoist.
    /// The rest is room for how far the server's pawn is behind its owner.
    /// </summary>
    public const float FlatReach = 600f, HeightReach = 500f;

    /// <summary>More for a pawn on a mover, whose copies can be a second of travel apart.</summary>
    public const float MoverReach = 400f;

    /// <summary>The target when the pawn can get there, else the place the pawn has.</summary>
    public static FVector Accept(Pawn pawn, FVector target, NetGuardStats? guards = null)
    {
        FVector way = target - pawn.Location;
        float more = pawn.Base is { bWorldGeometry: false } ? MoverReach : 0f;
        if (way.Size2D() > FlatReach + more || Math.Abs(way.Z) > HeightReach + more) return Refuse(pawn, guards);
        if (pawn.XLevel?.PhysicsDriver is not PhysicsDriver driver) return target;
        // Thin lines: the target may stand close to a wall or behind a low edge, and only a wall between the two
        // matters. A lift or a drop goes round its edge.
        ReadOnlySpan<float> heights = [0f, 40f, 70f, -30f];
        foreach (float height in heights)
        {
            var up = new FVector(0f, 0f, height);
            if (Open(driver, pawn, pawn.Location, pawn.Location + up) && Open(driver, pawn, pawn.Location + up, target + up) &&
                Open(driver, pawn, target + up, target)) return target;
        }

        var over = new FVector(target.X, target.Y, pawn.Location.Z);
        if (Open(driver, pawn, pawn.Location, over) && Open(driver, pawn, over, target)) return target;
        var above = new FVector(pawn.Location.X, pawn.Location.Y, target.Z);
        return Open(driver, pawn, pawn.Location, above) && Open(driver, pawn, above, target) ? target : Refuse(pawn, guards);
    }

    private static FVector Refuse(Pawn pawn, NetGuardStats? guards)
    {
        guards?.Count(NetGuard.MoveRepositionTarget);
        return pawn.Location;
    }

    // Movers do not count: a door can be open on the client's copy already.
    private static bool Open(PhysicsDriver driver, Pawn pawn, FVector from, FVector to) =>
        !driver.Collision.LineCheck(out _, pawn, to, from, new FVector(1f, 1f, 1f),
            ETraceFlags.TRACE_Level | ETraceFlags.TRACE_LevelGeometry);
}
