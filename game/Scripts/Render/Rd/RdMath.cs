using System;
using Godot;

namespace OpenScctGame.Render.Rd;

/// <summary>Small sums the renderer's passes share.</summary>
internal static class RdMath
{
    /// <summary>Writes a matrix column by column, as GLSL reads a std140 mat4.</summary>
    public static void Write(in Projection m, Span<float> to)
    {
        ReadOnlySpan<Vector4> columns = [m.X, m.Y, m.Z, m.W];
        for (int c = 0; c < 4; c++)
        {
            to[(c * 4) + 0] = columns[c].X;
            to[(c * 4) + 1] = columns[c].Y;
            to[(c * 4) + 2] = columns[c].Z;
            to[(c * 4) + 3] = columns[c].W;
        }
    }

    /// <summary>The next random number of the film grain, 0 to 1. Seeded, so renders repeat.</summary>
    public static float NextGrain(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state >> 8) / 16777216f;
    }

    /// <summary>The squared distance from a point to a box, 0 inside it.</summary>
    public static float DistanceSquared(in Aabb box, Vector3 p)
    {
        Vector3 end = box.End;
        float dx = p.X < box.Position.X ? box.Position.X - p.X : p.X > end.X ? p.X - end.X : 0f;
        float dy = p.Y < box.Position.Y ? box.Position.Y - p.Y : p.Y > end.Y ? p.Y - end.Y : 0f;
        float dz = p.Z < box.Position.Z ? box.Position.Z - p.Z : p.Z > end.Z ? p.Z - end.Z : 0f;
        return (dx * dx) + (dy * dy) + (dz * dz);
    }
}
