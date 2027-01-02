using System;
using System.Collections.Generic;
using Godot;

namespace OpenScctGame.UI;

/// <summary>The menus' look (docs/MENUS.md "In the light"). Green and amber only ever mean spies and mercs.</summary>
public static class UiLight
{
    /// <summary>Text on the lit item.</summary>
    public static readonly Color Ink = new("10181b");

    /// <summary>The lit item.</summary>
    public static readonly Color Paper = new("eaf0e6");

    /// <summary>The page without a picture.</summary>
    public static readonly Color Base = new("17222a");

    public static readonly Color Slate = new("22313a");

    /// <summary>Key caps, badges and the outline of a quiet button.</summary>
    public static readonly Color Line = new("3b4f59");

    public static readonly Color Dim = new("a9bcc0");

    /// <summary>Notes beside the rows: lighter than <see cref="Dim"/>, readable on a picture.</summary>
    public static readonly Color Note = new("d5dfdd");

    public static readonly Color Text = new("eef3ee");
    public static Color Spy => Options.AccessibilityView.SpyOr(s_spy);
    public static Color Merc => Options.AccessibilityView.MercOr(s_merc);
    private static readonly Color s_spy = new("8fe3a8");
    private static readonly Color s_merc = new("ffb454");

    /// <summary>The side colours on a lit item, dark enough to read on <see cref="Paper"/>.</summary>
    public static Color SpyLit => Lit(s_spyLit, Options.AccessibilityView.SpyOr(s_spyLit));
    public static Color MercLit => Lit(s_mercLit, Options.AccessibilityView.MercOr(s_mercLit));
    private static readonly Color s_spyLit = new("1b6b38");
    private static readonly Color s_mercLit = new("8a4b00");

    // A chosen colour suits a dark page. On a lit row it needs a darker shade.
    private static Color Lit(Color original, Color chosen) => chosen == original ? original : chosen.Darkened(0.6f);

    public static readonly Color Bar = Ink with { A = 0.82f };
    public static readonly Color Panel = Base with { A = 0.88f };

    /// <summary>The look's own font. Inter replaces it while the file is missing.</summary>
    private const string SairaPath = "res://branding/fonts/saira/Saira-Variable.ttf";

    private const string InterPath = "res://branding/fonts/inter/InterVariable.ttf";

    private static bool _loaded;
    private static Font? _regular, _semi, _bold, _wide;

    public static Font? Regular { get { Load(); return _regular; } }

    public static Font? Semi { get { Load(); return _semi; } }

    public static Font? Bold { get { Load(); return _bold; } }

