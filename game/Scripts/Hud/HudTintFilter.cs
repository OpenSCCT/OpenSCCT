using System;
using System.Collections.Generic;
using Godot;
using OpenScctGame.Hud.Magma;
using OpenScctGame.Options;

namespace OpenScctGame.Hud;

/// <summary>
/// Puts the finished HUD frame into the chosen colour (<see cref="HudPalette"/>). It is the only place that does, so no
/// widget knows about it. The producers reuse their items, so a changed item is a copy. With the original colour the
/// frame goes through untouched.
/// </summary>
public sealed class HudTintFilter
{
    private readonly List<MagmaDrawItem> _out = new();
    private readonly List<MagmaDrawItem> _pool = new();
    private readonly Dictionary<string, bool> _kept = new(StringComparer.Ordinal);
    private int _used;

    /// <summary>Items recoloured in the last frame, for checks.</summary>
    public int Changed => _used;

    public IReadOnlyList<MagmaDrawItem> Apply(IReadOnlyList<MagmaDrawItem> items, string colour)
    {
        ArgumentNullException.ThrowIfNull(items);
        _used = 0;
        if (HudPalette.IsOriginal(colour)) return items;
        // The location line has the player's team colour. A colour-blind profile's own choice stays.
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
            if (mapped != item.Color) (copy = Copy(item)).Color = mapped;
            return copy ?? item;
        }

        for (int i = 0; i < item.Colors.Length; i++)
        {
            Color mapped = Map(colour, item.Colors[i]);
            if (mapped != item.Colors[i]) (copy ??= Copy(item)).Colors[i] = mapped;
        }

        return copy ?? item;
    }

    private static Color Map(string colour, Color c)
    {
        (float r, float g, float b) = HudPalette.Map(colour, c.R, c.G, c.B);
        return new Color(r, g, b, c.A);
    }

    private MagmaDrawItem Copy(MagmaDrawItem source)
    {
        if (_used == _pool.Count) _pool.Add(new MagmaDrawItem());
        MagmaDrawItem copy = _pool[_used++];
        copy.CopyFrom(source);
        return copy;
    }
}
