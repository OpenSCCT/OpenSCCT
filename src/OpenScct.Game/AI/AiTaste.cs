using System;
using OpenScct.Core;

namespace OpenScct.Game.AI;

/// <summary>
/// What a bot likes in one life: a smooth field over the map and a number for each thing it chooses among, both from
/// one seeded draw. Two good routes, objectives or walls that score nearly the same come out differently from life to
/// life and from bot to bot, and the same for the same match seed. A clearly better choice stays the choice.
/// </summary>
public readonly record struct AiTaste(uint Seed)
{
    /// <summary>0 to 1 for the choice numbered <paramref name="key"/>.</summary>
    public float Of(int key) => (Mix(Seed ^ ((uint)key * 0x9E3779B1u)) >> 8) * (1f / 16777216f);

    /// <summary>0 to 1 for the place <paramref name="p"/>, the same within a block of <paramref name="cell"/> uu.</summary>
    public float OfPlace(FVector p, float cell) =>
        Corner((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / 256f));

    /// <summary>0 to 1 at <paramref name="p"/>, smooth over about <paramref name="cell"/> uu; floors 256 uu apart differ.</summary>
    public float At(FVector p, float cell)
    {
        float x = p.X / cell, y = p.Y / cell;
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), iz = (int)MathF.Floor(p.Z / 256f);
        float fx = Smooth(x - ix), fy = Smooth(y - iy);
        float a = SvmMath.Lerp(Corner(ix, iy, iz), Corner(ix + 1, iy, iz), fx);
        float b = SvmMath.Lerp(Corner(ix, iy + 1, iz), Corner(ix + 1, iy + 1, iz), fx);
        return SvmMath.Lerp(a, b, fy);
    }

    /// <summary>
    /// The extra cost of a route's step of <paramref name="spacing"/> uu at <paramref name="floor"/>: nothing in the
    /// half of the map the bot likes, up to <paramref name="strength"/> times the step in what it likes least. A route
    /// is therefore at most 1 + strength times as long as the shortest.
    /// </summary>
    public float RouteCost(FVector floor, float spacing, float strength)
    {
        float v = (At(floor, 1500f) * 0.55f) + (At(floor + new FVector(431f, 977f, 0f), 600f) * 0.45f);
        return SvmMath.Clamp((v - 0.42f) * 5f, 0f, 1f) * strength * spacing;
    }

    private float Corner(int x, int y, int z) =>
        (Mix(Seed ^ ((uint)x * 0x8DA6B343u) ^ ((uint)y * 0xD8163841u) ^ ((uint)z * 0xCB1AB31Fu)) >> 8) * (1f / 16777216f);

    private static float Smooth(float t) => t * t * (3f - (2f * t));

    private static uint Mix(uint h)
    {
        h = (h ^ (h >> 16)) * 0x85EBCA6Bu;
        h = (h ^ (h >> 13)) * 0xC2B2AE35u;
        return h ^ (h >> 16);
    }
}
