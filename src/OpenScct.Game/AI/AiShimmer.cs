using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>How a merc sees a camo suit in the normal view (docs/AI.md, "The camouflage suit").</summary>
[Provenance(ProvenanceKind.Estimated, "Bot perception tuning: how well a person makes out the drawn refraction of the camo suit")]
public static class AiShimmer
{
    /// <summary>Farthest the shimmer is noticed (uu). Beyond it the shift is under three pixels.</summary>
    public const float Range = 1100f;

    /// <summary>Strongest shimmer: right in front, running and lit. A plain lit body has 1.</summary>
    public const float Most = 0.38f;

    /// <summary>Share left for a spy who stands still, far and near, and the speed that shows it all (uu/s).</summary>
    public const float StillShare = 0.18f, StillShareTouching = 0.45f, StillNear = 300f, FullSpeed = 170f;

    /// <summary>Light that shows the full shimmer to the best eyes. Weaker eyes need up to twice as much.</summary>
    public const float FullLight = 0.25f;

    /// <summary>How far behind the spy to sample the light that shines through (uu).</summary>
    public const float Behind = 150f;

    /// <summary>Share left at the edge of the focus. Outside it the shimmer is not noticed.</summary>
    public const float EdgeShare = 0.25f;

    /// <summary>Below this nothing is seen.</summary>
    public const float Least = 0.05f;

    /// <summary>Strength from which the shimmer is recognised as a spy and not just something odd.</summary>
    public const float Sure = 0.12f;

    /// <summary>Shimmer strength, 0 to <see cref="Most"/>, from distance, speed and light.</summary>
    public static float Strength(float distance, float speed, float light, float lightThreshold)
    {
        if (distance >= Range) return 0f;
        float moves = SvmMath.Lerp(SvmMath.Lerp(StillShareTouching, StillShare, SvmMath.Clamp(distance / StillNear, 0f, 1f)), 1f, SvmMath.Clamp(speed / FullSpeed, 0f, 1f));
        float lit = SvmMath.Clamp(light / SvmMath.Max(FullLight, 2f * lightThreshold), 0f, 1f);
        return Most * (1f - (SvmMath.Max(0f, distance) / Range)) * moves * lit;
    }

    /// <summary>The stronger of the light on the suit and behind it, seen from <paramref name="eye"/>.</summary>
    public static float Light(AiWorld world, Pawn spy, FVector eye)
    {
        FVector away = (spy.Location - eye).SafeNormal();
        float on = world.LightOn(spy, eye);
        return on >= FullLight * 2f ? on : SvmMath.Max(on, world.LightAt(spy.Location + (away * Behind), AiK.PawnRadius, eye, spy));
    }
}
