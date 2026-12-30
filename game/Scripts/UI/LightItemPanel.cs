using System;
using Godot;

namespace OpenScctGame.UI;

/// <summary>
/// The right side of the "In the light" Armoury and Achievements: a finish on the turning model over what it is called,
/// how it is unlocked and how far that is.
/// </summary>
public partial class LightItemPanel : PanelContainer
{
    private readonly MarginContainer _margin = new() { Name = "Margin" };
    private readonly VBoxContainer _text = new() { Name = "ItemText" };
    private readonly Label _name, _how, _state, _count, _wears, _which;
    private readonly PanelContainer _worn;
    private readonly ColorRect _bar, _fill;

    public LightItemPanel()
    {
        Name = "ItemPanel";
        AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        var column = new VBoxContainer { Name = "Column" };
        column.AddThemeConstantOverride("separation", 0);
        AddChild(column);
        var stage = new PanelContainer { Name = "Stage", SizeFlagsVertical = SizeFlags.ExpandFill };
        stage.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Ink));
        column.AddChild(stage);
        Preview = new CosmeticPreview(new Vector2(200f, 160f));
        stage.AddChild(Preview);
        _worn = new PanelContainer { Name = "Wears", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _worn.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Ink));
        column.AddChild(_worn);
        var wears = new HBoxContainer { Name = "Line", MouseFilter = MouseFilterEnum.Ignore };
        _worn.AddChild(wears);
        _wears = UiLight.Trimmed(UiLight.Label("RewardName", string.Empty, 18, UiLight.Text, UiLight.Semi));
        _which = UiLight.Label("RewardCount", string.Empty, 18, UiLight.Dim);
        wears.AddChild(_wears);
        wears.AddChild(_which);
        column.AddChild(_margin);
        _margin.AddChild(_text);
        _name = UiLight.Trimmed(UiLight.Label("ItemName", string.Empty, 28, UiLight.Text, UiLight.Bold));
        _text.AddChild(_name);
        _how = UiLight.Label("ItemHow", string.Empty, 18, UiLight.Note);
        _how.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _how.VerticalAlignment = VerticalAlignment.Top;
        _text.AddChild(_how);
        _bar = new ColorRect { Name = "Progress", Color = UiLight.Ink, CustomMinimumSize = new Vector2(0f, 8f), MouseFilter = MouseFilterEnum.Ignore };
        _fill = new ColorRect { Name = "Fill", Color = UiLight.Paper, AnchorBottom = 1f, MouseFilter = MouseFilterEnum.Ignore };
        _bar.AddChild(_fill);
        _text.AddChild(_bar);
        var state = new HBoxContainer { Name = "State" };
        _text.AddChild(state);
        _state = UiLight.Trimmed(UiLight.Label("ItemState", string.Empty, 18, UiLight.Text, UiLight.Semi));
        _count = UiLight.Label("ItemCount", string.Empty, 18, UiLight.Text, UiLight.Semi);
        state.AddChild(_state);
        state.AddChild(_count);
        Colour = new ColorPickerButton { Name = "OwnColour", EditAlpha = false, Visible = false, TooltipText = "Pick a colour", AccessibilityName = "Pick a colour" };
        LightSkin.PartPopup(Colour);
        ColorPicker field = Colour.GetPicker();
        (field.ColorModesVisible, field.PresetsVisible, field.EditIntensity) = (false, false, false);
        _text.AddChild(Colour);
    }

    public CosmeticPreview Preview { get; }

    /// <summary>Picks the colour of an own-colour finish. Hidden for every other one.</summary>
    public ColorPickerButton Colour { get; }

    /// <summary>Names may take two lines, which are always kept free: the model does not move from one name to the next.</summary>
    public bool LongNames
    {
        get => _name.MaxLinesVisible == 2;
        init
        {
            if (!value) return;
            _name.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
            _name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _name.MaxLinesVisible = 2;
            _name.VerticalAlignment = VerticalAlignment.Top;
            _name.AddThemeConstantOverride("line_spacing", -6);
        }
    }

    /// <param name="count">"12 of 50", or empty where there is nothing to count: the bar goes with it.</param>
    public void Set(string name, string how, string state, string count = "", float fraction = 0f)
    {
        _name.Text = _name.TooltipText = name;
        _how.Text = how;
        _state.Text = state;
        _count.Text = count;
        _bar.Visible = count.Length > 0;
        _fill.AnchorRight = Math.Clamp(fraction, 0f, 1f);
    }

    /// <summary>Names what the model wears, under it, and which of several it is.</summary>
    public void Wears(string name, string which)
    {
        _worn.Visible = name.Length > 0;
        _wears.Text = _wears.TooltipText = name;
        _which.Text = which;
    }

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        CustomMinimumSize = new Vector2(compact ? 252f : medium ? 380f : 500f, 0f);
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _margin.AddThemeConstantOverride(side, compact ? 12 : medium ? 16 : 26);
        _text.AddThemeConstantOverride("separation", compact ? 5 : 10);
        Colour.CustomMinimumSize = new Vector2(0f, compact ? 30f : 44f);
        int name = compact ? 19 : medium ? 24 : 30;
        _name.AddThemeFontSizeOverride("font_size", name);
        int words = compact ? 14 : medium ? 16 : 19;
        foreach (Label label in new[] { _how, _state, _count, _wears, _which }) label.AddThemeFontSizeOverride("font_size", words);
        _wears.AddThemeStyleboxOverride("normal", UiLight.Fill(Colors.Transparent, compact ? 12f : 16f, compact ? 6f : 10f));
        _which.AddThemeStyleboxOverride("normal", UiLight.Fill(Colors.Transparent, compact ? 12f : 16f, compact ? 6f : 10f));
        _how.AddThemeConstantOverride("line_spacing", -3);
        // Room for the longest words, so that the model does not move from one finish to the next.
        _how.CustomMinimumSize = new Vector2(0f, words * (compact ? 5f : 3.2f));
        if (LongNames) _name.CustomMinimumSize = new Vector2(0f, (_name.GetThemeFont("font").GetHeight(name) - 6f) * 2f);
    }
}