    /// <summary>The wide cut, for the heading and the name in the top bar.</summary>
    public static Font? Wide { get { Load(); return _wide; } }

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        if ((UiArt.LoadFont(SairaPath) ?? UiArt.LoadFont(InterPath)) is not { } file) return;
        // Godot takes a variation axis by its numeric tag and silently ignores the text "wght".
        _regular = Cut(file, 500, 100);
        _semi = Cut(file, 620, 100);
        _bold = Cut(file, 720, 100);
        _wide = Cut(file, 720, 112);
    }

    private static FontVariation Cut(Font font, int weight, int width) => new()
    {
        BaseFont = font,
        VariationOpentype = new Godot.Collections.Dictionary { { Tag("wght"), weight }, { Tag("wdth"), width } },
    };

    private static int Tag(string name) => (name[0] << 24) | (name[1] << 16) | (name[2] << 8) | name[3];

    /// <summary>The margin beside a page's content, which stays in the middle on screens wider than 2:1.</summary>
    public static float Edge(bool compact, Vector2 page) => Math.Max(compact ? 20f : 48f, MathF.Floor((page.X - 2f * page.Y) * 0.5f));

    /// <summary>Sets the space around a container's content: at the sides, and at the top and bottom when that differs.</summary>
    public static void Margin(Control box, int side, int? end = null)
    {
        ArgumentNullException.ThrowIfNull(box);
        foreach (string edge in new[] { "margin_left", "margin_right" }) box.AddThemeConstantOverride(edge, side);
        foreach (string edge in new[] { "margin_top", "margin_bottom" }) box.AddThemeConstantOverride(edge, end ?? side);
    }

    public static StyleBoxFlat Fill(Color colour, float horizontal = 0f, float vertical = 0f) => new()
    {
        BgColor = colour,
        ContentMarginLeft = horizontal,
        ContentMarginRight = horizontal,
        ContentMarginTop = vertical,
        ContentMarginBottom = vertical,
    };

    public static Label Label(string name, string text, int size, Color colour, Font? font = null)
    {
        var label = new Label { Name = name, Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        Style(label, size, colour, font);
        return label;
    }

    public static void Style(Label label, int size, Color colour, Font? font = null)
    {
        ArgumentNullException.ThrowIfNull(label);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        if ((font ?? Regular) is { } f) label.AddThemeFontOverride("font", f);
    }

    /// <summary>Fills a page that shows no picture with <see cref="Base"/>.</summary>
    public static ColorRect AddGround(Control page, Control.MouseFilterEnum mouse = Control.MouseFilterEnum.Stop)
    {
        ArgumentNullException.ThrowIfNull(page);
        var ground = new ColorRect { Name = "Ground", Color = Base, MouseFilter = mouse };
        ground.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        page.AddChild(ground);
        return ground;
    }

    /// <summary>Takes a press of Escape while the page is open. False for anything else.</summary>
    public static bool TakeEscape(Control page, InputEvent input)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!page.IsVisibleInTree() || page.IsQueuedForDeletion() || input is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return false;
        page.GetViewport().SetInputAsHandled();
        return true;
    }

    /// <summary>A key's name in a thin frame.</summary>
    public static Label KeyCap(string key)
    {
        Label cap = Label("Key", key, 15, Text, Semi);
        StyleBoxFlat box = Fill(Colors.Transparent, 8f, 2f);
        box.BorderColor = new Color("7d9297");
        box.SetBorderWidthAll(1);
        cap.AddThemeStyleboxOverride("normal", box);
        cap.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return cap;
    }

    /// <summary>Names a key for the device in use. Without a key, or while it is unused, the cap and its text hide.</summary>
    public static void ShowKey(Label cap, Label? text, string key, bool used = true)
    {
        ArgumentNullException.ThrowIfNull(cap);
        if (key.Length > 0 && cap.Text != key) cap.Text = key;
        cap.Visible = key.Length > 0 && used;
        if (text is not null) text.Visible = cap.Visible;
    }

    /// <summary>A text field that is lit while focused.</summary>
    public static void StyleField(LineEdit field)
    {
        ArgumentNullException.ThrowIfNull(field);
        field.AddThemeStyleboxOverride("normal", Fill(Ink, 14f, 4f));
        field.AddThemeStyleboxOverride("focus", Fill(Paper, 14f, 4f));
        if (Semi is { } font) field.AddThemeFontOverride("font", font);
        field.AddThemeColorOverride("caret_color", Ink);
        field.AddThemeColorOverride("selection_color", Ink);
        field.AddThemeColorOverride("font_selected_color", Paper);
        field.FocusEntered += () => Colour(lit: true);
        field.FocusExited += () => Colour(lit: false);
        Colour(lit: false);

        void Colour(bool lit)
        {
            field.AddThemeColorOverride("font_color", lit ? Ink : Text);
            field.AddThemeColorOverride("font_placeholder_color", lit ? Ink with { A = 0.7f } : Dim);
        }
    }

    /// <summary>A read-only field to copy from, lit like <see cref="StyleField"/>.</summary>
    public static void StyleReadOnly(LineEdit field)
    {
        StyleField(field);
        field.FocusEntered += () => Colour(lit: true);
        field.FocusExited += () => Colour(lit: false);
        Colour(lit: false);

        void Colour(bool lit)
        {
            field.AddThemeStyleboxOverride("read_only", Fill(lit ? Paper : Ink, 14f, 4f));
            field.AddThemeColorOverride("font_uneditable_color", lit ? Ink : Text);
        }
    }

    /// <summary>Replaces the theme's green scroll bar: green means spies here.</summary>
    public static void StyleScroll(ScrollContainer scroll)
    {
        ArgumentNullException.ThrowIfNull(scroll);
        StyleBar(scroll.GetVScrollBar());
    }

    public static void StyleBar(ScrollBar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        // The margins give the bar its width. Without them it is invisible.
        bar.AddThemeStyleboxOverride("scroll", Fill(Ink, 4f));
        foreach (string state in new[] { "grabber", "grabber_highlight", "grabber_pressed" })
            bar.AddThemeStyleboxOverride(state, Fill(state == "grabber" ? Line : Note, 4f));
    }

    /// <summary>Where Tab goes: the next group's entry, or with <paramref name="back"/> the one before.</summary>
    /// <param name="groups">The groups in order: where each is entered and what belongs to it.</param>
    public static Control NextGroup(IEnumerable<(Control Entry, Control[] Parts)> groups, Control focus, bool back)
    {
        (Control Entry, Control[] Parts)[] all = [.. groups];
        int at = Array.FindIndex(all, g => Array.Exists(g.Parts, p => p == focus || p.IsAncestorOf(focus)));
        return all[at < 0 ? 0 : (at + (back ? -1 : 1) + all.Length) % all.Length].Entry;
    }

    /// <summary>Makes a label end in an ellipsis when it runs out of room.</summary>
    public static Label Trimmed(Label label)
    {
        ArgumentNullException.ThrowIfNull(label);
        label.ClipText = true;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return label;
    }
}

