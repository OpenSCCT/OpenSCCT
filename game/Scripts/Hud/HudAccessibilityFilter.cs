using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Provenance;
using OpenScctGame.Hud.Magma;
using OpenScctGame.Options;

namespace OpenScctGame.Hud;

/// <summary>
/// The Accessibility page's changes to the finished HUD frame (spec/additions/accessibility.md): larger text, solid
/// dark backings, and the colour of a flashbang's fill. The producers reuse their items, so a changed item is a copy.
/// </summary>
public sealed class HudAccessibilityFilter
{
    /// <summary>
    /// How much longer a dark fill stays dense than the white one. White hides the scene by washing it out; black at
    /// the same strength leaves its contrast alone, so it would show more. The end time is the same.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "chosen so that a dark fill never shows more of the scene than the white one")]
    public const float DarkFillPower = 3f;

    /// <summary>A group of widgets gets one backing up to this share of the screen; larger ones get one per text.</summary>
    private const float GroupShare = 0.09f;
    private const float BackingAlpha = 0.9f;
    private const float TextStep = 0.05f;

    /// <summary>Pixels. The bitmap font has no shapes left below this.</summary>
    private const float SmallestText = 7f;

    // The aim point, full-screen effects and graphics that must stay see-through.
    private static readonly string[] s_noBacking =
        ["Flash", "Sfx", "MotionTracking", "Activity", "TeammateNames", "Extras", "Captions"];

    private static readonly string[] s_ownTextSize = ["Activity", "Fps", "Net", "Captions"];

    private readonly List<MagmaDrawItem> _out = new();
    private readonly List<MagmaDrawItem> _pool = new();
    private readonly List<Rect2> _textBounds = new();
    private readonly List<MagmaDrawItem> _texts = new();
    private readonly Dictionary<MagmaDrawItem, float> _factors = new(ReferenceEqualityComparer.Instance);
    private int _used;

    /// <summary>Items copied for the last frame, for checks.</summary>
    public int Changed => _used;

    /// <summary>The strength of a dark fill where the white one has <paramref name="alpha"/>.</summary>
    public static float DarkFill(float alpha) => 1f - MathF.Pow(1f - Math.Clamp(alpha, 0f, 1f), DarkFillPower);

    public IReadOnlyList<MagmaDrawItem> Apply(IReadOnlyList<MagmaDrawItem> items, Vector2 screen, WhiteRegion? white, HudAssets? assets)
    {
        ArgumentNullException.ThrowIfNull(items);
        AccessibilitySettings settings = AccessibilityView.Current;
        Color? flash = AccessibilityView.Flash;
        float scale = AccessibilityView.TextScale;
        bool contrast = settings.HighContrastHud && white is not null;
        _used = 0;
        if (flash is null && scale == 1f && !contrast) return items;

        _out.Clear();
        _factors.Clear();
        if (scale != 1f) FitTexts(items, screen, scale, assets);
        int start = 0;
        while (start < items.Count)
        {
            ReadOnlySpan<char> group = Group(items[start]);
            int end = start + 1;
            while (end < items.Count && Group(items[end]).SequenceEqual(group)) end++;
            bool fill = group is "Flash" or "Sfx";
            bool backed = false, perText = false;
            if (contrast && !Listed(s_noBacking, group) && !group.Contains("Reticul", StringComparison.OrdinalIgnoreCase))
            {
                (Rect2 bounds, float alpha) = Bounds(items, start, end, screen, assets);
                backed = alpha > 0f && bounds.Size.X * bounds.Size.Y <= GroupShare * screen.X * screen.Y;
                perText = !backed;
                if (backed) Back(white!.Value, group, bounds, alpha, screen);
            }

            for (int i = start; i < end; i++)
            {
                MagmaDrawItem item = items[i];
                if (item.Kind == MagmaWidgetKind.Text)
                {
                    if (scale != 1f && _factors.TryGetValue(item, out float f) && f != 1f) item = Scaled(item, f, screen, assets);
                    if (perText && item.Text.Length > 0 && item.Color.A > 0f)
                        Back(white!.Value, group, TextBounds(item, assets), item.Color.A, screen);
                }
                else if (fill && flash is { } colour)
                {
                    item = Filled(item, colour);
                }
                else if (backed && item.Blend is MagmaBlend.Dodge or MagmaBlend.Dodge2X or MagmaBlend.Dodge4X)
                {
                    item = Solid(item);
                }

                _out.Add(item);
            }

            start = end;
        }

        return _out;
    }

