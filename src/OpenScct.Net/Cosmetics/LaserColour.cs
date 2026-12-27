using System;
using OpenScct.Core;

namespace OpenScct.Net.Cosmetics;

/// <summary>
/// Recolours the spy pistol's laser without making it harder to see: each texel gets the item's colour at the lowest
/// level that looks as bright as the retail red texel and gives as much light, on a black wall and on a lit one. Equal
/// light alone is not enough, because a saturated red looks brighter than a green or a white of the same luminance: such
/// a green dot was plainly dimmer than the red one. <see cref="Brightness"/> adds that effect to CIE lightness (Fairchild
/// and Pirrotta 1991, "Predicting the lightness of chromatic object colors using CIELAB").
/// </summary>
public static class LaserColour
{
    /// <summary>The power from a stored texel to light on screen for a texture added as display values (the beam).</summary>
    public const float DisplayPower = 2.2f;

    /// <summary>The same for a texture the shader decodes from sRGB before adding it as display values (the dot).</summary>
    public const float DecodedPower = DisplayPower * 2.2f;

    /// <summary>The light a texel gives on screen (1 for white, Rec. 709 weights).</summary>
    public static float Luminance(float r, float g, float b, float power) =>
        (0.2126f * SvmMath.Pow(r, power)) + (0.7152f * SvmMath.Pow(g, power)) + (0.0722f * SvmMath.Pow(b, power));

    /// <summary>How bright a texel looks on screen: CIE L* (100 for white) with the part its colourfulness adds.</summary>
    public static float Brightness(float r, float g, float b, float power)
    {
        (r, g, b) = (SvmMath.Pow(r, power), SvmMath.Pow(g, power), SvmMath.Pow(b, power));
        float x = Response(((0.4124f * r) + (0.3576f * g) + (0.1805f * b)) / 0.9505f);
        float y = Response((0.2126f * r) + (0.7152f * g) + (0.0722f * b));
        float z = Response(((0.0193f * r) + (0.1192f * g) + (0.9505f * b)) / 1.089f);
        float light = (116f * y) - 16f, redGreen = 500f * (x - y), yellowBlue = 200f * (y - z);
        float chroma = MathF.Sqrt((redGreen * redGreen) + (yellowBlue * yellowBlue));
        if (chroma <= 0f) return light;
        // |sin((hue - 90) / 2)|, written with the hue's sine.
        float hue = MathF.Sqrt(Math.Max(0f, (1f - (yellowBlue / chroma)) * 0.5f));
        return light + ((2.5f - (0.025f * light)) * ((0.116f * hue) + 0.085f) * chroma);
    }

    private static float Response(float t) => t > 0.008856f ? SvmMath.Pow(t, 1f / 3f) : (7.787f * t) + (16f / 116f);

    /// <summary>
    /// A retail texel (0..1) in the colour <paramref name="rgb"/> (0xRRGGBB). The hot core of the dot is paler than its
    /// rim, and stays so. A colour that cannot be that bright turns paler until it is.
    /// </summary>
    public static (float R, float G, float B) Recolour(float r, float g, float b, uint rgb, float power)
    {
        float peak = Math.Max(r, Math.Max(g, b));
        if (peak <= 0f) return (0f, 0f, 0f);
        float wanted = Brightness(r, g, b, power), dark = Luminance(r, g, b, power);
        // The laser is added to the picture's display values, so what a lit wall gains follows those.
        float lit = Luminance(r, g, b, power / DisplayPower);
        bool Seen(float cr, float cg, float cb) => Brightness(cr, cg, cb, power) >= wanted
            && Luminance(cr, cg, cb, power) >= dark && Luminance(cr, cg, cb, power / DisplayPower) >= lit;
        for (float pale = Math.Min(r, Math.Min(g, b)) / peak; ; pale = Math.Min(1f, pale + 0.02f))
        {
            float Mix(int shift) => float.Lerp(((rgb >> shift) & 0xFF) / 255f, 1f, pale);
            (float tr, float tg, float tb) = (Mix(16), Mix(8), Mix(0));
            float most = 1f / Math.Max(tr, Math.Max(tg, tb));
            if (pale < 1f && !Seen(tr * most, tg * most, tb * most)) continue;
            float low = 0f, high = most;
            for (int i = 0; i < 16; i++)
            {
                float middle = (low + high) * 0.5f;
                if (Seen(tr * middle, tg * middle, tb * middle)) high = middle;
                else low = middle;
            }

            return (tr * high, tg * high, tb * high);
        }
    }
}
