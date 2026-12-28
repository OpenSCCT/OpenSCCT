using System;
using Godot;
using OpenScctGame.Hud;

namespace OpenScctGame.Options;

/// <summary>
/// The accessibility settings in force, for the code that draws and plays. <see cref="SettingsStore"/> sets them
/// whenever the current settings change; until then everything is as the original shows it.
/// </summary>
public static class AccessibilityView
{
    public static AccessibilitySettings Current { get; private set; } = new();

    /// <summary>Raised after <see cref="Current"/> changed.</summary>
    public static event Action? Changed;

    /// <summary>The factor HUD, chat and activity text grow by.</summary>
    public static float TextScale => Current.TextSize / 100f;

    /// <summary>The team's colour in the HUD's own palette.</summary>
    public static Color Spy => SpyOr(HudK.SpyColour);

    public static Color Merc => MercOr(HudK.MercColour);

    /// <summary>The spies' chosen colour, or <paramref name="original"/> where a screen has its own shade.</summary>
    public static Color SpyOr(Color original) => Pick(original, Current.Palette?.Spy);

    public static Color MercOr(Color original) => Pick(original, Current.Palette?.Merc);

    public static Color TeammateOr(Color original) => Pick(original, Current.Palette?.Teammate);

    /// <summary>The share of the camera's shake and sway that is shown.</summary>
    public static float MotionScale => Current.ReduceMotion ? 0.15f : 1f;

    /// <summary>The colour of a team by its index (0 spies, 1 mercs).</summary>
    public static Color Team(int? team, Color other) => team switch { 0 => Spy, 1 => Merc, _ => other };

    /// <summary>What a flashbang fills the screen with, or null for the original white.</summary>
    public static Color? Flash => Current.ShownFlash switch
    {
        AccessibilitySettings.FlashBlack => Colors.Black,
        AccessibilitySettings.FlashGrey => s_darkGrey,
        _ => null,
    };

    private static readonly Color s_darkGrey = new("2E2E2E");

    public static void Apply(AccessibilitySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Current = settings;
        Changed?.Invoke();
    }

    private static Color Pick(Color original, string? chosen) =>
        chosen is null ? original : new Color(chosen) with { A = original.A };
}
