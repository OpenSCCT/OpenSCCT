using System;
using System.Collections.Generic;
using Godot;
using OpenScctGame.Audio;
using OpenScctGame.Hud.Magma;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Hud;

/// <summary>
/// Sound captions above the bottom of the screen, on a dark backing, or where the HUD editor puts them. An arrow on the
/// left points to the sound, with up for straight ahead. A double mark on the right means above or below.
/// </summary>
public sealed class HudCaptions
{
    /// <summary>The captions' id in the HUD editor and the start of their items' paths.</summary>
    public const string Element = "Captions";

    private const float TextHeight = 11f, Bottom = 0.80f;

    private readonly record struct Row(string Text, float Alpha, SoundDirection? Direction);

    /// <summary>The HUD editor's sample.</summary>
    private static readonly Row[] s_sample =
    [
        new("Alarm", 1f, null), new("Glass breaks", 1f, new SoundDirection(0f, 0)),
        new("Footsteps", 1f, new SoundDirection(-1.9f, 0)), new("Gunfire", 1f, new SoundDirection(0.8f, 1)),
    ];

    private readonly List<Row> _rows = [];
    private int _widestAt;
    private float _widest;

    /// <summary>Clock for the lines' lifetimes; real time, as sounds play in real time.</summary>
    public Func<double> Clock { get; set; } = () => Time.GetTicksMsec() / 1000d;

    /// <summary>Where the player hears from now, or null for no arrows.</summary>
    public Func<Listener?>? Listener { get; set; }

    public CaptionFeed Feed { get; } = new();

    public void Heard(HeardSound sound)
    {
        if (CaptionFeed.For(sound.Call, sound.Leaf, sound.Own, AccessibilityView.Current.Captions) is { } caption)
            Feed.Add(caption, Clock(), sound.Place);
    }

    /// <summary>Draws the captions with the HUD editor's <paramref name="layout"/>, or in their own place without one.</summary>
    public void Draw(MagmaDrawList into, Vector2 screen, WhiteRegion white, HudElementSettings? layout = null)
    {
        ArgumentNullException.ThrowIfNull(into);
        if (AccessibilityView.Current.Captions == AccessibilitySettings.CaptionsOff) Feed.Clear();
        double now = Clock();
        Feed.Expire(now);
        if (Feed.Count == 0) return;
        Listener? listener = AccessibilityView.Current.CaptionArrows ? Listener?.Invoke() : null;
        _rows.Clear();
        for (int i = 0; i < Feed.Count; i++)
        {
            SoundDirection? direction = listener is { } from && Feed.Place(i, now) is { } place ? SoundDirection.Of(from, place.Location) : null;
            _rows.Add(new Row(Feed[i], Feed.Opacity(i, now), direction));
        }

        Draw(into, screen, white, _rows, layout);
    }

    /// <summary>Draws sample captions for the HUD editor, whether captions are on or not.</summary>
    public void DrawSample(MagmaDrawList into, Vector2 screen, WhiteRegion white, HudElementSettings? layout, bool arrows)
    {
        ArgumentNullException.ThrowIfNull(into);
        _rows.Clear();
        foreach (Row row in s_sample) _rows.Add(arrows ? row : row with { Direction = null });
        Draw(into, screen, white, _rows, layout);
    }

    /// <summary>
    /// The place of the captions before the HUD editor's changes: room for every line at its widest. It does not follow
    /// the lines shown, so that an edited place stays still.
    /// </summary>
    public Rect2 Bounds(Vector2 screen)
    {
        if (UiArt.BodyFont is not { } font) return default;
        Metrics m = Measure(font, screen);
        if (_widestAt != m.Size)
        {
            _widestAt = m.Size;
            _widest = 0f;
            foreach (string words in SoundCaptions.Words) _widest = Math.Max(_widest, Width(font, "[" + words + "]", m.Size));
        }

        var size = new Vector2(_widest + 2f * (m.Pad + m.Row), m.Row * CaptionFeed.Lines);
        return new Rect2(MathF.Round((screen.X - size.X) * 0.5f), MathF.Floor(screen.Y * Bottom) - size.Y, size);
    }

    private readonly record struct Metrics(float Height, int Size, float Row, float Pad);

