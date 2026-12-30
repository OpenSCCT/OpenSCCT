using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace OpenScctGame.Render.Characters;

/// <summary>
/// OpenSCCT's own: other balaclavas painted over the retail merc face (SPersoTextures.DEF_01_A_Face, whose balaclava has
/// a hole for each eye and one for the mouth). The picture is made in memory from the player's own content: the holes
/// are filled from the cloth round them, the skin of the eyes is carried on across the nose, and a knit, a hem and its
/// shadow are drawn on top. Everything outside the face stays as it is. Godot-free.
/// </summary>
public static class BalaclavaPaint
{
    /// <summary>One opening from temple to temple.</summary>
    public const string Full = "full";

    /// <summary>The two holes for the eyes, with the mouth covered.</summary>
    public const string Closed = "closed";

    /// <summary>The least width of the painted picture: the retail one has 128 texels, too few for a knit.</summary>
    public const int LeastSize = 512;

    // Where things lie on the retail face texture, in UVs: the centre and the half axes.
    private static readonly Oval s_left = new(0.500f, 0.528f, 0.112f, 0.093f), s_right = new(0.786f, 0.528f, 0.112f, 0.093f);
    private static readonly Oval s_mouth = new(0.657f, 0.798f, 0.105f, 0.075f);

    // The part of the texture that lies on the face. The goggles, the strap and the filters are round it.
    private const float FaceLeft = 0.365f, FaceRight = 0.925f, FaceTop = 0.375f, FaceBottom = 0.945f;

    // The eyes are clean skin this far out of their retail holes.
    private const float CleanSkin = 0.8f;

    private const float NoseU = 0.643f;

    /// <summary>
    /// The face <paramref name="rgba"/> (8-bit RGBA, <paramref name="size"/> square) with the balaclava
    /// <paramref name="cut"/>, and the width of the result.
    /// </summary>
    public static (byte[] Rgba, int Size) Paint(ReadOnlySpan<byte> rgba, int size, string cut) => Paint(rgba, size, cut, heat: false);

    /// <summary>
    /// The face's heat skin with the same balaclava: what the cloth covers takes the warmth of the cloth round it. The
    /// openings keep the warmth of the skin. The retail picture shows its three holes, whatever is worn over them.
    /// </summary>
    public static (byte[] Rgba, int Size) PaintHeat(ReadOnlySpan<byte> rgba, int size, string cut) => Paint(rgba, size, cut, heat: true);

    private static (byte[] Rgba, int Size) Paint(ReadOnlySpan<byte> rgba, int size, string cut, bool heat)
    {
        if (size < 32 || rgba.Length != size * size * 4) throw new ArgumentException("The face is not a square RGBA picture.", nameof(rgba));
        var source = new Texels(size);
        for (int i = 0; i < source.Rgb.Length; i++) source.Rgb[i] = rgba[(i / 3 * 4) + (i % 3)] / 255f;

        Texels cloth = Fill(source, (u, v) => s_left.At(u, v) < 1.02f || s_right.At(u, v) < 1.02f || s_mouth.At(u, v) < 1.02f, static (_, _) => true);
        // Only the skin inside the eye holes is known, so the rest of the band is filled from it alone.
        static bool Eyes(float u, float v) => s_left.At(u, v) < CleanSkin || s_right.At(u, v) < CleanSkin;
        Texels skin = Fill(source, (u, v) => u is > FaceLeft and < FaceRight && v is > 0.38f and < 0.68f && !Eyes(u, v), Eyes);

        int scale = Math.Max(1, (LeastSize + size - 1) / size), wide = size * scale;
        var result = new byte[wide * wide * 4];
        byte[] own = rgba.ToArray();
        // Every row is on its own. In a round the first merc who wears it waits for this.
        Parallel.For(0, wide, y =>
        {
            for (int x = 0; x < wide; x++)
            {
                float u = (x + 0.5f) / wide, v = (y + 0.5f) / wide;
                int at = ((y * wide) + x) * 4;
                Rgb colour = source.Sample(u, v);
                float face = Step(0f, 0.02f, Math.Min(Math.Min(u - FaceLeft, FaceRight - u), Math.Min(v - FaceTop, FaceBottom - v)));
                if (face > 0f)
                {
                    Rgb covered = cloth.Sample(u, v), open = skin.Sample(u, v);
                    colour = Rgb.Mix(colour, heat ? Rgb.Mix(open, covered, Covered(u, v, cut)) : Face(covered, open, u, v, wide, cut), face);
                }

                result[at] = Byte(colour.R);
                result[at + 1] = Byte(colour.G);
                result[at + 2] = Byte(colour.B);
                result[at + 3] = own[((((y / scale) * size) + (x / scale)) * 4) + 3];
            }
        });

        return (result, wide);
    }

