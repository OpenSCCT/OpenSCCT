using System;

namespace OpenScctGame.Hud;

/// <summary>
/// The overall colour of the in-game HUD (the <c>hud_colour</c> setting, docs/HUD.md "HUD colour"). The original draws
/// its own lines and texts in one green for spies and one orange for mercs. A choice moves those two hues to another
/// colour and keeps each item's brightness and strength. Everything with a meaning of its own keeps its colour.
/// </summary>
public static class HudPalette
{
    /// <summary>The original's look: green for spies, orange for mercs.</summary>
    public const string ChaosTheory = "ChaosTheory";
    public const string PandoraTomorrow = "PandoraTomorrow";
    public const string MercOrange = "MercOrange";
    public const string DoubleAgent = "DoubleAgent";

    public static readonly string[] All = [ChaosTheory, PandoraTomorrow, MercOrange, DoubleAgent];

    public static string Label(string colour) => colour switch
    {
        PandoraTomorrow => "Pandora Tomorrow green",
        MercOrange => "Mercenary orange",
        DoubleAgent => "Double Agent blue",
        _ => "Chaos Theory green (normal)",
    };

    // How much white the page colours lack: (200,247,184) and (255,182,68) in Hud.mgm.
    private const float SpyStrength = 0.255f;
    private const float MercStrength = 0.733f;

    /// <summary>The colour at full brightness and full strength. Soft on purpose, as the originals are.</summary>
    private static (float R, float G, float B) Target(string colour) => colour switch
    {
        PandoraTomorrow => (0.54f, 1f, 0.56f),
        MercOrange => (1f, 182f / 255f, 68f / 255f),
        DoubleAgent => (0.60f, 0.83f, 1f),
        _ => (1f, 1f, 1f),
    };

    /// <summary>Whether a choice leaves the finished HUD as it is.</summary>
    public static bool IsOriginal(string colour) => colour is not (PandoraTomorrow or MercOrange or DoubleAgent);

    /// <summary>
    /// A draw item whose colour says something: team and enemy marks, alarms, objective states, warnings, chat, the
    /// activity feed, readouts and the player's own crosshair.
    /// </summary>
    public static bool HasMeaning(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        int slash = path.IndexOf('/');
        ReadOnlySpan<char> group = slash < 0 ? path : path.AsSpan(0, slash);
        return group switch
        {
            "ER" or "BinER" or "GPO" or "Alert" or "AlertMessage" or "Activity" or "Console" or "Fps" or "Net" or "Captions" or
                "TeammateNames" or "MotionTracking" or "ShockImmunity" or "Flash" => true,
            "Radar" => path.StartsWith("Radar/Icon", StringComparison.Ordinal) || path.StartsWith("Radar/Heart", StringComparison.Ordinal),
            "Extras" => path.StartsWith("Extras/Crosshair", StringComparison.Ordinal),
            _ => false,
        };
    }

    /// <summary>
    /// <paramref name="r"/>, <paramref name="g"/>, <paramref name="b"/> in the chosen colour. Only the HUD's own green and
    /// orange change. Whites, reds, yellows and blues come back as they were.
    /// </summary>
    public static (float R, float G, float B) Map(string colour, float r, float g, float b)
    {
        float most = MathF.Max(r, MathF.Max(g, b)), least = MathF.Min(r, MathF.Min(g, b));
        float span = most - least;
        if (IsOriginal(colour) || most <= 0f || span < most * 0.02f) return (r, g, b);
        float strength;
        if (g >= most)
        {
            // Green, a little to either side: the hue in sixths of the circle, from green.
            float hue = (b - r) / span;
            if (hue is < -0.5f or > 0.25f) return (r, g, b);
            strength = SpyStrength;
        }
        else if (r >= most)
        {
            float hue = (g - b) / span;
            if (hue is < 0.47f or > 0.67f || colour == MercOrange) return (r, g, b);
            strength = MercStrength;
        }
        else
        {
            return (r, g, b);
        }

        float share = MathF.Min(1f, span / most / strength);
        (float tr, float tg, float tb) = Target(colour);
        return (most * (1f + (tr - 1f) * share), most * (1f + (tg - 1f) * share), most * (1f + (tb - 1f) * share));
    }
}
