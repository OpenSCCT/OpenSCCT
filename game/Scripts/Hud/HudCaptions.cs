using System;
using Godot;
using OpenScctGame.Audio;
using OpenScctGame.Hud.Magma;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Hud;

/// <summary>Sound captions above the bottom of the screen, on a dark backing.</summary>
public sealed class HudCaptions : IHudOverlay
{
    private const float TextHeight = 11f, Bottom = 0.80f;

    /// <summary>Clock for the lines' lifetimes; real time, as sounds play in real time.</summary>
    public Func<double> Clock { get; set; } = () => Time.GetTicksMsec() / 1000d;

    public CaptionFeed Feed { get; } = new();

    public void Heard(string path, string? leaf, bool own)
    {
        if (CaptionFeed.For(path, leaf, own, AccessibilityView.Current.Captions) is { } caption) Feed.Add(caption, Clock());
    }

    public void Draw(MagmaDrawList into, Vector2 screen, WhiteRegion white)
    {
        ArgumentNullException.ThrowIfNull(into);
        if (AccessibilityView.Current.Captions == AccessibilitySettings.CaptionsOff) Feed.Clear();
        double now = Clock();
        Feed.Expire(now);
        if (Feed.Count == 0 || UiArt.BodyFont is not { } font) return;
        float unit = screen.Y / MagmaRenderer.PageHeight;
        float height = MathF.Round(TextHeight * unit * AccessibilityView.TextScale);
        int size = Math.Max(1, (int)height);
        float row = MathF.Ceiling(font.GetHeight(size) + 4f * unit);
        float pad = MathF.Round(6f * unit);
        float y = MathF.Floor(screen.Y * Bottom) - row * Feed.Count;
        for (int i = 0; i < Feed.Count; i++)
        {
            string text = "[" + Feed[i] + "]";
            float alpha = Feed.Opacity(i, now);
            float width = MathF.Ceiling(font.GetStringSize(text, HorizontalAlignment.Left, -1f, size).X);
            float x = MathF.Round((screen.X - width) * 0.5f);
            into.Items.Add(white.Quad("Captions/Back", new Vector2(x - pad, y), new Vector2(width + 2f * pad, row), new Color(0f, 0f, 0f, 0.85f * alpha)));
            into.Items.Add(new MagmaDrawItem
            {
                Path = "Captions/Text", Kind = MagmaWidgetKind.Text, Text = text, NativeFont = font,
                Rect = new Rect2(x, y + (row - font.GetHeight(size)) * 0.5f, width, height), HeightPx = height, Align = MagmaAlign.Left,
                Color = Colors.White with { A = alpha },
            });
            y += row;
        }
    }
}