    private static Rgb Face(Rgb cloth, Rgb skin, float u, float v, int wide, string cut)
    {
        // How far a point lies outside the opening, in UVs, and whether the edge there is the upper one.
        float outside = Outside(u, v, cut);
        float upper = Step(0.02f, -0.02f, v - 0.528f);

        // The knit: ribs that follow the face from brow to chin, each a row of stitches.
        float bend = (u - NoseU) * (1f + (0.35f * Math.Abs(v - 0.62f)));
        float rib = MathF.Cos(bend * MathF.Tau * 118f), stitch = MathF.Cos(((v * 150f) + (0.25f * rib)) * MathF.Tau);
        float knit = 1f + (0.15f * rib) + (0.05f * stitch * (0.5f + (0.5f * rib))) + (0.10f * (Noise(u * wide * 0.5f, v * wide * 0.5f) - 0.5f));

        // The cloth is drawn over the face: a soft fold from each side of the nose to the jaw, and one under the lip.
        float folds = Fold(u, v, side: -1f) + Fold(u, v, side: 1f) - (0.10f * Bell((v - 0.872f) / 0.014f) * Bell((u - 0.65f) / 0.09f));
        float light = 1f + folds;

        // The hem: a rolled edge with a seam behind it.
        const float hem = 0.017f;
        float roll = Step(0f, 0.004f, outside) * Step(hem, hem * 0.45f, outside);
        light *= 1f + (0.55f * roll) - (0.35f * Bell((outside - hem) / 0.0035f));
        Rgb fabric = (cloth + new Rgb(0.012f, 0.012f, 0.014f)) * (light * knit);

        // The cloth stands off the skin and keeps the light from it, most of all under the brow.
        float depth = -outside;
        float shade = 1f - ((0.30f + (0.35f * upper)) * MathF.Exp(-Math.Max(depth, 0f) / 0.012f));
        return Rgb.Mix(skin * shade, fabric, Covered(u, v, cut));
    }

    /// <summary>How far a point lies outside the openings of the cut, in UVs (negative inside one).</summary>
    private static float Outside(float u, float v, string cut) => cut == Closed ? Math.Min(Hole(s_left, u, v), Hole(s_right, u, v)) : Slot(u, v);

    /// <summary>1 where the cloth covers the face, 0 in an opening, soft across the edge.</summary>
    private static float Covered(float u, float v, string cut) => Step(-0.0025f, 0.0025f, Outside(u, v, cut));

    private static float Fold(float u, float v, float side)
    {
        float along = (v - 0.70f) / 0.19f;
        if (along is < 0f or > 1f) return 0f;
        float at = NoseU + (side * (0.085f + (0.075f * along)));
        float across = (u - at) * side;
        float strength = MathF.Sin(along * MathF.PI);
        return strength * ((0.16f * Bell((across - 0.012f) / 0.014f)) - (0.18f * Bell(across / 0.010f)));
    }

    /// <summary>The distance to an eye hole's edge, a little inside the retail one so that no retail edge shows.</summary>
    private static float Hole(Oval eye, float u, float v) => (eye.At(u, v) - 0.90f) * eye.High;

    /// <summary>The distance to the edge of the one opening: straight over the eyes, its lower edge higher on the nose.</summary>
    private static float Slot(float u, float v)
    {
        float lower = 0.602f - (0.020f * Bell((u - NoseU) / 0.055f)), upper = 0.450f + (0.010f * Bell((u - NoseU) / 0.10f));
        float middle = (lower + upper) * 0.5f, high = (lower - upper) * 0.5f, across = 0.243f;
        float dx = Math.Abs(u - NoseU) - (across - (high * 0.9f)), dy = Math.Abs(v - middle);
        // A rounded slot: its ends are nearly half circles.
        if (dx <= 0f) return dy - high;
        return MathF.Sqrt((dx * dx * 1.235f) + (dy * dy)) - high;
    }