/// <summary>A vertical list. Its bar stays clear of the content and takes no room when not needed.</summary>
public partial class LightScroll : ScrollContainer
{
    private const int BarGap = 8;

    public LightScroll() : this("LightScroll", new Control()) { }

    public LightScroll(string name, Control content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Name = name;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        HorizontalScrollMode = ScrollMode.Disabled;
        FollowFocus = true;
        UiLight.StyleScroll(this);
        var margin = new MarginContainer { Name = "Margin", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
        margin.AddChild(content);
        AddChild(margin);
        VScrollBar bar = GetVScrollBar();
        bar.VisibilityChanged += () => margin.AddThemeConstantOverride("margin_right", bar.Visible ? BarGap : 0);
    }
}

/// <summary>The edge that marks a chosen button which is not lit.</summary>
public enum LightEdge { None, Bottom, Left }

/// <summary>A button that is lit while it has the focus. Hovering moves the focus too.</summary>
public partial class LightButton : Button
{
    /// <summary>How long a button ignores presses after its target changed so nobody starts the wrong thing.</summary>
    public const ulong RetargetMs = 400;

    private readonly Color _rest;
    private LightEdge _edge;
    private string? _target;
    private ulong _readyAt;

    public LightButton() : this("LightButton", static () => { }) { }

    public LightButton(string name, Action pressed, Color? rest = null)
    {
        ArgumentNullException.ThrowIfNull(pressed);
        Name = name;
        _rest = rest ?? Colors.Transparent;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        Pressed += () =>
        {
            if (Time.GetTicksMsec() >= _readyAt) pressed();
        };
        FocusEntered += Relight;
        FocusExited += Relight;
        if (UiLight.Semi is { } font) AddThemeFontOverride("font", font);
        AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        Relight();
    }

    /// <summary>Recolours a button's own labels. Gets true when the button is lit.</summary>
    public Action<bool>? Relit { get; set; }

    /// <summary>The text's side padding.</summary>
    public float Padding { get; set; }

