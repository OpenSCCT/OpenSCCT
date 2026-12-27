using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;

namespace OpenScctGame.UI;

/// <summary>
/// A map's plan in the "In the light" look, as large as its room allows. The original's plans are drawn in greens, which
/// only mean spies in this look, so such a picture is shown in the page's own tones. Any other picture keeps its colours.
/// </summary>
public partial class LightPlan : Control
{
    private const string ToneShader = """
        shader_type canvas_item;

        uniform vec3 dark : source_color;
        uniform vec3 light : source_color;

        void fragment() {
            vec4 c = texture(TEXTURE, UV);
            float l = dot(c.rgb, vec3(0.299, 0.587, 0.114));
            // The rooms stay well under the white of their outlines and numbers.
            float t = l < 0.66 ? l * 0.7 : mix(0.462, 1.0, (l - 0.66) / 0.34);
            COLOR = vec4(mix(dark, light, t), c.a);
        }
        """;

    private static ShaderMaterial? _tones;
    private readonly TextureRect _picture;
    private readonly Label _nothing;
    private readonly Control? _marks;

    public LightPlan() : this("Plan", string.Empty, null) { }

    /// <param name="nothing">What the page says without a picture.</param>
    /// <param name="marks">Drawn exactly over the picture.</param>
    public LightPlan(string name, string nothing, Control? marks)
    {
        Name = name;
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        _picture = new TextureRect
        {
            Name = "PlanPicture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_picture);
        _nothing = UiLight.Label("NoPlan", nothing, 18, UiLight.Note);
        _nothing.HorizontalAlignment = HorizontalAlignment.Center;
        _nothing.VerticalAlignment = VerticalAlignment.Center;
        _nothing.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _nothing.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_nothing);
        _marks = marks;
        if (marks is not null) AddChild(marks);
        Resized += Place;
    }

    /// <summary>The picture is one of the original's green plans, shown in the page's tones.</summary>
    public bool Toned => _picture.Material is not null;

    public Texture2D? Picture
    {
        get => _picture.Texture;
        set
        {
            if (_picture.Texture == value && value is not null) return;
            _picture.Texture = value;
            _picture.Material = value is not null && IsGreenPlan(value) ? Tones() : null;
            _nothing.Visible = value is null;
            Place();
        }
    }

    public override void _Draw() => DrawRect(new Rect2(Vector2.Zero, Size), UiLight.Ink);

    private void Place()
    {
        Vector2 of = _picture.Texture?.GetSize() ?? Vector2.One;
        float scale = Math.Min(Size.X / of.X, Size.Y / of.Y);
        _picture.Size = of * scale;
        _picture.Position = (Size - _picture.Size) * 0.5f;
        if (_marks is null) return;
        (_marks.Position, _marks.Size) = (_picture.Position, _picture.Size);
        _marks.QueueRedraw();
    }

    private static ShaderMaterial Tones()
    {
        if (_tones is not null) return _tones;
        _tones = new ShaderMaterial { Shader = new Shader { Code = ToneShader } };
        _tones.SetShaderParameter("dark", UiLight.Ink);
        _tones.SetShaderParameter("light", UiLight.Paper);
        return _tones;
    }

    private static bool IsGreenPlan(Texture2D texture)
    {
        if (texture.GetImage() is not { } image || image.IsEmpty() || (image.IsCompressed() && image.Decompress() != Error.Ok)) return false;
        const int across = 48;
        int green = 0;
        for (int i = 0; i < across * across; i++)
        {
            Color c = image.GetPixel(i % across * image.GetWidth() / across, i / across * image.GetHeight() / across);
            if (c.A < 0.1f || (c.G >= c.R - 0.03f && c.G >= c.B - 0.03f)) green++;
        }

        return green >= across * across * 0.98f;
    }