    private static ReadOnlySpan<char> Group(MagmaDrawItem item)
    {
        int slash = item.Path.IndexOf('/');
        return slash < 0 ? item.Path : item.Path.AsSpan(0, slash);
    }

    private static bool Listed(string[] names, ReadOnlySpan<char> group)
    {
        foreach (string name in names)
            if (group.SequenceEqual(name)) return true;
        return false;
    }

    private MagmaDrawItem Copy(MagmaDrawItem source)
    {
        if (_used == _pool.Count) _pool.Add(new MagmaDrawItem());
        MagmaDrawItem copy = _pool[_used++];
        copy.CopyFrom(source);
        return copy;
    }

    // The fill is white: its vertex colours are the whole picture. Black and red washes keep theirs.
    private MagmaDrawItem Filled(MagmaDrawItem item, Color colour)
    {
        if (item.Colors.Length == 0 || item.Colors[0].Luminance < 0.8f) return item;
        MagmaDrawItem copy = Copy(item);
        for (int i = 0; i < copy.Colors.Length; i++) copy.Colors[i] = colour with { A = DarkFill(copy.Colors[i].A) };
        return copy;
    }

    // A dodge brightens what is behind it, which on a dark backing is nothing: draw its light itself.
    private MagmaDrawItem Solid(MagmaDrawItem item)
    {
        MagmaDrawItem copy = Copy(item);
        copy.Blend = MagmaBlend.Normal;
        for (int i = 0; i < copy.Colors.Length; i++)
        {
            Color c = copy.Colors[i];
            float most = Math.Max(c.R, Math.Max(c.G, c.B));
            copy.Colors[i] = most <= 0f ? new Color(0f, 0f, 0f, 0f) : new Color(c.R / most, c.G / most, c.B / most, Math.Min(1f, 2f * most));
        }

        return copy;
    }

    private void Back(WhiteRegion white, ReadOnlySpan<char> group, Rect2 bounds, float alpha, Vector2 screen)
    {
        float pad = MathF.Round(3f * screen.Y / HudLayout.PageHeight);
        Rect2 rect = bounds.Grow(pad).Intersection(new Rect2(Vector2.Zero, screen));
        if (rect.Size.X <= 0f || rect.Size.Y <= 0f) return;
        MagmaDrawItem quad = white.Quad("Backing", rect.Position, rect.Size, new Color(0f, 0f, 0f, BackingAlpha * alpha));
        _out.Add(quad);
    }

    private (Rect2 Bounds, float Alpha) Bounds(IReadOnlyList<MagmaDrawItem> items, int start, int end, Vector2 screen, HudAssets? assets)
    {
        Rect2 union = default;
        float alpha = 0f;
        for (int i = start; i < end; i++)
        {
            MagmaDrawItem item = items[i];
            float a;
            Rect2 rect;
            if (item.Kind == MagmaWidgetKind.Text)
            {
                if (item.Text.Length == 0) continue;
                a = item.Color.A;
                rect = ShownBounds(item, screen, assets);
            }
            else
            {
                a = 0f;
                bool dodge = item.Blend is MagmaBlend.Dodge or MagmaBlend.Dodge2X or MagmaBlend.Dodge4X;
                foreach (Color c in item.Colors) a = Math.Max(a, dodge ? Math.Min(1f, 2f * Math.Max(c.R, Math.Max(c.G, c.B))) : c.A);
                rect = HudActivityFeedDrawer.ItemBounds(item);
            }

            if (a <= 0f || rect.Size.X <= 0f || rect.Size.Y <= 0f) continue;
            // A vignette or frame around the picture is no panel.
            if (rect.Size.X * rect.Size.Y > 0.5f * screen.X * screen.Y) return (rect, 0f);
            union = alpha > 0f ? union.Merge(rect) : rect;
            alpha = Math.Max(alpha, a);
        }

        return (union, alpha);
    }

    /// <summary>The box of a text at the size it will be shown.</summary>
    private Rect2 ShownBounds(MagmaDrawItem item, Vector2 screen, HudAssets? assets)
    {
        if (!_factors.TryGetValue(item, out float f) || f <= 1f) return TextBounds(item, assets);
        Rect2 bounds = TextBounds(Scaled(item, f, screen, assets), assets);
        _used--; // The copy was only for measuring.
        return bounds;
    }

