using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace OpenScctGame.Options;

/// <summary>
/// The Accessibility page's settings (spec/additions/accessibility.md). They change what this player sees and hears,
/// or how a held key works. None of them reaches the simulation or another player.
/// </summary>
public sealed class AccessibilitySettings
{
    public const string Original = "Original", Deuteranopia = "Deuteranopia", Protanopia = "Protanopia",
        Tritanopia = "Tritanopia", Custom = "Custom";
    public static readonly string[] TeamColourModes = [Original, Deuteranopia, Protanopia, Tritanopia, Custom];

    /// <summary>The one colour blindness preset up to 0.8.175. Its colours are now those of <see cref="Deuteranopia"/>.</summary>
    private const string BlueOrange = "BlueOrange";

    private static readonly TeamPalette s_deuteranopia = new("6EBEFF", "FFA032", "3C96FF");
    // Red looks dark without the red cones, so the mercenaries are yellow.
    private static readonly TeamPalette s_protanopia = new("5AAAFF", "FFD23C", "3C82FF");
    // Blue mixes with green and yellow with pink, so the sides differ in red.
    private static readonly TeamPalette s_tritanopia = new("46DCE6", "FF6E8C", "1EAFC8");

    public const string FlashWhite = "White", FlashGrey = "DarkGrey", FlashBlack = "Black";
    public static readonly string[] FlashColours = [FlashWhite, FlashGrey, FlashBlack];
    public const string CaptionsOff = "Off", CaptionsImportant = "Important", CaptionsAll = "All";
    public static readonly string[] CaptionModes = [CaptionsOff, CaptionsImportant, CaptionsAll];

    [JsonPropertyName("team_colours")]
    public string TeamColours { get; set; } = Original;

    /// <summary>The custom colours as RRGGBB.</summary>
    [JsonPropertyName("spy_colour")]
    public string SpyColour { get; set; } = "6EBEFF";

    [JsonPropertyName("merc_colour")]
    public string MercColour { get; set; } = "FFA032";

    /// <summary>A teammate marked by motion tracking and the laser's target name.</summary>
    [JsonPropertyName("teammate_colour")]
    public string TeammateColour { get; set; } = "3C96FF";

    /// <summary>The colours that replace the original ones, or null for the original look.</summary>
    [JsonIgnore]
    public TeamPalette? Palette => TeamColours switch
    {
        Deuteranopia => s_deuteranopia,
        Protanopia => s_protanopia,
        Tritanopia => s_tritanopia,
        Custom => new TeamPalette(SpyColour, MercColour, TeammateColour),
        _ => null,
    };

    [JsonPropertyName("high_contrast_hud")]
    public bool HighContrastHud { get; set; }

    /// <summary>The smallest and largest text size, in percent of the normal one.</summary>
    public const int MinTextSize = 50, MaxTextSize = 150;

    /// <summary>Percent. HUD, chat and activity text use it as it is, menus as far as they still fit the window.</summary>
    [JsonPropertyName("text_size")]
    public int TextSize { get; set; } = 100;

    /// <summary>The colour a flashbang fills the screen with. The time and strength never change.</summary>
    [JsonPropertyName("flashbang_colour")]
    public string FlashbangColour { get; set; } = FlashWhite;

    [JsonPropertyName("reduce_flashing")]
    public bool ReduceFlashing { get; set; }

    [JsonPropertyName("reduce_motion")]
    public bool ReduceMotion { get; set; }

    [JsonPropertyName("captions")]
    public string Captions { get; set; } = CaptionsOff;

    /// <summary>An arrow beside each caption toward its sound.</summary>
    [JsonPropertyName("caption_arrows")]
    public bool CaptionArrows { get; set; } = true;

    [JsonPropertyName("mono_audio")]
    public bool MonoAudio { get; set; }

    [JsonPropertyName("speak_chat")]
    public bool SpeakChat { get; set; }

    [JsonPropertyName("speak_chat_volume")]
    public int SpeakChatVolume { get; set; } = 70;

    /// <summary>Percent of the voice's usual speed.</summary>
    [JsonPropertyName("speak_chat_speed")]
    public int SpeakChatSpeed { get; set; } = 100;

    /// <summary>The held actions (<see cref="ToggleActions"/> ids) that a press switches on and the next press off.</summary>
    [JsonPropertyName("toggle_actions")]
    public List<string> Toggles { get; set; } = [];

