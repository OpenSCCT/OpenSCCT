using OpenScct.Core;
using OpenScct.Physics.Conveyors;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// How running conveyors affect a walking bot (spec/additions/conveyors.md#bots). They switch and reverse during a
/// round, so nothing is stored in the graph.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT addition: spec/additions/conveyors.md#bots")]
public static class NavConveyors
{
    /// <summary>Cost factor when a belt runs against the bot too fast to make headway.</summary>
    public const float Against = 100f;

    /// <summary>Factor on a walk's time for the belt under its middle. 1 off the conveyors.</summary>
    public static float Factor(ConveyorField field, FVector from, FVector to, float speed)
    {
        FVector mid = (from + to) * 0.5f;
        var way = new FVector(to.X - from.X, to.Y - from.Y, 0f);
        if (way.SizeSquared2D() < 1f || field.FindCarrier(mid, AiK.PawnRadius, ConveyorCargo.Pawns, out FVector belt) is null)
        {
            return 1f;
        }

        float made = Headway(way.SafeNormal(), belt, speed);
        return made <= 0f ? Against : SvmMath.Min(Against, speed / made);
    }

    /// <summary>Direction to walk in so that the walk plus <paramref name="belt"/> goes the wanted way.</summary>
    public static FVector Heading(FVector direction, FVector belt, float speed)
    {
        float made = Headway(direction, belt, speed);
        FVector flatBelt = new(belt.X, belt.Y, 0f);
        FVector walk = made > 0f ? direction * made - flatBelt : -(flatBelt - direction * (flatBelt | direction));
        return walk.SizeSquared2D() > 1e-6f ? walk.SafeNormal() : direction;
    }

    /// <summary>Speed gained along the way on a belt. 0 or less when no heading works.</summary>
    private static float Headway(FVector direction, FVector belt, float speed)
    {
        float along = belt.X * direction.X + belt.Y * direction.Y;
        float acrossSq = belt.X * belt.X + belt.Y * belt.Y - along * along;
        float room = speed * speed - acrossSq;
        return room <= 0f ? 0f : along + SvmMath.Sqrt(room);
    }
}
