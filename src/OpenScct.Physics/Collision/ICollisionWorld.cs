using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;

namespace OpenScct.Physics.Collision;

/// <summary>
/// Collision queries with UE2 semantics. A zero <c>Extent</c> traces a line, else a box with those half sizes is swept.
/// <c>SourceActor</c> is ignored, and <see cref="ETraceFlags.TRACE_Blocking"/> only tests what blocks it.
/// Deterministic: the nearest hit wins, and ties go to the lowest collider, then primitive index.
/// </summary>
public interface ICollisionWorld
{
    /// <summary>
    /// First hit of a line or box trace (UE2 SingleLineCheck). The result is inverted: true means something was hit.
    /// </summary>
    bool LineCheck(out FCheckResult Hit, Actor? SourceActor, FVector End, FVector Start, FVector Extent, ETraceFlags TraceFlags);

    /// <summary>
    /// The first contact with every collider and actor on the trace, sorted by time, up to the first world BSP hit.
    /// Clears and fills <paramref name="Hits"/> and returns the count.
    /// </summary>
    int MultiLineCheck(List<FCheckResult> Hits, Actor? SourceActor, FVector End, FVector Start, FVector Extent, ETraceFlags TraceFlags);

    /// <summary>True when a box of <paramref name="Extent"/> at <paramref name="Location"/> overlaps something.</summary>
    bool PointCheck(out FCheckResult Hit, Actor? SourceActor, FVector Location, FVector Extent, ETraceFlags TraceFlags);

    /// <summary>Overlap using the body shape used by movement sweeps, including cylinders against static meshes.</summary>
    bool OverlapMoveShape(out FCheckResult hit, Actor? source, FVector location, FVector extent, ETraceFlags flags) =>
        PointCheck(out hit, source, location, extent, flags);

    /// <summary>True when a round body (an upright capsule) can move from <paramref name="from"/> to <paramref name="to"/>.</summary>
    bool RoundClear(Actor? source, FVector from, FVector to, float radius, float halfHeight, ETraceFlags flags, out FCheckResult hit) =>
        !LineCheck(out hit, source, to, from, new FVector(radius, radius, halfHeight), flags);

    /// <summary>True when a zero-extent line from <paramref name="Start"/> to <paramref name="End"/> hits no world geometry (UnrealScript FastTrace).</summary>
    bool FastTrace(FVector End, FVector Start);

    /// <summary>Zone index of a point (ZONE record; 0 is the default zone).</summary>
    int GetZoneIndex(FVector Location);

    /// <summary>The ZoneInfo actor of a point's zone, or null when unbound.</summary>
    ZoneInfo? GetZoneInfo(FVector Location);
}
