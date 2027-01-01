using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;

namespace OpenScct.Game.Combat;

/// <summary>
/// The server's checks on a remote owner's calls: sane numbers, reach, sight and rate (spec/combat/damage-pipeline.md,
/// "Owner calls"). Each leaves room for an honest owner's lag.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT server checks; the original applies owner calls as they arrive")]
public static class OwnerCallGuard
{
    /// <summary>The farthest coordinate a call may name: the engine's world is +-262144 uu.</summary>
    public const float WorldLimit = 262144f;

    /// <summary>False for NaN, infinity or a vector outside anything a map can hold.</summary>
    public static bool IsSane(in CombatCall c) => float.IsFinite(c.Float1) && IsSane(c.Vector1) && IsSane(c.Vector2);

    /// <summary>
    /// False for a vector that is not finite or too long. Blast velocities travel at 100 times scale.
    /// </summary>
    public static bool IsSane(FVector v) =>
        SvmMath.Abs(v.X) <= WorldLimit && SvmMath.Abs(v.Y) <= WorldLimit && SvmMath.Abs(v.Z) <= WorldLimit;

    /// <summary>
    /// The server's clock for rates. Never <c>Level.TimeSeconds</c>, which is the owner's clock inside a movement
    /// command.
    /// </summary>
    public static float Now(Actor a) => a.XLevel.GetService<IOwnerCallWatch>()?.Now ?? a.XLevel.WorldTimeSeconds;

    /// <summary>Counts a call that a check refused or changed; false, for the caller to return.</summary>
    public static bool Refuse(Actor a, OwnerCheck check)
    {
        a.XLevel.GetService<IOwnerCallWatch>()?.Refused(check);
        return false;
    }

    /// <summary>
    /// Takes one repeat from an allowance. A server stall raises the ceiling, because its calls arrive together.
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
    /// True when the pawn could have seen the point from where it is, was in the last second, or a step to any side.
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
    /// True when the two bodies were this near at any time in the last second. Heights are of the first above the
    /// second.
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