    /// <summary>A place's number, centred on <paramref name="at"/>.</summary>
    public static void DrawNumber(CanvasItem on, Vector2 at, int number, int size)
    {
        ArgumentNullException.ThrowIfNull(on);
        if ((UiLight.Bold ?? ThemeDB.FallbackFont) is not { } font) return;
        string text = number.ToString(CultureInfo.InvariantCulture);
        Vector2 extent = font.GetStringSize(text, HorizontalAlignment.Left, -1, size);
        Vector2 baseline = at + new Vector2(-extent.X / 2f, extent.Y / 4f);
        on.DrawStringOutline(font, baseline, text, HorizontalAlignment.Left, -1, size, Math.Max(4, size / 4), UiLight.Ink);
        on.DrawString(font, baseline, text, HorizontalAlignment.Left, -1, size, UiLight.Paper);
    }
}

/// <summary>The names of a map's numbered places, one to a line.</summary>
public partial class LightLegend : VBoxContainer
{
    private readonly List<Label> _labels = [];
    private readonly List<Label> _numbers = [];

    public LightLegend() : this(string.Empty) { }

    public LightLegend(string legend)
    {
        Name = "Legend";
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        foreach ((string number, string place) in Lines(legend))
        {
            var row = new HBoxContainer { Name = "Place" + (_labels.Count + 1) };
            row.AddThemeConstantOverride("separation", 8);
            if (number.Length > 0)
            {
                Label no = UiLight.Label("Number", number, 18, UiLight.Text, UiLight.Bold);
                _numbers.Add(no);
                row.AddChild(no);
            }

            Label name = UiLight.Label("PlaceName", place, 18, UiLight.Note);
            name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.AddThemeConstantOverride("line_spacing", -3);
            _labels.Add(name);
            row.AddChild(name);
            AddChild(row);
        }

        Visible = _labels.Count > 0;
    }

    public void Fit(int font, int gap)
    {
        AddThemeConstantOverride("separation", gap);
        foreach (Label label in _labels.Concat(_numbers)) label.AddThemeFontSizeOverride("font_size", font);
        foreach (Label number in _numbers) number.CustomMinimumSize = new Vector2(font * 1.2f, 0f);
    }

    [GeneratedRegex(@"^(\d+)\s*[.:)]\s*(.+)$")]
    private static partial Regex Numbered();

