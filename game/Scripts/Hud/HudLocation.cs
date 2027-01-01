using System;
using Godot;
using OpenScct.Core.Engine;
using OpenScct.Provenance;
using OpenScctGame.Hud.Magma;

namespace OpenScctGame.Hud;

/// <summary>
/// The name of the place the viewed pawn is in, above the radar (rl:qol.location, enh:ui.location). Picked like
/// PlayerReplicationInfo.GetLocationName: the touched volume with the highest priority, else the zone. Works on this
/// machine without the server.
/// </summary>
public sealed class HudLocation
{
    /// <summary>Volume's default LocationName, which names no place.</summary>
    [Provenance(ProvenanceKind.Decoded, "Engine.Volume defaults LocationName=\"unspecified\"; GetLocationName skips it")]
    public const string Unspecified = "unspecified";

    public MagmaDrawList DrawList { get; } = new();

    /// <summary>The last drawn name, or "".</summary>
    public string Shown { get; private set; } = "";

    /// <summary>The name of <paramref name="pawn"/>'s place, or "" when the map has none.</summary>
    [Provenance(ProvenanceKind.Estimated, "Volume.Encompasses is native and not ported; a touching volume counts, as UpdatePlayerLocation's port does")]
    public static string NameAt(Pawn? pawn)
    {
        if (pawn is null)
        {
            return "";
        }

        Volume? best = null;
        foreach (Actor a in pawn.Touching)
        {
            if (a is Volume v && Named(v.LocationName) && (best is null || v.LocationPriority > best.LocationPriority))
            {
                best = v;
            }
        }

        if (best is not null)
        {
            return best.LocationName;
        }

        return pawn.Region.Zone is { } zone && Named(zone.LocationName) ? zone.LocationName : "";
    }

    private string? _map, _raw;
    private string _readable = "";

    /// <summary>The readable name (<see cref="LocationNames"/>), cached until the map or name changes.</summary>
    public string Readable(string? map, string raw)
    {
        if (!string.Equals(raw, _raw, StringComparison.Ordinal) || !string.Equals(map, _map, StringComparison.Ordinal))
        {
            (_map, _raw) = (map, raw);
            _readable = raw.Length == 0 ? "" : LocationNames.Readable(map, raw);
        }

        return _readable;
    }

    private static bool Named(string? name) =>
        !string.IsNullOrWhiteSpace(name) && !string.Equals(name, Unspecified, StringComparison.OrdinalIgnoreCase);

    /// <summary>The spy page's radar (P_HudATT A_Radar first key), for pages without one.</summary>
    [Provenance(ProvenanceKind.Measured, "Hud.mgm P_HudATT: the Radar instance's first key is at (29, 82), read from the loaded page")]
    public static readonly Vector2 DefaultRadarOrigin = new(29f, 82f);

    /// <summary>Text height in page units, a fifth larger than the frame-rate readout.</summary>
    [Provenance(ProvenanceKind.Estimated, "Reloaded's location font size is not decoded: the frame-rate readout's size x 1.2")]
    public const float TextHeight = HudK.FpsTextHeight * 1.2f;

    /// <summary>Page units between the text and the radar.</summary>
    [Provenance(ProvenanceKind.Estimated, "Reloaded screenshot: the name sits just above the radar")]
    public const float Gap = 2f;

    /// <summary>Draws the name above the page's radar in its colour, or at the spy page's radar without one.</summary>
    [Provenance(ProvenanceKind.Estimated, "Reloaded screenshot: top left, above the radar, left-aligned over its left edge, in the HUD's text colour; font not decoded")]
    public void Draw(Vector2 screen, string name, bool shown, HudPage? page = null)
    {
        DrawList.Clear();
        Shown = shown ? name : "";
        if (Shown.Length == 0)
        {
            return;
        }

        Vector2 origin = DefaultRadarOrigin;
        if (page?.Area("Radar") is { } radar && page.Root.Area.Widgets[radar.WidgetIndex].Keys is { Count: > 0 } keys)
        {
            origin = radar.PositionOverride ?? keys[0].Pos;
        }

        // The dish is a circle of RadarRadius around RadarCentre.
        float left = origin.X + HudK.RadarCentre.X - HudK.RadarRadius;
        float right = origin.X + HudK.RadarCentre.X + HudK.RadarRadius;
        float top = origin.Y + HudK.RadarCentre.Y - HudK.RadarRadius - Gap - TextHeight;
        MagmaRenderer? renderer = page?.Renderer;
        MagmaAnchor anchor = renderer is { StretchAll: true } ? MagmaAnchor.Stretch
            : right <= MagmaRenderer.PageWidth / 2f ? MagmaAnchor.Left
            : left >= MagmaRenderer.PageWidth / 2f ? MagmaAnchor.Right
            : MagmaAnchor.Center;
        float s = screen.Y / MagmaRenderer.PageHeight;
        Vector2 at = renderer?.ToScreen(new Vector2(left, top), anchor) ?? new Vector2(left * s, top * s);
        float h = Mathf.Round(TextHeight * s);
        Color colour = page?.Side == HudSide.Merc ? Options.AccessibilityView.Merc : Options.AccessibilityView.Spy;
        // Use the text's real width. A box up to the screen edge cannot be moved right in the HUD editor.
        float width = page?.Assets.Font(HudAssets.DefaultFont)?.Measure(Shown, h, 1f, HudText.Tracking * h)
            ?? Shown.Length * h;
        DrawList.Items.Add(HudText.Item("Location", Shown, new Rect2(at.X, at.Y, Mathf.Max(1f, width), h), h, MagmaAlign.Left, colour));
    }
}
