using System;
using System.Collections.Generic;
using Godot;
using OpenScctGame.Hud.Magma;
using OpenScctGame.Options;

namespace OpenScctGame.Hud;

/// <summary>
/// Recolours the finished HUD frame (<see cref="HudPalette"/>). Changed items are copies, because their producers reuse
/// them. The original colour changes nothing.
/// </summary>
public sealed class HudTintFilter
{
    private readonly List<MagmaDrawItem> _out = new();
    private readonly MagmaItemPool _copies = new();
    private readonly Dictionary<string, bool> _kept = new(StringComparer.Ordinal);

    public IReadOnlyList<MagmaDrawItem> Apply(IReadOnlyList<MagmaDrawItem> items, string colour)
    {
        ArgumentNullException.ThrowIfNull(items);
        _copies.Clear();
        if (HudPalette.IsOriginal(colour)) return items;
        // The location has the team's colour. Keep the one a colour blindness profile chose.
        bool keepLocation = AccessibilityView.Current.Palette is not null;
        _out.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            MagmaDrawItem item = items[i];
            if (!_kept.TryGetValue(item.Path, out bool kept)) _kept[item.Path] = kept = HudPalette.HasMeaning(item.Path);
            if (!kept && !(keepLocation && item.Path.StartsWith("Location", StringComparison.Ordinal))) item = Tinted(item, colour);
            _out.Add(item);
        }

        return _out;
    }

    private MagmaDrawItem Tinted(MagmaDrawItem item, string colour)
    {
        MagmaDrawItem? copy = null;
        if (item.Kind == MagmaWidgetKind.Text)
        {
            Color mapped = Map(colour, item.Color);
            if (mapped != item.Color) (copy = _copies.Copy(item)).Color = mapped;
            return copy ?? item;
        }

        for (int i = 0; i < item.Colors.Length; i++)
        {
            Color mapped = Map(colour, item.Colors[i]);
            if (mapped != item.Colors[i]) (copy ??= _copies.Copy(item)).Colors[i] = mapped;
        }

        return copy ?? item;
    }

    private static Color Map(string colour, Color c)
    {
        (float r, float g, float b) = HudPalette.Map(colour, c.R, c.G, c.B);
        return new Color(r, g, b, c.A);
    }
}