    /// <summary>The legend's lines: "1. TECH ROOM" is place 1, "Tech room". The maps write them in several ways.</summary>
    public static IReadOnlyList<(string Number, string Place)> Lines(string? legend)
    {
        var lines = new List<(string, string)>();
        foreach (string line in (legend ?? string.Empty).Split(['\n', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            System.Text.RegularExpressions.Match match = Numbered().Match(line);
            lines.Add(match.Success ? (match.Groups[1].Value, Calm(match.Groups[2].Value.TrimEnd('.', ' '))) : (string.Empty, Calm(line)));
        }

        return lines;
    }

    /// <summary>A name written in capitals, in ordinary letters. A letter on its own ("Building A") stays large.</summary>
    private static string Calm(string text)
    {
        if (text.Any(char.IsLower)) return text;
        char[] letters = text.ToCharArray();
        bool first = true;
        for (int i = 0; i < letters.Length; i++)
        {
            if (!char.IsLetter(letters[i])) continue;
            bool alone = (i == 0 || !char.IsLetter(text[i - 1])) && (i + 1 == text.Length || !char.IsLetter(text[i + 1]));
            if (!first && !alone) letters[i] = char.ToLower(letters[i], CultureInfo.CurrentCulture);
            first = false;
        }

        return new string(letters);
    }
}

/// <summary>
/// The frame of a page that is read more than used (Briefing, Strategic map): a heading over the content, a panel at the
/// side that ends in Close, and the keys along the bottom.
/// </summary>
public sealed class LightSheet
{
    private readonly HBoxContainer _main;
    private readonly PanelContainer _footer, _side;
    private readonly MarginContainer _margin;
    private readonly Label _heading;
    private readonly List<(Label Cap, string Keyboard, string Pad, Label Text)> _keys = [];

    public LightSheet(Control canvas, string heading, Action close, params (string Keyboard, string Pad, string Text)[] keys)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(keys);
        _main = new HBoxContainer { Name = "SheetMain", AnchorRight = 1f, AnchorBottom = 1f };
        canvas.AddChild(_main);
        Left = new VBoxContainer { Name = "SheetLeft", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _main.AddChild(Left);
        Head = new HBoxContainer { Name = "SheetHead" };
        Head.AddThemeConstantOverride("separation", 16);
        Left.AddChild(Head);
        _heading = UiLight.Label("SheetHeading", heading, 38, UiLight.Text, UiLight.Wide);
        Head.AddChild(_heading);
        About = UiLight.Trimmed(UiLight.Label("SheetAbout", string.Empty, 20, UiLight.Note));
        About.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;

        _side = new PanelContainer { Name = "SheetSide" };
        _side.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        _main.AddChild(_side);
        _margin = new MarginContainer { Name = "Margin" };
        _side.AddChild(_margin);
        var column = new VBoxContainer { Name = "Column" };
        column.AddThemeConstantOverride("separation", 12);
        _margin.AddChild(column);
        Side = new VBoxContainer { Name = "SheetSideContent", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        column.AddChild(Side);
        Close = new LightButton("Close", close, UiLight.Line) { Text = "Close" };
        column.AddChild(Close);

        _footer = new PanelContainer { Name = "SheetFooter", AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f, GrowVertical = Control.GrowDirection.Begin };
        canvas.AddChild(_footer);
        var line = new HBoxContainer { Name = "Line", Alignment = BoxContainer.AlignmentMode.End };
        line.AddThemeConstantOverride("separation", 9);
        _footer.AddChild(line);
        foreach ((string keyboard, string pad, string text) in keys)
        {
            Label cap = UiLight.KeyCap(keyboard), label = UiLight.Label("Text", text + "  ", 16, UiLight.Note);
            line.AddChild(cap);
            line.AddChild(label);
            _keys.Add((cap, keyboard, pad, label));
        }
    }

    public VBoxContainer Left { get; }

    public HBoxContainer Head { get; }

    /// <summary>The line beside the heading. The page puts it into <see cref="Head"/>.</summary>
    public Label About { get; }

    public VBoxContainer Side { get; }

    public LightButton Close { get; }

    /// <summary>Room for the side panel's content across.</summary>
    public static float SideWidth(PlayRowSize size) => size switch { PlayRowSize.Compact => 288f, PlayRowSize.Medium => 364f, _ => 444f };

    public static PlayRowSize SizeOf(Vector2 page) =>
        page.X < 1240f || page.Y < 700f ? PlayRowSize.Compact : page.X < 1500f || page.Y < 840f ? PlayRowSize.Medium : PlayRowSize.Wide;

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        float edge = UiLight.Edge(compact, _main.GetParentControl().Size), foot = compact ? 40f : 56f, gap = compact ? 12f : medium ? 20f : 34f;
        _main.OffsetLeft = edge;
        _main.OffsetRight = -edge;
        _main.OffsetTop = gap;
        _main.OffsetBottom = -foot - gap;
        _main.AddThemeConstantOverride("separation", compact ? 12 : 28);
        Left.AddThemeConstantOverride("separation", compact ? 8 : 16);
        _footer.OffsetTop = -foot;
        _footer.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, edge));
        Head.CustomMinimumSize = new Vector2(0f, compact ? 32f : 48f);
        _heading.AddThemeFontSizeOverride("font_size", compact ? 23 : medium ? 32 : 40);
        About.AddThemeFontSizeOverride("font_size", compact ? 15 : medium ? 18 : 21);
        int margin = compact ? 12 : medium ? 18 : 28;
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _margin.AddThemeConstantOverride(side, margin);
        _side.CustomMinimumSize = new Vector2(SideWidth(size) + 2 * margin, 0f);
        Side.AddThemeConstantOverride("separation", compact ? 8 : 14);
        Close.CustomMinimumSize = new Vector2(0f, compact ? 38f : 48f);
        Close.AddThemeFontSizeOverride("font_size", compact ? 16 : 19);
        Close.Relight();
    }

    /// <summary>Names the keys of the device in use, without those that do nothing now.</summary>
    public void ShowKeys(bool pad, Predicate<string>? used = null)
    {
        foreach ((Label cap, string keyboard, string padKey, Label text) in _keys)
        {
            string key = pad ? padKey : keyboard;
            if (key.Length > 0 && cap.Text != key) cap.Text = key;
            cap.Visible = text.Visible = key.Length > 0 && (used is null || used(keyboard));
        }
    }
}
