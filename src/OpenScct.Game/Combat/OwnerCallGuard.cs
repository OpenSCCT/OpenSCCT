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
    /// The server's clock for rates: the network's, which keeps real time through a server stall that drops ticks, else
    /// the world's. Never <c>Level.TimeSeconds</c>: inside a movement command that is the owner's own clock.
    /// </summary>
    public static float Now(Actor a) => a.XLevel.GetService<IOwnerCallWatch>()?.Now ?? a.XLevel.WorldTimeSeconds;

    /// <summary>Counts a call that a check refused or changed; false, for the caller to return.</summary>
    public static bool Refuse(Actor a, OwnerCheck check)
    {
        a.XLevel.GetService<IOwnerCallWatch>()?.Refused(check);
        return false;
    }

    /// <summary>
    /// Takes one repeat from an allowance (<see cref="CallAllowance"/>), or counts the refusal. After a server stall the
    /// owner's calls of that whole time arrive together, so the stall is added to the ceiling.
    /// </summary>
    public static bool Take(ref CallAllowance allowance, Actor a, float interval, float ceiling, OwnerCheck check)
    {
        IOwnerCallWatch? watch = a.XLevel.GetService<IOwnerCallWatch>();
        if (!allowance.Take(Now(a), interval, ceiling + (watch?.Stall ?? 0f)))
        {
            return Refuse(a, check);
        }

        watch?.Measured(check, ceiling - allowance.Saved);
        return true;
    }

    /// <summary>The server's own eye point of a pawn.</summary>
    public static FVector Eye(Pawn pawn) => pawn.Location + CombatServices.Ports(pawn).EyePosition(pawn);

    /// <summary>
    /// True when the pawn could have seen or reached the point: from his eye or middle now, from where he was in the
    /// last second, or from a step to any side of him. A step covers a corner or a ledge that the two machines place
    /// him on different sides of.
    /// </summary>
    public static bool Sees(SBasePawn pawn, FVector point)
    {
        if (TraceHitZones.CollisionOf(pawn) is not { } world)
        {
            return true;
        }

        FVector eye = Eye(pawn);
        FVector raise = eye - pawn.Location;
        for (int i = 0; i < pawn.RecentPlaceCount; i++)
        {
            FVector place = pawn.RecentPlace(i);
            if (world.FastTrace(point, place + raise) || (i == 0 && world.FastTrace(point, place)))
            {
                return true;
            }
        }

        for (int i = 0; i < 10; i++)
        {
            FVector side = i switch
            {
                8 => new FVector(0f, 0f, 1f),
                9 => new FVector(0f, 0f, -1f),
                _ => new FRotator(0, i * 8192, 0).Vector(),
            };
            FVector from = eye + side * K.OwnerSideStep;
            if (world.FastTrace(from, eye) && world.FastTrace(point, from))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The least distance from the point to the pawn's eye or middle, now or in the last second.</summary>
    public static float Reach(SBasePawn pawn, FVector point)
    {
        FVector raise = Eye(pawn) - pawn.Location;
        float least = float.MaxValue;
        for (int i = 0; i < pawn.RecentPlaceCount; i++)
        {
            FVector place = pawn.RecentPlace(i);
            least = SvmMath.Min(least, SvmMath.Min(FVector.Dist(place, point), FVector.Dist(place + raise, point)));
        }

        return least;
    }

    /// <summary>
    /// True when two bodies were ever as near as this in the last second: <paramref name="flat"/> apart at most, and the
    /// first one between <paramref name="low"/> and <paramref name="high"/> above the second. The owner acts on the other
    /// player as his screen shows him, which on a slow link is most of a second ago.
    /// </summary>
    public static bool Met(SBasePawn a, SBasePawn b, float flat, float low, float high)
    {
        for (int i = 0; i < a.RecentPlaceCount; i++)
        {
            for (int j = 0; j < b.RecentPlaceCount; j++)
            {
                FVector d = a.RecentPlace(i) - b.RecentPlace(j);
                if (d.Z >= low && d.Z <= high && d.X * d.X + d.Y * d.Y < flat * flat)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