    // ---- pictures ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// <paramref name="source"/> with the texels of <paramref name="hole"/> spread in from those round it that are
    /// <paramref name="known"/>, as smoothly as they allow.
    /// </summary>
    private static Texels Fill(Texels source, Func<float, float, bool> hole, Func<float, float, bool> known)
    {
        int size = source.Size;
        var result = new Texels(size);
        source.Rgb.CopyTo(result.Rgb, 0);
        // 0 a texel to leave, 1 one to find, 2 one that is no guide.
        var kind = new byte[size * size];
        var find = new List<int>();
        for (int i = 0; i < kind.Length; i++)
        {
            float u = ((i % size) + 0.5f) / size, v = ((i / size) + 0.5f) / size;
            kind[i] = hole(u, v) ? (byte)1 : known(u, v) ? (byte)0 : (byte)2;
            if (kind[i] == 1) find.Add(i);
        }

        // Sweeps back and forth over the hole. It starts black and settles within them.
        foreach (int i in find) result.Rgb.AsSpan(i * 3, 3).Clear();
        for (int pass = 0; pass < 260; pass++)
        {
            for (int n = 0; n < find.Count; n++)
            {
                int i = find[(pass & 1) == 0 ? n : find.Count - 1 - n], x = i % size, y = i / size;
                float r = 0f, g = 0f, b = 0f;
                int count = 0;
                if (x > 0) Take(i - 1);
                if (x < size - 1) Take(i + 1);
                if (y > 0) Take(i - size);
                if (y < size - 1) Take(i + size);
                if (count == 0) continue;
                result.Rgb[i * 3] = r / count;
                result.Rgb[(i * 3) + 1] = g / count;
                result.Rgb[(i * 3) + 2] = b / count;

                void Take(int from)
                {
                    if (kind[from] == 2) return;
                    r += result.Rgb[from * 3];
                    g += result.Rgb[(from * 3) + 1];
                    b += result.Rgb[(from * 3) + 2];
                    count++;
                }
            }
        }

        return result;
    }

    private sealed class Texels(int size)
    {
        public int Size { get; } = size;

        public float[] Rgb { get; } = new float[size * size * 3];

        /// <summary>The colour at a UV, smooth between the texels (a Catmull-Rom curve through them).</summary>
        public Rgb Sample(float u, float v)
        {
            float x = (u * Size) - 0.5f, y = (v * Size) - 0.5f;
            int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
            Span<float> across = stackalloc float[4], down = stackalloc float[4];
            Weights(x - x0, across);
            Weights(y - y0, down);
            var sum = default(Rgb);
            for (int j = 0; j < 4; j++)
            {
                for (int i = 0; i < 4; i++)
                {
                    int at = ((Math.Clamp(y0 + j - 1, 0, Size - 1) * Size) + Math.Clamp(x0 + i - 1, 0, Size - 1)) * 3;
                    sum += new Rgb(Rgb[at], Rgb[at + 1], Rgb[at + 2]) * (across[i] * down[j]);
                }
            }

            return sum;
        }

        private static void Weights(float t, Span<float> w)
        {
            float t2 = t * t, t3 = t2 * t;
            w[0] = 0.5f * (-t3 + (2f * t2) - t);
            w[1] = 0.5f * ((3f * t3) - (5f * t2) + 2f);
            w[2] = 0.5f * ((-3f * t3) + (4f * t2) + t);
            w[3] = 0.5f * (t3 - t2);
        }
    }

    private readonly record struct Oval(float U, float V, float Wide, float High)
    {
        /// <summary>0 in the middle, 1 on the edge.</summary>
        public float At(float u, float v)
        {
            float x = (u - U) / Wide, y = (v - V) / High;
            return MathF.Sqrt((x * x) + (y * y));
        }
    }

    private readonly record struct Rgb(float R, float G, float B)
    {
        public static Rgb operator +(Rgb a, Rgb b) => new(a.R + b.R, a.G + b.G, a.B + b.B);

        public static Rgb operator *(Rgb a, float k) => new(a.R * k, a.G * k, a.B * k);

        public static Rgb Mix(Rgb a, Rgb b, float t) => (a * (1f - t)) + (b * t);
    }

    private static byte Byte(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);

    private static float Bell(float x) => MathF.Exp(-x * x);

    private static float Step(float from, float to, float x)
    {
        float t = Math.Clamp((x - from) / (to - from), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    /// <summary>A soft grain, 0 to 1.</summary>
    private static float Noise(float x, float y)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float tx = x - x0, ty = y - y0;
        return Lerp(Lerp(Hash(x0, y0), Hash(x0 + 1, y0), tx), Lerp(Hash(x0, y0 + 1), Hash(x0 + 1, y0 + 1), tx), ty);

        static float Lerp(float a, float b, float t) => a + ((b - a) * t);

        static float Hash(int x, int y)
        {
            uint h = unchecked(((uint)x * 374761393u) + ((uint)y * 668265263u));
            h = unchecked((h ^ (h >> 13)) * 1274126177u);
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
        }
    }
}