    /// <summary>Sets what a press acts on. A change blocks presses for <see cref="RetargetMs"/>.</summary>
    public void Target(string target)
    {
        if (_target is not null && _target != target) _readyAt = Time.GetTicksMsec() + RetargetMs;
        _target = target;
    }

    /// <summary>Sizes the button for the window: its height, the text's side padding and the font size.</summary>
    public void Fit(float tall, float padding, int font)
    {
        CustomMinimumSize = new Vector2(0f, tall);
        Padding = padding;
        AddThemeFontSizeOverride("font_size", font);
        Relight();
    }

    /// <summary>Marks the button as the chosen one of its group, or clears the mark.</summary>
    public void Mark(LightEdge edge)
    {
        if (_edge == edge) return;
        _edge = edge;
        Relight();
    }

    public void Relight()
    {
        bool lit = HasFocus();
        StyleBoxFlat box = UiLight.Fill(lit ? UiLight.Paper : _rest, Padding);
        if (_edge != LightEdge.None && !lit)
        {
            box.BgColor = _rest.A > 0f ? UiLight.Line : _rest;
            box.BorderColor = UiLight.Paper;
            if (_edge == LightEdge.Bottom) box.BorderWidthBottom = 4;
            else box.BorderWidthLeft = 4;
        }

        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" }) AddThemeStyleboxOverride(state, box);
        foreach (string state in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" })
            AddThemeColorOverride(state, lit ? UiLight.Ink : UiLight.Text);
        AddThemeColorOverride("font_disabled_color", (lit ? UiLight.Ink : UiLight.Dim) with { A = 0.6f });
        Relit?.Invoke(lit);
    }

    public override void _GuiInput(InputEvent @event)
    {
        // Only real movement: a page that opens under a still pointer keeps its own focus.
        if (@event is InputEventMouseMotion { Relative: var moved } && moved != Vector2.Zero && !HasFocus()) Hovered();
    }

    protected virtual void Hovered() => GrabFocus();
}

/// <summary>Keeps the arrow keys off the pages behind one that opened over them.</summary>
internal sealed class FocusCover
{
    private readonly List<(Control Behind, Control.FocusBehaviorRecursiveEnum Before)> _behind = [];

    public bool On => _behind.Count > 0;

    /// <summary>Takes the focus from every page beside <paramref name="page"/>.</summary>
    public void Cover(Node page)
    {
        foreach (Node other in page.GetParent().GetChildren())
        {
            if (other == page || other is not Control behind) continue;
            _behind.Add((behind, behind.FocusBehaviorRecursive));
            behind.FocusBehaviorRecursive = Control.FocusBehaviorRecursiveEnum.Disabled;
        }
    }

    public void Release()
    {
        foreach ((Control behind, Control.FocusBehaviorRecursiveEnum before) in _behind)
            if (GodotObject.IsInstanceValid(behind)) behind.FocusBehaviorRecursive = before;
        _behind.Clear();
    }
}

/// <summary>A main menu line: a name, a note and a chevron on the large one.</summary>
public partial class LightRow : LightButton
{
    private readonly bool _large;
    private readonly MarginContainer _margin = new() { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _title, _note;
    private bool _compact, _chevronInk;

    public LightRow() : this("LightRow", static () => { }) { }

    public LightRow(string name, Action pressed, bool large = false) : base(name, pressed, large ? UiLight.Panel : null)
    {
        _large = large;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _title = UiLight.Label("RowTitle", string.Empty, 27, UiLight.Text);
        _note = UiLight.Trimmed(UiLight.Label("RowNote", string.Empty, 17, UiLight.Note));
        _title.VerticalAlignment = _note.VerticalAlignment = VerticalAlignment.Center;
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BoxContainer line = large ? new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center } : new HBoxContainer();
        line.MouseFilter = MouseFilterEnum.Ignore;
        line.AddThemeConstantOverride("separation", large ? 0 : 20);
        if (!large)
        {
            _note.HorizontalAlignment = HorizontalAlignment.Right;
            _note.SizeFlagsVertical = SizeFlags.Fill;
        }

        line.AddChild(_title);
        line.AddChild(_note);
        _margin.AddChild(line);
        AddChild(_margin);
        Relit = Colour;
        Fit(compact: false, tight: false);
    }

