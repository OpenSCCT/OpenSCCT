using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// What a merc's eye makes of a camo suit in the normal view (docs/AI.md, "The camouflage suit"). The suit draws what is
/// behind the spy, pushed aside by up to 10 pixels of a 640 by 480 picture, less with distance and not at all from
/// 1500 uu on (docs/RENDERING.md, "Cloak"): a mirage, plain close by and on the move, nothing in the dark or far off. The
/// numbers are the bots' and not the game's.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "Bot perception tuning: how well a person makes out the drawn refraction of the camo suit")]
public static class AiShimmer
{
    /// <summary>Beyond this the shift is under three pixels on a figure this small: nobody notices it (uu).</summary>
    public const float Range = 1100f;

    /// <summary>The most it shows: right in front of him, running, in the light. A plain body in the light has 1.</summary>
    public const float Most = 0.38f;

    /// <summary>
    /// The share left of a spy who stands still, from <see cref="StillNear"/> uu on and at arm's length, where the bent
    /// picture is as tall as the screen, and the speed that shows all of it (uu/s).
    /// </summary>
    public const float StillShare = 0.18f, StillShareTouching = 0.45f, StillNear = 300f, FullSpeed = 170f;

    /// <summary>The light, on him or behind him, that shows all of it for the best eyes. Weaker eyes need twice their threshold.</summary>
    public const float FullLight = 0.25f;

    /// <summary>How far behind the spy the light counts that shines through him (uu).</summary>
    public const float Behind = 150f;

    /// <summary>The share left at the edge of what he pays attention to. Outside it he notices nothing.</summary>
    public const float EdgeShare = 0.25f;

    /// <summary>Weaker than this it is no sight at all.</summary>
    public const float Least = 0.05f;

    /// <summary>This strong, it can be recognised for a spy. Weaker it is only something odd to look at.</summary>
    public const float Sure = 0.12f;

    /// <summary>
    /// 0 to <see cref="Most"/>, in the middle of the view and nothing in the way: by the distance, the spy's speed over the
    /// floor and the light on him or behind him, whichever is stronger.
    /// </summary>
    public static float Strength(float distance, float speed, float light, float lightThreshold)
    {
        if (distance >= Range) return 0f;
        float moves = SvmMath.Lerp(SvmMath.Lerp(StillShareTouching, StillShare, SvmMath.Clamp(distance / StillNear, 0f, 1f)), 1f, SvmMath.Clamp(speed / FullSpeed, 0f, 1f));
        float lit = SvmMath.Clamp(light / SvmMath.Max(FullLight, 2f * lightThreshold), 0f, 1f);
        return Most * (1f - (SvmMath.Max(0f, distance) / Range)) * moves * lit;
    }

    /// <summary>The light a suit shows by, seen from <paramref name="eye"/>.</summary>
    public static float Light(AiWorld world, Pawn spy, FVector eye)
    {
        FVector away = (spy.Location - eye).SafeNormal();
        float on = world.LightOn(spy, eye);
        return on >= FullLight * 2f ? on : SvmMath.Max(on, world.LightAt(spy.Location + (away * Behind), AiK.PawnRadius, eye, spy));
    }
}
