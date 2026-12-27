using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using OpenScctGame.Play.Session;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>The parts of Learn, side by side over each of its pages.</summary>
internal enum LearnPart { Training, Tips, Gadgets, Hud, Visit }

/// <summary>What the pages under Learn share in the "In the light" look (docs/MENUS.md).</summary>
internal static partial class LightLearn
{
    /// <summary>The side the player reads about, kept from part to part. 0 spies, 1 mercenaries.</summary>
    public static int Team { get; set; }

    public static string SideName(int team) => team == 0 ? "Spy" : "Mercenary";

    public static Color SideColour(int team) => team == 0 ? UiLight.Spy : UiLight.Merc;

    /// <param name="enter">Gives the focus to the page's first choice.</param>
    public static LightCareerFrame Frame(MenuPage page, Control canvas, LearnPart part, Action enter, params (string Keyboard, string Pad, string Text)[] keys)
    {
        SceneTree tree = page.GetTree();
        return new LightCareerFrame(page, canvas, LightTab.Learn, "Learn",
            new LightCareerHead("Learn", Enum.GetNames<LearnPart>(), ["Training", "Tips", "Gadgets", "HUD and keys", "Visit a map"], (int)part, at => Open((LearnPart)at)),
            () => Open(LearnPart.Training), enter, keys);

        void Open(LearnPart to)
        {
            if (to == part) enter();
            else if (to == LearnPart.Training) TutorialsScreen.Show(tree);
            else if (to == LearnPart.Tips) TipsScreen.Show(tree, Team);
            else if (to == LearnPart.Gadgets) GadgetDetailsScreen.Show(tree, Team);
            else if (to == LearnPart.Hud) HudLegendScreen.Show(tree, Team == 0 ? HudLegendPage.SpyHud : HudLegendPage.MercHud);
            else VisitMapScreen.Show(tree);
        }
    }

    /// <summary>Enter on what is shown goes on to the next. A click has shown it already and does nothing more.</summary>
    public static void OnEnter(LightButton button, Action next)
    {
        bool mouse = false;
        button.GuiInput += input => mouse = input switch
        {
            InputEventMouseButton => true,
            InputEventKey or InputEventJoypadButton => false,
            _ => mouse,
        };
        button.Pressed += () =>
        {
            if (!mouse) next();
        };
    }

    /// <summary>The original's text without its stray spaces.</summary>
    public static string Tidy(string text) => Spaces().Replace(text, " ").Trim();