/// <summary>The keys of an "In the light" page along its bottom, with Back at the end.</summary>
public partial class LightKeys : PanelContainer
{
    private readonly System.Collections.Generic.List<(Label Cap, string Keyboard, string Pad, Label Text)> _keys = [];

    public LightKeys() : this(static () => { }) { }

    /// <param name="keys">A key, the controller's button for it (empty where it has none) and what it does.</param>
    public LightKeys(Action back, params (string Keyboard, string Pad, string Text)[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        Name = "Keys";
        AnchorRight = AnchorTop = AnchorBottom = 1f;
        GrowVertical = GrowDirection.Begin;
        var line = new HBoxContainer { Name = "Line", Alignment = BoxContainer.AlignmentMode.End };
        line.AddThemeConstantOverride("separation", 9);
        AddChild(line);
        foreach ((string keyboard, string pad, string text) in keys)
        {
            Label cap = UiLight.KeyCap(keyboard), label = UiLight.Label("Text", text + "  ", 16, UiLight.Note);
            line.AddChild(cap);
            line.AddChild(label);
            _keys.Add((cap, keyboard, pad, label));
        }

        Label escape = UiLight.KeyCap("Esc");
        line.AddChild(escape);
        _keys.Add((escape, "Esc", "B", UiLight.Label("Text", string.Empty, 16, UiLight.Note)));
        BackButton = new LightButton("Back", back) { Text = "Back", Padding = 9f };
        BackButton.AddThemeFontSizeOverride("font_size", 16);
        BackButton.Relight();
        line.AddChild(BackButton);
    }

    public LightButton BackButton { get; }

    /// <summary>Hides the hint for a key that does nothing at the moment.</summary>
    public string Unused { get; set; } = string.Empty;

    public override void _ExitTree()
    {
        // The last key's empty words are on no line.
        if (_keys.Count > 0 && _keys[^1].Text is { } loose && loose.GetParent() is null) loose.QueueFree();
    }

    /// <summary>Says something else about a key, for a page whose parts use it differently.</summary>
    public void Rename(string keyboard, string text)
    {
        foreach ((_, string key, _, Label label) in _keys)
            if (key == keyboard && label.Text != text + "  ") label.Text = text + "  ";
    }

    public void ShowKeys(bool pad)
    {
        foreach ((Label cap, string keyboard, string padKey, Label text) in _keys)
        {
            string key = keyboard == Unused ? string.Empty : pad ? padKey : keyboard;
            if (key.Length > 0 && cap.Text != key) cap.Text = key;
            cap.Visible = text.Visible = key.Length > 0;
        }
    }

    public float Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact;
        float foot = compact ? 40f : 56f;
        OffsetTop = -foot;
        AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, UiLight.Edge(compact, GetParentControl()?.Size ?? Vector2.Zero) - 9f));
        return foot;
    }
}
