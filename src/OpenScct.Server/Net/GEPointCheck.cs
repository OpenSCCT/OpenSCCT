using System;
using OpenScct.Content;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net;
using OpenScct.Physics.Movement;
using OpenScct.Provenance;

namespace OpenScct.Server;

/// <summary>
/// The server's check of a traversal point a client proposes (ZipP1, ZipP2, NewZipP1, NewZipP2 of a ledge, pipe,
/// ladder, fence, hand over hand or zip line). The points travel as vectors and arrive rounded to whole units
/// (spec/net/model.md rule 11), so the server's copy of the line would sit up to 0.87 uu off the client's and its
/// pawn drift from the client's along it. A proposed point within rounding of a point of one of the map's GEs is
/// taken as that exact point. A pair that is no GE of the map is not used at all: the original takes any point, which
/// lets a client hang in the air or be pulled across the map.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "addition of the rewrite (spec/net/move-protocol.md rule 14): the original applies the rounded points without a check")]
public static class GEPointCheck
{
    /// <summary>How far a rounded point can be from the point it was rounded from (half a unit on each axis).</summary>
    public const float RoundingReach = 0.8661f;

    /// <summary>Half a unit on one axis, with room for the float error of the GE's coordinates.</summary>
    public const float AxisReach = 0.501f;

    /// <summary>The same for a ledge lengthened from rounded points: rounded once more, with the float error of its length.</summary>
    public const float LengthenedReach = 1.8f;

    /// <summary>
    /// How far a pawn can be from the GE it takes hold of: honest grabs stay within 160 uu, and a reposition to a pipe's or
    /// a ladder's top within 110. The rest is room for a fast fall and a late correction.
    /// </summary>
    public const float HoldReach = 400f;

    /// <summary>The same on a map with GEs on movers, whose copies can be a second of travel apart.</summary>
    public const float MovingReach = 1200f;

    /// <summary>
    /// The two points of a GE a client proposed, or null when they are no GE of this map: the pawn then keeps the points it
    /// has. A GE attached to a mover arrives as the client's copy of the mover had it, some ticks of travel from this
    /// machine's: it becomes that GE's points on the server's copy (<see cref="PhysicsDriver.ClientGEPoints"/>). Any other
    /// pair is checked point by point (<see cref="Exact"/>). A map without GEs has nothing to check against.
    /// </summary>
    public static (FVector P1, FVector P2)? TryPair(Pawn pawn, FVector p1, FVector p2, NetGuardStats? guards = null)
    {
        if (pawn.XLevel?.PhysicsDriver is not PhysicsDriver driver || driver.GEs.Count == 0) return (p1, p2);
        if (driver.ClientGEPoints(pawn, ref p1, ref p2)) return (p1, p2);
        var ges = driver.GEs;
        for (int i = 0; i < ges.Count; i++)
        {
            if (Holds(ges[i], p1) && Holds(ges[i], p2)) return (Exact(pawn, p1), Exact(pawn, p2));
        }

        // Two ledges that run on are held as one on the converted Double Agent maps.
        if (driver.HeldOrLengthenedLedge(pawn, ref p1, ref p2, LengthenedReach)) return (p1, p2);

        // A mover that is far ahead of the client's copy (a fast one, or a client behind a stall) still carries the same line.
        // The hold itself is checked against the pawn's distance.
        if (ges.HasMoving && ges.MovingMatch(p1, p2, null, pawn.Location, MovingReach) is { } moved)
            return ((p2 - p1) | (moved.P1 - moved.P0)) < 0f ? (moved.P1, moved.P0) : (moved.P0, moved.P1);
        guards?.Count(NetGuard.MoveTraversalPoints);
        return null;
    }

    // A point of the GE, or one along it (rounded on the wire).
    private static bool Holds(GERecord ge, FVector p)
    {
        for (int k = 1; k < ge.Points.Length; k++)
        {
            if (DistanceSquared(p, ge.Points[k - 1], ge.Points[k]) <= RoundingReach * RoundingReach) return true;
        }

        return false;
    }

    /// <summary>The pawn is near enough to the segment to hold it.</summary>
    public static bool WithinReach(Pawn pawn, FVector p1, FVector p2)
    {
        float reach = pawn.XLevel?.PhysicsDriver is PhysicsDriver { GEs.HasMoving: true } ? MovingReach : HoldReach;
        return DistanceSquared(pawn.Location, p1, p2) <= reach * reach;
    }

    private static float DistanceSquared(FVector p, FVector a, FVector b)
    {
        FVector along = b - a;
        float length = along.SizeSquared();
        float t = length > 0f ? Math.Clamp(((p - a) | along) / length, 0f, 1f) : 0f;
        return (a + along * t - p).SizeSquared();
    }

    /// <summary>The GE point <paramref name="proposed"/> was rounded from, or <paramref name="proposed"/> itself.</summary>
    public static FVector Exact(Actor? pawn, FVector proposed)
    {
        if (pawn?.XLevel?.PhysicsDriver is not PhysicsDriver driver)
        {
            return proposed;
        }

        var ges = driver.GEs;
        float best = RoundingReach * RoundingReach;
        FVector found = proposed;
        for (int i = 0; i < ges.Count; i++)
        {
            GERecord ge = ges[i];
            for (int k = 0; k < ge.Points.Length; k++)
            {
                FVector p = ge.Points[k];
                float d = (p - proposed).SizeSquared();
                if (d <= best && Math.Abs(p.X - proposed.X) <= AxisReach && Math.Abs(p.Y - proposed.Y) <= AxisReach &&
                    Math.Abs(p.Z - proposed.Z) <= AxisReach)
                {
                    best = d;
                    found = p;
                }
            }
        }

        return found;
    }
}