    /// <summary>
    /// What a flashbang shows: the chosen colour. Reduced flashing turns the default white into dark grey.
    /// </summary>
    [JsonIgnore]
    public string ShownFlash => FlashbangColour == FlashWhite && ReduceFlashing ? FlashGrey : FlashbangColour;

    public bool Toggled(string id) => Toggles.Contains(id, StringComparer.Ordinal);

    public void SetToggle(string id, bool on)
    {
        Toggles.Remove(id);
        if (on) Toggles.Add(id);
    }

    public void Clamp()
    {
        if (BlueOrange.Equals(TeamColours, StringComparison.OrdinalIgnoreCase)) TeamColours = Deuteranopia;
        TeamColours = OneOf(TeamColourModes, TeamColours);
        FlashbangColour = OneOf(FlashColours, FlashbangColour);
        Captions = OneOf(CaptionModes, Captions);
        SpyColour = Hex(SpyColour, "6EBEFF");
        MercColour = Hex(MercColour, "FFA032");
        TeammateColour = Hex(TeammateColour, "3C96FF");
        TextSize = Math.Clamp(TextSize, MinTextSize, MaxTextSize);
        SpeakChatVolume = Math.Clamp(SpeakChatVolume, 0, 100);
        SpeakChatSpeed = Math.Clamp(SpeakChatSpeed, 50, 300);
        Toggles = ToggleActions.All.Select(a => a.Id).Where((Toggles ?? []).Contains).ToList();
    }

    private static string OneOf(string[] items, string? value) =>
        items.FirstOrDefault(i => i.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? items[0];

    private static string Hex(string? value, string fallback)
    {
        string text = (value ?? "").Trim().TrimStart('#').ToUpperInvariant();
        return text.Length == 6 && text.All(char.IsAsciiHexDigit) ? text : fallback;
    }
}

/// <summary>Team colours as RRGGBB.</summary>
public readonly record struct TeamPalette(string Spy, string Merc, string Teammate);

/// <summary>An action that is normally held, with the button or command it holds.</summary>
public sealed record ToggleAction(string Id, string Label, string Input, bool Spy = true, bool Merc = true);

public static class ToggleActions
{
    /// <summary>Walk, scope, first person and cloak have their own hold or toggle choice with the key bindings.</summary>
    public static readonly IReadOnlyList<ToggleAction> All =
    [
        new("forward", "Move forward", "BT_Up"),
        new("use", "Interact", "bUsing"),
        new("fire", "Primary fire", "bFire"),
        new("altfire", "Gadget / alternate action", "bAltFire"),
        new("breath", "Hold breath", "bHoldBreath", Spy: false),
        new("hackcomms", "Hack enemy communications", "bSpecialsChat"),
        new("zoomin", "Zoom in", "bZoomIn"),
        new("zoomout", "Zoom out", "bZoomOut"),
        new("voice", "Push to talk", "PushToTalk"),
        new("teamvoice", "Team push to talk", "TeamPushToTalk"),
        new("clutch", "Sensitivity modifiers", "Clutch"),
    ];

    public static ToggleAction? Of(string input)
    {
        foreach (ToggleAction a in All)
            if (a.Input.Equals(input, StringComparison.OrdinalIgnoreCase)) return a;
        return null;
    }
}

/// <summary>
/// The held actions that are switched on by a press. A second press switches one off, whatever key it comes from.
/// </summary>
public sealed class ToggleLatch
{
    private readonly HashSet<string> _on = new(StringComparer.OrdinalIgnoreCase);

    public bool Any => _on.Count > 0;

    public bool IsOn(string input) => _on.Contains(input);

    /// <summary>The state after a press.</summary>
    public bool Press(string input)
    {
        if (_on.Remove(input)) return false;
        _on.Add(input);
        return true;
    }

    /// <summary>True when it was on.</summary>
    public bool Release(string input) => _on.Remove(input);

    public void Clear() => _on.Clear();
}

/// <summary>A polled key that can be read as held or as a toggle.</summary>
public struct ToggledKey
{
    private bool _was;
    private bool _on;

    public bool Update(bool down, bool toggles)
    {
        if (down && !_was) _on = !_on;
        _was = down;
        if (!toggles) _on = false;
        return toggles ? _on : down;
    }
}