    public string Title => _title.Text;

    public string Note => _note.Text;

    public void Set(string title, string note)
    {
        if (_title.Text != title) _title.Text = title;
        if (_note.Text != note) _note.Text = note;
        // Without a note the title is centred on a large row.
        _note.Visible = !_large || note.Length > 0;
        AccessibilityName = title;
        AccessibilityDescription = note;
    }

    /// <summary>Sizes the row: compact for small windows, tight for short ones.</summary>
    public void Fit(bool compact, bool tight)
    {
        _compact = compact;
        CustomMinimumSize = new Vector2(0f, _large ? compact ? 78f : 109f : compact ? 48f : tight ? 54f : 62f);
        int side = compact ? 18 : 26;
        _margin.AddThemeConstantOverride("margin_left", side);
        _margin.AddThemeConstantOverride("margin_right", side + (_large ? compact ? 34 : 48 : 0));
        Relight();
    }

    private void Colour(bool lit)
    {
        // The base constructor calls this before the labels exist.
        if (_title is null || _note is null) return;
        _chevronInk = lit;
        UiLight.Style(_title, _large ? _compact ? 27 : 36 : _compact ? 21 : 27, lit ? UiLight.Ink : UiLight.Text, _large ? UiLight.Bold : UiLight.Semi);
        UiLight.Style(_note, _large ? _compact ? 16 : 18 : _compact ? 15 : 17, lit ? UiLight.Ink : UiLight.Note);
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!_large) return;
        float h = _compact ? 9f : 12f;
        var tip = new Vector2(Size.X - (_compact ? 22f : 34f), Size.Y * 0.5f);
        DrawPolyline([tip + new Vector2(-h, -h), tip, tip + new Vector2(-h, h)], _chevronInk ? UiLight.Ink : UiLight.Text, _compact ? 3f : 4f, true);
    }
}

/// <summary>A side's places: filled for a player, open for a free place.</summary>
public partial class SidePips : Control
{
    private SessionSide _side;
    private Color _colour = UiLight.Text;

    public float Square { get; set; } = 13f;

    /// <summary>Above this, the places are written as numbers.</summary>
    public const int MostPips = 6;

    public SidePips() => MouseFilter = MouseFilterEnum.Ignore;

    public void Show(SessionSide side, Color colour)
    {
        _side = side;
        _colour = colour;
        CustomMinimumSize = new Vector2(side.Places * (Square + 4f) - 4f, Square);
        QueueRedraw();
    }

    public override void _Draw()
    {
        for (int i = 0; i < _side.Places; i++)
        {
            var box = new Rect2(i * (Square + 4f), 0f, Square, Square);
            if (i < _side.Players) DrawRect(box, _colour);
            else DrawRect(box.Grow(-1f), _colour with { A = 0.75f }, false, 2f);
        }
    }
}

/// <summary>
/// The picture behind the menu: a map's loading picture, darkest behind the text. Blurred a little, because the
/// originals are 512 x 512. Without one it is a plain dark wall with a light.
/// </summary>
public partial class LightBackdrop : Control
{
    private static readonly (float At, float Shade)[] WideShade = [(0f, 0.9f), (0.34f, 0.72f), (0.58f, 0.16f), (1f, 0.3f)];
    private static readonly (float At, float Shade)[] CompactShade = [(0f, 0.92f), (0.5f, 0.7f), (1f, 0.35f)];
    private const string SoftShader = """
        shader_type canvas_item;

        uniform float spread = 1.1;

        void fragment() {
            vec2 texel = TEXTURE_PIXEL_SIZE * spread;
            vec3 sum = vec3(0.0);
            float total = 0.0;
            for (int y = -2; y <= 2; y++) {
                for (int x = -2; x <= 2; x++) {
                    float weight = exp(-0.5 * float(x * x + y * y) / 1.3);
                    sum += texture(TEXTURE, clamp(UV + vec2(float(x), float(y)) * texel * 0.6, vec2(0.0), vec2(1.0))).rgb * weight;
                    total += weight;
                }
            }
            COLOR = vec4(sum / total, 1.0);
        }
        """;

