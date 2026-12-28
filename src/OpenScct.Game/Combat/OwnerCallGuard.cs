using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;

namespace OpenScct.Game.Combat;

/// <summary>
/// The tests a server makes on what a remote owner claims in a combat or gadget call: its numbers, how far away it
/// acts, whether the world is in the way and how often it asks. The original trusts all of it. An intentional OpenSCCT
/// deviation (spec/combat/damage-pipeline.md, "Owner calls"). Each test leaves room for what an honest owner's
/// lag, jitter and small position errors do to a call.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT server checks; the original applies owner calls as they arrive")]
public static class OwnerCallGuard
{
    /// <summary>The farthest coordinate a call may name: the engine's world is +-262144 uu.</summary>
    public const float WorldLimit = 262144f;

    /// <summary>False when a number of the call is NaN, infinite or (for a vector) outside anything a map can hold.</summary>
    public static bool IsSane(in CombatCall c) => float.IsFinite(c.Float1) && IsSane(c.Vector1) && IsSane(c.Vector2);

    /// <summary>A finite vector no longer than an engine vector can honestly be (blast velocities travel at 100 times scale).</summary>
    public static bool IsSane(FVector v) =>
        SvmMath.Abs(v.X) <= WorldLimit && SvmMath.Abs(v.Y) <= WorldLimit && SvmMath.Abs(v.Z) <= WorldLimit;

    /// <summary>
    /// The server's clock for rates. Not <c>Level.TimeSeconds</c>: inside a movement command that is the owner's own
    /// clock, which he can run ahead.
    /// </summary>
    public static float Now(Actor a) => a.XLevel.WorldTimeSeconds;

    /// <summary>True when <paramref name="point"/> is within <paramref name="reach"/> of the actor.</summary>
    public static bool Within(Actor a, FVector point, float reach) => FVector.Dist(a.Location, point) < reach;

    /// <summary>The server's own eye point of a pawn.</summary>
    public static FVector Eye(Pawn pawn) => pawn.Location + CombatServices.Ports(pawn).EyePosition(pawn);

    /// <summary>True when no world geometry lies between the pawn's eye, or its middle, and the point.</summary>
    public static bool Sees(Pawn pawn, FVector point) =>
        TraceHitZones.CollisionOf(pawn) is not { } world || world.FastTrace(point, Eye(pawn)) || world.FastTrace(point, pawn.Location);
}