    /// <summary>The box a text item's glyphs take, all lines together.</summary>
    internal static Rect2 TextBounds(MagmaDrawItem item, HudAssets? assets)
    {
        float width = 0f, height = item.HeightPx * 1.2f;
        if (item.NativeFont is { } native)
        {
            int size = Math.Max(1, Mathf.RoundToInt(item.HeightPx));
            width = native.GetStringSize(item.Text, HorizontalAlignment.Left, -1f, size).X;
            height = native.GetHeight(size);
        }
        else if (assets?.Font(item.Font) is { } font)
        {
            if (item.Text.Contains('\n') || item.Rect.Size.Y > 2.2f * item.HeightPx)
            {
                List<(string Line, float Top)> lines = MagmaCanvas.Layout(font, item);
                foreach ((string line, _) in lines) width = Math.Max(width, font.Measure(line, item.HeightPx, item.XScale, item.TrackingPx));
                height = item.HeightPx * (MagmaCanvas.LinePitch * (lines.Count - 1) + 1.2f);
            }
            else
            {
                width = font.Measure(item.Text, item.HeightPx, item.XScale, item.TrackingPx);
            }
        }

        float x = item.Align switch
        {
            MagmaAlign.Center => item.Rect.Position.X + (item.Rect.Size.X - width) * 0.5f,
            MagmaAlign.Right => item.Rect.End.X - width,
            _ => item.Rect.Position.X,
        };
        return new Rect2(x, item.Rect.Position.Y, width, height);
    }

    private static Rect2 Grown(Rect2 r, MagmaAlign align, float f)
    {
        Vector2 size = r.Size * f;
        float x = align switch
        {
            MagmaAlign.Center => r.Position.X - (size.X - r.Size.X) * 0.5f,
            MagmaAlign.Right => r.End.X - size.X,
            _ => r.Position.X,
        };
        return new Rect2(x, r.Position.Y - (size.Y - r.Size.Y) * 0.5f, size);
    }

    /// <summary>Each text shrinks by the chosen factor, or grows by it as far as it can without running into another one.</summary>
    private void FitTexts(IReadOnlyList<MagmaDrawItem> items, Vector2 screen, float scale, HudAssets? assets)
    {
        _texts.Clear();
        _textBounds.Clear();
        foreach (MagmaDrawItem item in items)
        {
            if (item.Kind != MagmaWidgetKind.Text || item.Text.Length == 0 || item.Color.A <= 0f || Listed(s_ownTextSize, Group(item))) continue;
            _texts.Add(item);
            _textBounds.Add(TextBounds(item, assets));
        }

        for (int i = 0; i < _texts.Count; i++)
        {
            if (scale < 1f)
            {
                _factors[_texts[i]] = scale;
                continue;
            }

            float f = Math.Min(scale, screen.X / Math.Max(1f, _textBounds[i].Size.X));
            for (int j = 0; j < _texts.Count && f > 1f; j++)
            {
                if (i == j || _textBounds[i].Intersects(_textBounds[j])) continue;
                while (f > 1f && Grown(_textBounds[i], _texts[i].Align, f).Intersects(Grown(_textBounds[j], _texts[j].Align, f))) f -= TextStep;
            }

            _factors[_texts[i]] = Math.Max(1f, f);
        }
    }

    private MagmaDrawItem Scaled(MagmaDrawItem item, float factor, Vector2 screen, HudAssets? assets)
    {
        Rect2 old = TextBounds(item, assets);
        MagmaDrawItem copy = Copy(item);
        // Whole pixels keep the bitmap font crisp, and must not turn a fitting line into one that wraps.
        float height = Math.Max(MathF.Floor(item.HeightPx * factor), Math.Min(item.HeightPx, SmallestText));
        float f = height / item.HeightPx;
        Rect2 rect = Grown(item.Rect, item.Align, f);
        copy.HeightPx = height;
        copy.TrackingPx = item.TrackingPx * f;
        copy.ShadowOffsetPx = item.ShadowOffsetPx;
        Rect2 grown = Grown(old, item.Align, f);
        // The box grows about its own middle; the glyphs sit at its top, so centre them where they were.
        Vector2 at = new(rect.Position.X, grown.Position.Y);
        if (grown.End.X > screen.X) at.X -= grown.End.X - screen.X;
        else if (grown.Position.X < 0f) at.X -= grown.Position.X;
        if (grown.End.Y > screen.Y) at.Y -= grown.End.Y - screen.Y;
        else if (grown.Position.Y < 0f) at.Y -= grown.Position.Y;
        copy.Rect = new Rect2(at.Round(), rect.Size);
        return copy;
    }
}