    private static Metrics Measure(Font font, Vector2 screen)
    {
        float unit = screen.Y / MagmaRenderer.PageHeight;
        float height = MathF.Round(TextHeight * unit * AccessibilityView.TextScale);
        int size = Math.Max(1, (int)height);
        return new Metrics(height, size, MathF.Ceiling(font.GetHeight(size) + 4f * unit), MathF.Round(6f * unit));
    }

    private static float Width(Font font, string text, int size) =>
        MathF.Ceiling(font.GetStringSize(text, HorizontalAlignment.Left, -1f, size).X);

    private void Draw(MagmaDrawList into, Vector2 screen, WhiteRegion white, List<Row> rows, HudElementSettings? layout)
    {
        if (UiArt.BodyFont is not { } font) return;
        Metrics m = Measure(font, screen);
        float y = MathF.Floor(screen.Y * Bottom) - m.Row * rows.Count;
        foreach (Row row in rows)
        {
            string text = "[" + row.Text + "]";
            float width = Width(font, text, m.Size);
            // The words stay in the middle; the marks widen the backing on their own side.
            float x = MathF.Round((screen.X - width) * 0.5f);
            float left = x - m.Pad - (row.Direction?.Turn is null ? 0f : m.Row);
            float right = x + width + m.Pad + (row.Direction is { Level: not 0 } ? m.Row : 0f);
            Color ink = Colors.White with { A = row.Alpha };
            into.Items.Add(white.Quad(Element + "/Back", new Vector2(left, y), new Vector2(right - left, m.Row), new Color(0f, 0f, 0f, 0.85f * row.Alpha)));
            into.Items.Add(new MagmaDrawItem
            {
                Path = Element + "/Text", Kind = MagmaWidgetKind.Text, Text = text, NativeFont = font,
                Rect = new Rect2(x, y + (m.Row - font.GetHeight(m.Size)) * 0.5f, width, m.Height), HeightPx = m.Height, Align = MagmaAlign.Left,
                Color = ink,
            });
            if (row.Direction is { } direction)
            {
                if (direction.Turn is { } turn) Arrow(into, white, new Vector2(left + (m.Pad + m.Row) * 0.5f, y + m.Row * 0.5f), m.Row * 0.4f, turn, ink);
                if (direction.Level != 0) Mark(into, white, new Vector2(right - (m.Pad + m.Row) * 0.5f, y + m.Row * 0.5f), m.Row * 0.4f, direction.Level, ink);
            }

            y += m.Row;
        }

        if (layout is null) return;
        Rect2 from = Bounds(screen);
        HudEditorTransform.Apply(into.Items, Element, layout, from.Position, HudEditorTransform.Transform(from, layout, screen).Position);
    }

    /// <summary>A pointer with a notched back, turned clockwise from up.</summary>
    private static void Arrow(MagmaDrawList into, WhiteRegion white, Vector2 centre, float radius, float turn, Color ink)
    {
        Vector2 At(float x, float y) => centre + (new Vector2(x, y) * radius).Rotated(turn);
        Shape(into, white, "/Arrow", ink, At(0f, -1f), At(0.75f, 0.85f), At(0f, 0.4f));
        Shape(into, white, "/Arrow", ink, At(0f, -1f), At(0f, 0.4f), At(-0.75f, 0.85f));
    }

    /// <summary>Two chevrons, up for above and down for below.</summary>
    private static void Mark(MagmaDrawList into, WhiteRegion white, Vector2 centre, float radius, int level, Color ink)
    {
        Vector2 At(float x, float y) => centre + new Vector2(x, y * -level) * radius;
        foreach (float tip in new[] { 0.85f, 0.05f })
        {
            Shape(into, white, "/Level", ink, At(0f, tip), At(0.7f, tip - 0.6f), At(0.7f, tip - 0.95f), At(0f, tip - 0.4f));
            Shape(into, white, "/Level", ink, At(0f, tip), At(0f, tip - 0.4f), At(-0.7f, tip - 0.95f), At(-0.7f, tip - 0.6f));
        }
    }

    private static void Shape(MagmaDrawList into, WhiteRegion white, string name, Color ink, params Vector2[] points)
    {
        var uvs = new Vector2[points.Length];
        var colours = new Color[points.Length];
        Array.Fill(uvs, white.Uv);
        Array.Fill(colours, ink);
        into.Items.Add(new MagmaDrawItem
        {
            Path = Element + name, Kind = MagmaWidgetKind.Image, Package = white.Package, Texture = white.Texture,
            Points = points, Uvs = uvs, Colors = colours,
        });
    }
}
