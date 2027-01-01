using System;
using System.Collections.Generic;
using System.Globalization;
using OpenScct.Provenance;

namespace OpenScctGame.Options;

/// <summary>
/// The frame cap rules (docs/RENDERING.md, frame pacing). Reloaded caps each side at 30 to 240
/// (spec/native/reloaded-features-from-code.md rule 15). <see cref="Monitor"/> and <see cref="Unlimited"/> are ours. No
/// Godot types.
/// </summary>
public static class DisplayFrameCap
{
    /// <summary>The refresh rate of the screen the window is on.</summary>
    public const int Monitor = -1;

    public const int Unlimited = 0;

    /// <summary>Used when the screen reports no refresh rate.</summary>
    public const double FallbackHz = 60.0;

    [Provenance(ProvenanceKind.Decoded, "spec/native/reloaded-features-from-code.md constants: fps caps 30 to 240")]
    public const int Min = 30;

    public const int Max = 700;

    public const string MonitorLabel = "Match refresh rate";

    public const string UnlimitedLabel = "Unlimited";

    /// <summary>Slider notches at common frame caps and refresh rates.</summary>
    public static IReadOnlyList<int> Presets { get; } =
        [30, 50, 60, 75, 90, 100, 120, 144, 165, 180, 200, 240, 280, 320, 360, 480, 500, 540, Max];

    /// <summary>Puts a saved cap in range: <see cref="Monitor"/>, <see cref="Unlimited"/> or 30 to 700.</summary>
    public static int Clamp(int fps) => fps < 0 ? Monitor : fps == 0 ? Unlimited : Math.Clamp(fps, Min, Max);

    /// <summary>A refresh rate as whole frames (59.94 gives 60), or <see cref="FallbackHz"/> when unknown.</summary>
    public static int ScreenFps(double refreshHz) =>
        double.IsFinite(refreshHz) && refreshHz >= 1.0 ? (int)Math.Round(refreshHz, MidpointRounding.AwayFromZero) : (int)FallbackHz;

    /// <summary>The frame rate a cap asks for on a screen of <paramref name="refreshHz"/>. 0 is no cap.</summary>
    public static int Target(int cap, double refreshHz) => Clamp(cap) switch
    {
        Monitor => ScreenFps(refreshHz),
        int fps => fps,
    };

    /// <summary><c>Engine.max_fps</c> for a cap. 0 when vertical sync already holds the rate.</summary>
    public static int EngineMaxFps(int cap, double refreshHz, bool vsync)
    {
        int target = Target(cap, refreshHz);
        if (vsync && (target == Unlimited || target >= ScreenFps(refreshHz)))
        {
            return 0;
        }

        return target;
    }

    /// <summary>The frame rate the screen will show, including vertical sync. 0 is no limit.</summary>
    public static int ExpectedFps(int cap, double refreshHz, bool vsync)
    {
        int target = Target(cap, refreshHz);
        int screen = ScreenFps(refreshHz);
        return vsync ? (target == Unlimited ? screen : Math.Min(target, screen)) : target;
    }

    /// <summary>A cap's text in the options list. <paramref name="refreshHz"/> is shown after Monitor.</summary>
    public static string Label(int cap, double? refreshHz = null) => Clamp(cap) switch
    {
        Monitor when refreshHz is { } hz => string.Create(CultureInfo.InvariantCulture, $"{MonitorLabel} ({ScreenFps(hz)} Hz)"),
        Monitor => MonitorLabel,
        Unlimited => UnlimitedLabel,
        int fps => fps.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>The cap of an options text (reverses <see cref="Label"/>), or null.</summary>
    public static int? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string t = text.Trim();
        if (t.StartsWith(MonitorLabel, StringComparison.OrdinalIgnoreCase) || t.StartsWith("Monitor", StringComparison.OrdinalIgnoreCase))
        {
            return Monitor;
        }

        if (t.Equals(UnlimitedLabel, StringComparison.OrdinalIgnoreCase) || t.Equals("Off", StringComparison.OrdinalIgnoreCase))
        {
            return Unlimited;
        }

        return int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps) ? Clamp(fps) : null;
    }

    /// <summary>The options list: Monitor, Unlimited, the presets and <paramref name="current"/>.</summary>
    public static string[] Choices(int current, double? refreshHz = null)
    {
        var values = new SortedSet<int>(Presets);
        int c = Clamp(current);
        if (c > 0)
        {
            values.Add(c);
        }

        var list = new List<string> { Label(Monitor, refreshHz), Label(Unlimited) };
        foreach (int v in values)
        {
            list.Add(Label(v));
        }

        return list.ToArray();
    }
}