    /// <summary>
    /// The original writes most names with a capital for every word ("Neutralization Objective"). Another language keeps
    /// its own capitals.
    /// </summary>
    public static string Sentence(string text)
    {
        string name = Tidy(text.Replace('|', ' '));
        if (TutorialText.Caption("Visit_Map_Set", "TitlePage", "Visit a Map") != "Visit a Map") return name;
        return string.Join(' ', name.Split(' ').Select((word, i) => i > 0 && word.Skip(1).All(char.IsLower) ? word.ToLowerInvariant() : word));
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>
/// A picture in its own proportions on a dark ground. The original stores 4:3 pictures in square files. One part of it can
/// be picked out: the rest goes into shadow.
/// </summary>
public partial class LightFigure : Control
{
    private readonly TextureRect _picture;
    private readonly Control _shade;
    private readonly Label _nothing;
    private Rect2? _part;

    public LightFigure() : this("Figure", string.Empty) { }

    /// <param name="nothing">What stands there without a picture.</param>
    public LightFigure(string name, string nothing)
    {
        Name = name;
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
        SizeFlagsHorizontal = SizeFlagsVertical = SizeFlags.ExpandFill;
        _picture = new TextureRect
        {
            Name = "Picture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = TextureFilterEnum.Linear,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_picture);
        _shade = new Control { Name = "Shade", MouseFilter = MouseFilterEnum.Ignore };
        _shade.Draw += DrawShade;
        AddChild(_shade);
        _nothing = UiLight.Label("NoPicture", nothing, 17, UiLight.Note);
        _nothing.HorizontalAlignment = HorizontalAlignment.Center;
        _nothing.VerticalAlignment = VerticalAlignment.Center;
        _nothing.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _nothing.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, 12);
        AddChild(_nothing);
        Resized += Place;
    }

    /// <summary>Width by height.</summary>
    public float Aspect { get; init; } = 4f / 3f;

    /// <summary>Fills the room and lets the edges go, for a small picture.</summary>
    public bool Fills { get; init; }

    public Color Tint { set => _picture.SelfModulate = value; }

    public Texture2D? Picture
    {
        get => _picture.Texture;
        set
        {
            _picture.Texture = value;
            _nothing.Visible = value is null && _nothing.Text.Length > 0;
            Place();
        }
    }

    /// <summary>The part to pick out, in fractions of the picture.</summary>
    public Rect2? Part
    {
        get => _part;
        set
        {
            _part = value;
            _shade.QueueRedraw();
        }
    }

    public override void _Draw() => DrawRect(new Rect2(Vector2.Zero, Size), UiLight.Ink);

    private void Place()
    {
        float byWidth = Size.X / Aspect;
        float tall = Fills ? Math.Max(Size.Y, byWidth) : Math.Min(Size.Y, byWidth);
        _picture.Size = new Vector2(tall * Aspect, tall);
        _picture.Position = (Size - _picture.Size) * 0.5f;
        (_shade.Position, _shade.Size) = (_picture.Position, _picture.Size);
        _shade.QueueRedraw();
    }

    private void DrawShade()
    {
        if (_part is not { } part || _picture.Texture is null) return;
        Vector2 all = _shade.Size, from = part.Position * all, to = part.End * all;
        Color dark = UiLight.Ink with { A = 0.5f };
        _shade.DrawRect(new Rect2(0f, 0f, all.X, from.Y), dark);
        _shade.DrawRect(new Rect2(0f, to.Y, all.X, all.Y - to.Y), dark);
        _shade.DrawRect(new Rect2(0f, from.Y, from.X, to.Y - from.Y), dark);
        _shade.DrawRect(new Rect2(to.X, from.Y, all.X - to.X, to.Y - from.Y), dark);
        _shade.DrawRect(new Rect2(from, to - from), UiLight.Paper, false, 3f);
    }
}

/// <summary>A large picture with a few words: beside it where there is room, else under it.</summary>
public partial class LightLearnPanel : PanelContainer
{
    private readonly BoxContainer _box = new() { Name = "Box" };
    private readonly MarginContainer _margin = new() { Name = "Margin", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
    private readonly HBoxContainer _top = new() { Name = "Top" };
    private readonly MarginContainer _factsPlace = new() { Name = "FactsPlace" };
    private readonly bool _beside;
    private readonly Label _kicker, _title, _text;
    private readonly GridContainer _facts = new() { Name = "Facts", Columns = 2 };
    private readonly Control _rest = new() { Name = "Rest", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
    private int _letters = 18;

    public LightLearnPanel() : this("LearnPanel", new Control()) { }

    /// <param name="factsBeside">The facts stand beside the picture instead of under the text.</param>
    public LightLearnPanel(string name, Control figure, bool factsBeside = false)
    {
        ArgumentNullException.ThrowIfNull(figure);
        Name = name;
        AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        _box.AddThemeConstantOverride("separation", 0);
        AddChild(_box);
        figure.SizeFlagsHorizontal = figure.SizeFlagsVertical = SizeFlags.ExpandFill;
        _top.AddThemeConstantOverride("separation", 0);
        _top.SizeFlagsHorizontal = _top.SizeFlagsVertical = SizeFlags.ExpandFill;
        _top.AddChild(figure);
        _box.AddChild(_top);
        _box.AddChild(_margin);
        Words = new VBoxContainer { Name = "Words" };
        var line = new HBoxContainer { Name = "Line" };
        line.AddThemeConstantOverride("separation", 0);
        Words.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        line.AddChild(Words);
        line.AddChild(_rest);
        _margin.AddChild(line);
        _margin.Resized += Limit;
        _kicker = UiLight.Label("Kicker", string.Empty, 18, UiLight.Note, UiLight.Semi);
        _title = UiLight.Label("PanelTitle", string.Empty, 30, UiLight.Text, UiLight.Bold);
        _title.AddThemeConstantOverride("line_spacing", -6);
        _text = UiLight.Label("PanelText", string.Empty, 19, UiLight.Note);
        _title.AutowrapMode = _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Words.AddChild(_kicker);
        Words.AddChild(_title);
        Words.AddChild(_text);
        _factsPlace.AddChild(_facts);
        _facts.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        if (factsBeside)
        {
            _factsPlace.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _top.AddChild(_factsPlace);
        }
        else Words.AddChild(_factsPlace);

        _beside = factsBeside;
    }

    /// <summary>What a page adds goes to the end of these.</summary>
    public VBoxContainer Words { get; }

    public string Title => _title.Text;

    public string Text => _text.Text;

    public void Set(string kicker, Color colour, string title, string text, params (string Name, string Value)[] facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        _kicker.Text = kicker;
        _kicker.AddThemeColorOverride("font_color", colour);
        _title.Text = title;
        _text.Text = text;
        _text.Visible = text.Length > 0;
        foreach (Node old in _facts.GetChildren())
        {
            _facts.RemoveChild(old);
            old.QueueFree();
        }

        foreach ((string name, string value) in facts)
        {
            _facts.AddChild(UiLight.Label("FactName", name, _letters, UiLight.Dim));
            Label words = UiLight.Label("FactValue", value, _letters, UiLight.Text, UiLight.Semi);
            words.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            words.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _facts.AddChild(words);
        }

        _factsPlace.Visible = facts.Length > 0;
    }

    /// <summary>Lines longer than about eighty letters are hard to read: the rest of a wide panel stays free.</summary>
    private void Limit()
    {
        float over = (_margin.Size.X / (_letters * 40f)) - 1f;
        _rest.Visible = over > 0f;
        if (over > 0f) _rest.SizeFlagsStretchRatio = over;
    }

    /// <param name="under">The words stand under the picture.</param>
    /// <param name="words">Their share of the panel. The picture has the rest.</param>
    public void Fit(PlayRowSize size, bool under, float words)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        _box.Vertical = under;
        _top.SizeFlagsStretchRatio = 1f - words;
        _margin.SizeFlagsStretchRatio = words;
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _margin.AddThemeConstantOverride(side, compact ? 12 : medium ? 18 : 28);
        if (_beside)
        {
            _factsPlace.SizeFlagsStretchRatio = medium ? 1.6f : 2f;
            foreach (string side in new[] { "margin_left", "margin_right" }) _factsPlace.AddThemeConstantOverride(side, compact ? 10 : medium ? 16 : 24);
            foreach (string side in new[] { "margin_top", "margin_bottom" }) _factsPlace.AddThemeConstantOverride(side, compact ? 6 : 12);
        }

        Words.AddThemeConstantOverride("separation", compact ? 4 : medium ? 8 : 12);
        _letters = compact ? 14 : medium ? 16 : 19;
        _kicker.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
        _title.AddThemeFontSizeOverride("font_size", compact ? 19 : medium ? 24 : 32);
        _text.AddThemeFontSizeOverride("font_size", _letters);
        _text.AddThemeConstantOverride("line_spacing", compact ? -2 : 1);
        _facts.AddThemeConstantOverride("h_separation", compact ? 10 : 18);
        _facts.AddThemeConstantOverride("v_separation", compact ? 0 : 4);
        foreach (Label label in _facts.GetChildren().OfType<Label>()) label.AddThemeFontSizeOverride("font_size", _letters);
        Limit();
    }
}

/// <summary>Something to learn as a picture with its name and how far it is.</summary>
public partial class LightLearnTile : LightButton
{
    private readonly MarginContainer _margin = new() { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };
    private readonly VBoxContainer _column = new() { Name = "Column", MouseFilter = MouseFilterEnum.Ignore };
    private readonly LightFigure _figure;
    private readonly Label _title, _note;

    public LightLearnTile() : this("LightLearnTile", string.Empty, new LightFigure(), static () => { }) { }

    public LightLearnTile(string name, string title, LightFigure figure, Action pressed) : base(name, pressed, UiLight.Slate)
    {
        _figure = figure;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AccessibilityName = TooltipText = title;
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_margin);
        _column.AddThemeConstantOverride("separation", 0);
        _margin.AddChild(_column);
        _column.AddChild(figure);
        _title = UiLight.Label("Title", title, 18, UiLight.Text, UiLight.Semi);
        _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _title.VerticalAlignment = VerticalAlignment.Center;
        _note = UiLight.Label("Note", string.Empty, 15, UiLight.Dim);
        _title.AddThemeConstantOverride("line_spacing", -5);
        _column.AddChild(_title);
        _column.AddChild(_note);
        Relit = lit =>
        {
            _title.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
            _note.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Dim);
        };
        Relight();
    }

    public string Title => _title.Text;

    public string Note
    {
        get => _note.Text;
        set => _note.Text = AccessibilityDescription = value;
    }

    /// <summary>What the tile needs besides its picture.</summary>
    public float WordsHeight { get; private set; }

    /// <param name="picture">The picture's least height.</param>
    /// <param name="lines">The lines kept free for the name.</param>
    public void Fit(PlayRowSize size, float picture, int lines)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _margin.AddThemeConstantOverride(side, compact ? 5 : 8);
        int letters = compact ? 13 : medium ? 15 : 17;
        _title.AddThemeFontSizeOverride("font_size", letters);
        _title.MaxLinesVisible = lines;
        _title.CustomMinimumSize = new Vector2(0f, ((_title.GetThemeFont("font").GetHeight(letters) - 5f) * lines) + 6f);
        _note.AddThemeFontSizeOverride("font_size", compact ? 12 : medium ? 13 : 15);
        _figure.CustomMinimumSize = new Vector2(0f, picture);
        float tall = _margin.GetCombinedMinimumSize().Y;
        WordsHeight = tall - picture;
        CustomMinimumSize = new Vector2(0f, tall);
        Relight();
    }
}

/// <summary>A choice of a side over a list: Spy or Mercenary.</summary>
internal static class LightSides
{
    /// <summary>A nearly square window has more room under a wide picture than beside it.</summary>
    public static bool Under(Vector2 layout, PlayRowSize size) => size == PlayRowSize.Compact || layout.X < layout.Y * 1.45f;

    public static LightChoices Create(Action<int> chosen) => new("Side", chosen);

    public static void Show(LightChoices choices, int team) => choices.Set([LightLearn.SideName(0), LightLearn.SideName(1)], team);

    public static PlaySide Side(int team) => team == 0 ? PlaySide.Spy : PlaySide.Merc;
}
