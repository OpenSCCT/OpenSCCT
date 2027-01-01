using System;
using System.Runtime.Intrinsics;

namespace OpenScct.Launcher.UI.Film;

/// <summary>
/// Turns a decoded frame (10 bits, 4:2:0, BT.709, limited range) into BGRA. The two bits that a screen picture has no room
/// for become a fine fixed pattern, so dark walls fade without visible steps.
/// </summary>
internal static unsafe class FilmColour
{
    private const float Luma = 255f / 876f, Chroma = 255f / 896f / 8f;
    private const float RedV = 1.5748f * Chroma, GreenU = -0.187324f * Chroma, GreenV = -0.468124f * Chroma, BlueU = 1.8556f * Chroma;

    /// <summary>The order in which the 64 places of an 8 by 8 square round up.</summary>
    private static readonly Vector256<float>[] Even = Pattern(0), Odd = Pattern(1);

    public static void Draw(ushort* y, ushort* u, ushort* v, int lumaBytes, int chromaBytes, uint* target, int targetBytes, int width, int height)
    {
        int half = (width + 1) / 2, rows = (height + 1) / 2;
        for (int row = 0; row < height; row++)
        {
            // A colour row lies between two rows of brightness: three parts of the near one, one part of the next.
            int near = row / 2, far = Math.Clamp((row & 1) == 0 ? near - 1 : near + 1, 0, rows - 1);
            Row(At(y, lumaBytes, row), At(u, chromaBytes, near), At(u, chromaBytes, far), At(v, chromaBytes, near), At(v, chromaBytes, far),
                (uint*)((byte*)target + ((long)targetBytes * row)), width, half, Even[row & 7], Odd[row & 7]);
        }
    }

    private static ushort* At(ushort* plane, int bytes, int row) => (ushort*)((byte*)plane + ((long)bytes * row));

    private static void Row(ushort* y, ushort* u0, ushort* u1, ushort* v0, ushort* v1, uint* target, int width, int half, Vector256<float> even, Vector256<float> odd)
    {
        int c = 0;
        // Sixteen pixels at a time. The colour of the one after them is needed too.
        for (; c + 9 <= half && (c * 2) + 16 <= width; c += 8)
        {
            Vector256<int> u = Mix(u0 + c, u1 + c), v = Mix(v0 + c, v1 + c), pair = Vector256.Load((int*)(y + (c * 2)));
            Vector256<int> left = Pixels(pair & Vector256.Create(0xFFFF), u + u, v + v, even);
            Vector256<int> right = Pixels(pair >>> 16, u + Mix(u0 + c + 1, u1 + c + 1), v + Mix(v0 + c + 1, v1 + c + 1), odd);
            (Vector256<ulong> leftLow, Vector256<ulong> leftHigh) = Vector256.Widen(left.AsUInt32());
            (Vector256<ulong> rightLow, Vector256<ulong> rightHigh) = Vector256.Widen(right.AsUInt32());
            (leftLow | (rightLow << 32)).Store((ulong*)(target + (c * 2)));
            (leftHigh | (rightHigh << 32)).Store((ulong*)(target + (c * 2) + 8));
        }

        for (int x = c * 2; x < width; x++)
        {
            int a = x / 2, b = Math.Min(half - 1, a + (x & 1)), lane = (x / 2) & 7;
            int u = (u0[a] * 3) + u1[a] + (u0[b] * 3) + u1[b], v = (v0[a] * 3) + v1[a] + (v0[b] * 3) + v1[b];
            target[x] = (uint)Pixels(Vector256.Create((int)y[x]), Vector256.Create(u), Vector256.Create(v), ((x & 1) == 0 ? even : odd)).GetElement(lane);
        }
    }

    /// <summary>Eight colour values, four times as large.</summary>
    private static Vector256<int> Mix(ushort* near, ushort* far)
    {
        Vector128<ushort> n = Vector128.Load(near), f = Vector128.Load(far);
        return Vector256.WidenLower((n + n + n + f).ToVector256Unsafe()).AsInt32();
    }

    /// <param name="y">Brightness.</param>
    /// <param name="u">Blue difference, eight times as large.</param>
    /// <param name="v">Red difference, eight times as large.</param>
    /// <param name="pattern">How much is added before the fraction is cut off.</param>
    private static Vector256<int> Pixels(Vector256<int> y, Vector256<int> u, Vector256<int> v, Vector256<float> pattern)
    {
        Vector256<float> light = Vector256.MultiplyAddEstimate(Vector256.ConvertToSingle(y - Vector256.Create(64)), Vector256.Create(Luma), pattern);
        Vector256<float> fu = Vector256.ConvertToSingle(u - Vector256.Create(512 * 8)), fv = Vector256.ConvertToSingle(v - Vector256.Create(512 * 8));
        Vector256<int> red = Byte(Vector256.MultiplyAddEstimate(fv, Vector256.Create(RedV), light));
        Vector256<int> green = Byte(Vector256.MultiplyAddEstimate(fu, Vector256.Create(GreenU), Vector256.MultiplyAddEstimate(fv, Vector256.Create(GreenV), light)));
        Vector256<int> blue = Byte(Vector256.MultiplyAddEstimate(fu, Vector256.Create(BlueU), light));
        return blue | (green << 8) | (red << 16) | Vector256.Create(unchecked((int)0xFF000000));
    }

    private static Vector256<int> Byte(Vector256<float> value) =>
        Vector256.ConvertToInt32(Vector256.Min(Vector256.Max(value, Vector256<float>.Zero), Vector256.Create(255f)));

    /// <summary>For each of the 8 rows, the values of the even or of the odd columns, twice over.</summary>
    private static Vector256<float>[] Pattern(int first)
    {
        var rows = new Vector256<float>[8];
        Span<float> lanes = stackalloc float[8];
        for (int y = 0; y < 8; y++)
        {
            for (int lane = 0; lane < 8; lane++)
            {
                int x = ((lane * 2) + first) & 7, order = 0;
                // Bayer's order: the bits of x ^ y and of y, in turn and backwards.
                for (int bit = 0; bit < 3; bit++) order = (order << 2) | ((((x ^ y) >> bit) & 1) << 1) | ((y >> bit) & 1);
                lanes[lane] = (order + 0.5f) / 64f;
            }

            rows[y] = Vector256.Create<float>(lanes);
        }

        return rows;
    }
}