    private static Shader? _soft;
    private readonly TextureRect _image;
    private readonly Control _shade;
    private bool _compact;

    /// <summary>Pictures this wide fill the whole window. The maps' loading pictures are 512 squares.</summary>
    private const int SharpWidth = 1024;

    /// <summary>The picture behind pages without a map: a rooftop at dusk, rendered by the game.</summary>
    public static Texture2D MenuPicture => _menuPicture ??= GD.Load<Texture2D>("res://branding/menu-backdrop.webp");

    private static Texture2D? _menuPicture;
    private readonly bool _sharp;

    public LightBackdrop() : this(null) { }

    /// <param name="picture">The still picture.</param>
    /// <param name="moving">Whether map flythroughs play over the picture (<see cref="MenuFlythrough"/>).</param>
    public LightBackdrop(Texture2D? picture, bool moving = false)
    {
        Name = "LightBackdrop";
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _sharp = picture?.GetWidth() >= SharpWidth;
        _soft ??= new Shader { Code = SoftShader };
        _image = new TextureRect
        {
            Name = "Picture",
            Texture = picture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = picture is not null,
            Material = _sharp ? null : new ShaderMaterial { Shader = _soft },
        };
        AddChild(_image);
        if (moving && MenuFlythrough.Create() is { } flythrough) AddChild(flythrough);
        _shade = new Control { Name = "Shade", MouseFilter = MouseFilterEnum.Ignore };
        _shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _shade.Draw += DrawShade;
        AddChild(_shade);
        Resized += Cover;
    }

    public bool Compact
    {
        get => _compact;
        set
        {
            if (_compact == value) return;
            _compact = value;
            _shade.QueueRedraw();
        }
    }

    /// <summary>How strong the shade is. Lower it on a page whose picture matters more than its text.</summary>
    public float Depth { get; init; } = 1f;

    /// <summary>Covers the page with the picture: a loading picture at 4:3, others in their own shape.</summary>
    private void Cover()
    {
        float aspect = _sharp ? _image.Texture.GetSize().Aspect() : 4f / 3f;
        float width = Math.Max(Size.X, Size.Y * aspect);
        _image.Size = new Vector2(width, width / aspect);
        _image.Position = (Size - _image.Size) * 0.5f;
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), UiLight.Base);
        if (_image.Visible) return;
        var lamp = new Vector2(Size.X * 0.68f, Size.Y * 0.3f);
        for (int ring = 24; ring > 0; ring--) DrawCircle(lamp, Size.Y * 0.036f * ring, UiLight.Line with { A = 0.03f }, true, -1f, true);
    }

    private void DrawShade()
    {
        (float At, float Shade)[] shade = _compact ? CompactShade : WideShade;
        for (int i = 1; i < shade.Length; i++)
        {
            float left = shade[i - 1].At * Size.X, right = shade[i].At * Size.X;
            Color from = UiLight.Ink with { A = shade[i - 1].Shade * Depth }, to = UiLight.Ink with { A = shade[i].Shade * Depth };
            _shade.DrawPolygon([new(left, 0f), new(right, 0f), new(right, Size.Y), new(left, Size.Y)], [from, to, to, from]);
        }
    }
}

/// <summary>The project's mark for the top bar.</summary>
public partial class LightMark : Control
{
    public LightMark()
    {
        Name = "Mark";
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(34f, 34f);
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
    }

    public override void _Draw() => UiWordmark.DrawMark(this, Size * 0.5f, 38f, UiLight.Paper, UiLight.Paper);
}
