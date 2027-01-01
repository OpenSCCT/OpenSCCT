using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenScctGame.Options;

/// <summary>The picture and window sizes the Display page offers. No Godot types so they can be tested.</summary>
public static class ScreenSizes
{
    /// <summary>Below 800 x 600 the options page and its Back button run off the screen.</summary>
    public const int MinWidth = 800;
    public const int MinHeight = 600;

    /// <summary>Common sizes by shape: 4:3, 5:4, 16:10, 16:9, 21:9 and 32:9.</summary>
    private static readonly (int Width, int Height)[] Common =
    [
        (800, 600), (1024, 768), (1152, 864), (1280, 960), (1400, 1050), (1440, 1080), (1600, 1200), (1920, 1440), (2048, 1536), (2880, 2160),
        (1280, 1024), (1800, 1440), (2560, 2048),
        (1280, 800), (1440, 900), (1680, 1050), (1920, 1200), (2560, 1600), (3840, 2400),
        (1280, 720), (1366, 768), (1600, 900), (1920, 1080), (2560, 1440), (3200, 1800), (3840, 2160), (5120, 2880),
        (1680, 720), (2560, 1080), (3440, 1440), (3840, 1600), (5120, 2160),
        (2560, 720), (3840, 1080), (5120, 1440), (7680, 2160),
    ];

    private static readonly (string Name, float Aspect)[] Shapes =
    [
        ("5:4", 5f / 4f), ("4:3", 4f / 3f), ("16:10", 16f / 10f), ("16:9", 16f / 9f), ("21:9", 64f / 27f), ("21:9", 43f / 18f), ("21:9", 2.4f), ("32:9", 32f / 9f),
    ];

    /// <summary>The monitor's modes, the common sizes that fit and the current one, smallest first.</summary>
    public static IReadOnlyList<(int Width, int Height)> Offer(int screenWidth, int screenHeight,
        IEnumerable<(int Width, int Height)> monitorModes, (int Width, int Height)? current)
    {
        ArgumentNullException.ThrowIfNull(monitorModes);
        var sizes = new HashSet<(int Width, int Height)>(monitorModes.Concat(Common)
            .Where(s => Allowed(s.Width, s.Height, screenWidth, screenHeight)));
        if (current is { } own) sizes.Add(own);
        return sizes.OrderBy(s => s.Width).ThenBy(s => s.Height).ToArray();
    }

    /// <summary>Whether a size is at least 800 x 600 and fits the screen.</summary>
    public static bool Allowed(int width, int height, int screenWidth, int screenHeight) =>
        width >= MinWidth && height >= MinHeight && width <= screenWidth && height <= screenHeight;

    /// <summary>Shrinks <paramref name="size"/> to fit the screen but not below 800 x 600.</summary>
    public static (int Width, int Height) FitWithin((int Width, int Height) size, int screenWidth, int screenHeight)
    {
        if (screenWidth <= 0 || screenHeight <= 0) return size;
        double scale = Math.Min(1.0, Math.Min((double)screenWidth / size.Width, (double)screenHeight / size.Height));
        return scale >= 1.0 ? size
            : (Math.Max(MinWidth, (int)Math.Round(size.Width * scale)), Math.Max(MinHeight, (int)Math.Round(size.Height * scale)));
    }

    /// <summary>"1280 x 1024 (5:4)", without the shape when it is not a usual one.</summary>
    public static string Label(int width, int height)
    {
        float aspect = (float)width / height;
        string shape = Shapes.Where(s => MathF.Abs(s.Aspect - aspect) < 0.02f).OrderBy(s => MathF.Abs(s.Aspect - aspect))
            .Select(s => s.Name).FirstOrDefault() ?? "";
        string size = string.Create(CultureInfo.InvariantCulture, $"{width} x {height}");
        return shape.Length == 0 ? size : size + " (" + shape + ")";
    }

    /// <summary>The size the picture is drawn at, or null for the window's own.</summary>
    /// <param name="capWide">Limits a round to 16:9, as in Reloaded (<see cref="Hud.HudLayout"/>).</param>
    /// <param name="aspect">The chosen shape, or 0 for the size's own.</param>
    public static (int Width, int Height)? PictureFor(int windowWidth, int windowHeight, (int Width, int Height)? chosen, bool capWide, float aspect = 0f)
    {
        (int w, int h) = chosen ?? (windowWidth, windowHeight);
        if (w <= 0 || h <= 0) return null;
        bool capped = capWide && w > h * Hud.HudLayout.WidestAspect + 1f;
        if (capped) w = (int)MathF.Round(Hud.HudLayout.LayoutWidth(w, h));
        bool shaped = false;
        if (aspect > 0f && (w, h) != Shape(w, h, aspect))
        {
            (w, h) = Shape(w, h, aspect);
            shaped = true;
        }

        return capped || shaped || chosen is not null ? (w, h) : null;
    }

    /// <summary>Width over height of a shape's name ("16:10"), or 0 for "Auto".</summary>
    public static float AspectOf(string? name) =>
        Shapes.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.Ordinal)).Aspect;

    /// <summary>The largest picture of a shape that fits, with some tolerance: 21:9 screens vary.</summary>
    private static (int Width, int Height) Shape(int width, int height, float aspect)
    {
        if (MathF.Abs(((float)width / height / aspect) - 1f) < 0.02f) return (width, height);
        double w = Math.Min(width, height * (double)aspect), h = w / aspect;
        double grow = Math.Max(1.0, Math.Max(MinWidth / w, MinHeight / h));
        return ((int)Math.Round(w * grow), (int)Math.Round(h * grow));
    }
}
