using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The frame of an "In the light" window over a dimmed page. The dialog adds it as its first child. It waits while
/// anything the dialog opened lies over it.
/// </summary>
public partial class LightWindow : Control
{
    private static readonly string[] Edges = ["margin_left", "margin_right", "margin_top", "margin_bottom"];

    private readonly Vector2 _preferred;
    private readonly Control _canvas = new() { Name = "Canvas", MouseFilter = MouseFilterEnum.Ignore, OversamplingWithScale = OversamplingWithScaleEnum.Enabled };
    private readonly CenterContainer _centre = new() { Name = "Centre", MouseFilter = MouseFilterEnum.Ignore };
    private readonly PanelContainer _panel = new() { Name = "Panel" }, _foot = new() { Name = "Foot" };
    private readonly MarginContainer _margin = new() { Name = "Margin", SizeFlagsVertical = SizeFlags.ExpandFill };
    private readonly VBoxContainer _column = new() { Name = "Column" };
    private readonly HBoxContainer _keyLine = new() { Name = "Keys", SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly HFlowContainer _headButtons = new() { Name = "HeadButtons", Alignment = FlowContainer.AlignmentMode.End, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly HBoxContainer _footButtons = new() { Name = "FootButtons" };
    private readonly Label _heading;
    private readonly List<(Label Cap, string Keyboard, string Pad, Label Text)> _keys = [];
    private readonly List<(Control Behind, FocusBehaviorRecursiveEnum Before)> _behind = [];
    private LightButton? _main;
    private Control? _before, _last;
    private bool _pad, _released;

    public LightWindow() : this("Window", Vector2.Zero) { }

    /// <param name="preferred">The panel's size if it fits the window. A height of 0 fits the content.</param>
    public LightWindow(string heading, Vector2 preferred)
    {
        _preferred = preferred;
        Name = "LightWindow";
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var dim = new ColorRect { Name = "Dim", Color = UiLight.Ink with { A = 0.78f }, MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        AddChild(_canvas);
        _centre.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _canvas.AddChild(_centre);
        _panel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        _centre.AddChild(_panel);
        var all = new VBoxContainer { Name = "All" };
        all.AddThemeConstantOverride("separation", 0);
        _panel.AddChild(all);
        all.AddChild(_margin);
        _margin.AddChild(_column);
        Head = new HBoxContainer { Name = "Head" };
        Head.AddThemeConstantOverride("separation", 16);
        _column.AddChild(Head);
        _heading = UiLight.Label("Title", heading, 34, UiLight.Text, UiLight.Wide);
        Head.AddChild(_heading);
        Head.AddChild(_headButtons);
        About = Words("About", UiLight.Note);
        About.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _column.AddChild(About);
        Body = new VBoxContainer { Name = "Body", SizeFlagsVertical = SizeFlags.ExpandFill };
        _column.AddChild(Body);
        Status = Words("Status", UiLight.Text);
        Status.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Line, 12f, 6f));
        Status.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _column.AddChild(Status);
        all.AddChild(_foot);
        var line = new HBoxContainer { Name = "Line" };
        _foot.AddChild(line);
        line.AddChild(_keyLine);
        line.AddChild(_footButtons);
        foreach ((string keyboard, string pad, string text) in new[] { ("Enter", "A", "Select"), ("Tab", string.Empty, "Next group"), ("Esc", "B", "Back") })
        {
            Label cap = UiLight.KeyCap(keyboard), label = UiLight.Label("Text", text, 16, UiLight.Note);
            _keyLine.AddChild(cap);
            _keyLine.AddChild(label);
            _keys.Add((cap, keyboard, pad, label));
        }
    }

    public HBoxContainer Head { get; }

    /// <summary>The window's description. Hidden while empty.</summary>
    public Label About { get; }

    public VBoxContainer Body { get; }

    /// <summary>The latest result or error. Hidden while empty.</summary>
    public Label Status { get; }

    public PlayRowSize Room { get; private set; } = PlayRowSize.Wide;

    public bool Compact => Room == PlayRowSize.Compact;

    /// <summary>The content's Tab groups. The top and bottom buttons follow them.</summary>
    public Func<IEnumerable<(Control Entry, Control[] Parts)>> Groups { get; set; } = static () => [];

    /// <summary>Returns the item to focus when the focused one is gone.</summary>
    public Func<Control?> Home { get; set; } = static () => null;

    /// <summary>Runs when the window's size changed, to fit the content.</summary>
    public Action<PlayRowSize>? Fitted { get; set; }

    /// <summary>Scrolls with the up and down keys, for content that cannot take the focus.</summary>
    public ScrollContainer? Reading { get; set; }

    /// <summary>Whether another window or a question is over this one.</summary>
    public bool Covered
    {
        get
        {
            if (GetParent() is not { } owner) return false;
            return owner.GetChildren().Any(c => c != this && Covers(c)) ||
                (owner.GetParent() is { } page && page.GetChildren().Skip(owner.GetIndex() + 1).Any(Covers));

            static bool Covers(Node node) => !node.IsQueuedForDeletion() && node is Control { Visible: true } or CanvasLayer { Visible: true } or Window { Visible: true };
        }
    }

    /// <summary>Whether one of these windows is open on a page.</summary>
    public static bool IsOver(Node page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.GetChildren().Any(c => !c.IsQueuedForDeletion() && c.GetNodeOrNull("LightWindow") is LightWindow { _released: false });
    }

    /// <summary>Links two items with up and down. Godot's search does not find items out of view.</summary>
    public static void Link(Control above, Control below)
    {
        ArgumentNullException.ThrowIfNull(above);
        ArgumentNullException.ThrowIfNull(below);
        above.FocusNeighborBottom = above.GetPathTo(below);
        below.FocusNeighborTop = below.GetPathTo(above);
    }

    /// <summary>A full-width label that wraps.</summary>
    public static Label Words(string name, Color colour, int size = 17)
    {
        Label label = UiLight.Label(name, string.Empty, size, colour);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.AddThemeConstantOverride("line_spacing", -3);
        label.Visible = false;
        return label;
    }

    /// <summary>Sets a label's text and hides it while empty.</summary>
    public static void Write(Label label, string? text)
    {
        ArgumentNullException.ThrowIfNull(label);
        label.Text = text ?? string.Empty;
        label.Visible = label.Text.Length > 0;
    }

    /// <summary>Adds a button at the right of the heading, for the whole window.</summary>
    public LightButton HeadButton(string name, string text, Action pressed)
    {
        var button = new LightButton(name, pressed, UiLight.Line) { Text = text };
        _headButtons.AddChild(button);
        _headButtons.Visible = true;
        return button;
    }

    /// <summary>A button at the bottom right.</summary>
    /// <param name="main">Marks the window's main button.</param>
    public LightButton FootButton(string name, string text, Action pressed, bool main = false)
    {
        var button = new LightButton(name, pressed, UiLight.Line) { Text = text };
        if (main)
        {
            _main = button;
            if (UiLight.Bold is { } bold) button.AddThemeFontOverride("font", bold);
        }

        _footButtons.AddChild(button);
        return button;
    }

    public override void _Ready()
    {
        _before = GetViewport().GuiGetFocusOwner();
        if (GetParent() is { } owner && owner.GetParent() is { } page)
        {
            foreach (Control behind in page.GetChildren().OfType<Control>().Where(c => c != owner))
            {
                _behind.Add((behind, behind.FocusBehaviorRecursive));
                behind.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
            }
        }

        _headButtons.Visible = false;
        FitWindow(force: true);
    }

    public override void _ExitTree() => Release();

    /// <summary>Gives the page behind its focus back now so it can open another window in the same frame.</summary>
    public void Release()
    {
        if (_released) return;
        _released = true;
        foreach ((Control behind, FocusBehaviorRecursiveEnum before) in _behind)
            if (IsInstanceValid(behind)) behind.FocusBehaviorRecursive = before;
        _behind.Clear();
        if (_before is { } focus && IsInstanceValid(focus) && focus.IsVisibleInTree()) focus.GrabFocus();
    }

    // ---- size -------------------------------------------------------------------------------------------------------

    /// <summary>Sizes everything anew, once the content is in.</summary>
    public void Refit() => FitWindow(force: true);

    private void FitWindow(bool force = false)
    {
        // Scale with the pages under it on a big screen.
        float scale = Render.WindowPicture.PageScale(this, new Vector2(1600f, 900f));
        Vector2 room = Size / scale;
        if (_canvas.Scale.X != scale)
        {
            _canvas.Scale = new Vector2(scale, scale);
            _canvas.OversamplingWithScale = OversamplingWithScaleEnum.Disabled;
            _canvas.OversamplingWithScale = OversamplingWithScaleEnum.Enabled;
            MenuPage.RedrawSoon(_canvas);
        }

        if (_canvas.Size != room) _canvas.Size = room;
        PlayRowSize size = LightSheet.SizeOf(room);
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        float around = compact ? 24f : 48f;
        var panel = new Vector2(Math.Min(_preferred.X, room.X - around), Math.Min(_preferred.Y, room.Y - around));
        if (_panel.CustomMinimumSize != panel) _panel.CustomMinimumSize = panel;
        // Limit the line length on a wide panel.
        float inner = panel.X - (size == PlayRowSize.Compact ? 28f : medium ? 44f : 60f);
        foreach (Label words in new[] { About, Status })
        {
            float wide = Math.Min(inner, 800f);
            if (words.CustomMinimumSize.X != wide) words.CustomMinimumSize = new Vector2(wide, 0f);
        }

        if (Room == size && !force) return;
        Room = size;
        int side = compact ? 14 : medium ? 22 : 30, high = compact ? 10 : medium ? 16 : 24;
        foreach (string edge in Edges) _margin.AddThemeConstantOverride(edge, edge is "margin_top" or "margin_bottom" ? high : side);
        _column.AddThemeConstantOverride("separation", compact ? 8 : medium ? 12 : 16);
        Body.AddThemeConstantOverride("separation", compact ? 8 : 12);
        _heading.AddThemeFontSizeOverride("font_size", compact ? 21 : medium ? 28 : 34);
        About.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
        Status.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
        _headButtons.AddThemeConstantOverride("h_separation", compact ? 6 : 8);
        _headButtons.AddThemeConstantOverride("v_separation", 6);
        foreach (LightButton button in _headButtons.GetChildren().OfType<LightButton>()) Sized(button, compact ? 34f : medium ? 42f : 48f, compact ? 9f : 16f, compact ? 14 : 17);
        _foot.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, side, compact ? 6f : 10f));
        _footButtons.AddThemeConstantOverride("separation", compact ? 6 : 10);
        foreach (LightButton button in _footButtons.GetChildren().OfType<LightButton>())
            Sized(button, compact ? 38f : medium ? 46f : 54f, compact ? 14f : button == _main ? 34f : 24f, compact ? 15 : button == _main ? 20 : 18);
        _keyLine.AddThemeConstantOverride("separation", compact ? 6 : 9);
        foreach ((_, _, _, Label text) in _keys) text.AddThemeFontSizeOverride("font_size", compact ? 14 : 16);
        Fitted?.Invoke(size);
    }

    public static void Sized(LightButton button, float tall, float padding, int font)
    {
        ArgumentNullException.ThrowIfNull(button);
        button.CustomMinimumSize = new Vector2(0f, tall);
        button.Padding = padding;
        button.AddThemeFontSizeOverride("font_size", font);
        button.Relight();
    }

    // ---- keys and focus ---------------------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        FitWindow();
        bool pad = _pad && SettingsStore.Current.Pad.Enabled;
        foreach ((Label cap, string keyboard, string padKey, Label text) in _keys)
        {
            string key = pad ? padKey : keyboard;
            if (key.Length > 0 && cap.Text != key) cap.Text = key;
            cap.Visible = text.Visible = key.Length > 0;
        }

        if (_released || !IsVisibleInTree() || Covered) return;
        if (GetViewport().GuiGetFocusOwner() is { } focus && focus.IsVisibleInTree())
        {
            if (IsAncestorOf(focus)) _last = focus;
        }
        else if (_last is { } last && IsInstanceValid(last) && last.IsVisibleInTree() && last.FocusMode == FocusModeEnum.All) last.GrabFocus();
        else (Home() ?? _footButtons.GetChildren().OfType<Control>().FirstOrDefault())?.GrabFocus();
    }

    public override void _Input(InputEvent @event)
    {
        _pad = LightTopBar.FromPad(@event, _pad);
        if (_released || !IsVisibleInTree() || @event is not InputEventKey { Pressed: true } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        if (key.Keycode is not (Key.Tab or Key.Pageup or Key.Pagedown or Key.Up or Key.Down)) return;
        if (Covered || GetViewport().GuiGetFocusOwner() is not { } focus || !IsAncestorOf(focus)) return;
        if (key.Keycode == Key.Tab) UiLight.NextGroup(AllGroups(), focus, key.ShiftPressed).GrabFocus();
        else if (key.Keycode is Key.Up or Key.Down)
        {
            if (Reading is not { } text || !text.IsVisibleInTree() || !text.GetVScrollBar().Visible) return;
            int before = text.ScrollVertical;
            text.ScrollVertical += key.Keycode == Key.Up ? -48 : 48;
            // At the end of the text, the keys go on to the buttons.
            if (text.ScrollVertical == before) return;
        }
        else if (!Turn(focus, key.Keycode == Key.Pageup ? -1 : 1)) return;
        GetViewport().SetInputAsHandled();
    }

    private IEnumerable<(Control Entry, Control[] Parts)> AllGroups()
    {
        foreach (var group in Groups()) yield return group;
        if (Entry(_headButtons) is { } head) yield return (head, [_headButtons]);
        // The main button first, because most people want that one.
        if ((_main is { Disabled: false, Visible: true } ? _main : Entry(_footButtons)) is { } foot) yield return (foot, [_footButtons]);
    }

    /// <summary>The first enabled button of a group.</summary>
    public static Control? Entry(Control group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return group.FindChildren("*", nameof(Button), true, false).OfType<Button>().FirstOrDefault(b => b.IsVisibleInTree() && b.FocusMode == FocusModeEnum.All && !b.Disabled);
    }

    /// <summary>Page Up and Page Down: moves the focus by one list height, to the nearest item.</summary>
    private bool Turn(Control focus, int by)
    {
        if (Reading is { } text && text.IsVisibleInTree())
        {
            text.ScrollVertical += (int)(text.Size.Y * 0.9f) * by;
            return true;
        }

        if (focus is LineEdit || PadFocusPanes.PaneOf(focus) is not { } pane) return false;
        float from = focus.GetGlobalRect().GetCenter().Y, to = from + (pane.GetGlobalRect().Size.Y * 0.9f * by);
        pane.FindChildren("*", nameof(Control), true, false).OfType<Control>().Where(b => b is Button or Slider && b.IsVisibleInTree() && b.FocusMode == FocusModeEnum.All)
            .OrderBy(b => Math.Abs(b.GetGlobalRect().GetCenter().Y - to)).ThenBy(b => Math.Abs(b.GetGlobalRect().Position.X - focus.GetGlobalRect().Position.X)).FirstOrDefault()?.GrabFocus();
        return true;
    }
}

/// <summary>A row of a window: a name with a value or a note. Long text is whole in the tooltip.</summary>
public partial class LightOptionRow : LightButton
{
    private readonly MarginContainer _margin = new() { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer _line = new() { Name = "Line", MouseFilter = MouseFilterEnum.Ignore };
    private readonly TextureRect _icon;
    private readonly Label _caption, _note, _value;
    private bool _quiet, _compact;
    private string _explained = string.Empty;

    public LightOptionRow() : this("LightOptionRow", static () => { }) { }

    /// <param name="longValue">The value may be long instead of the name.</param>
    public LightOptionRow(string name, Action pressed, bool longValue = false) : base(name, pressed, UiLight.Base)
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _icon = new TextureRect
        {
            Name = "Icon", Visible = false, MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        };
        _caption = UiLight.Label("Caption", string.Empty, 18, UiLight.Text, UiLight.Semi);
        _note = UiLight.Trimmed(UiLight.Label("RowNote", string.Empty, 15, UiLight.Note));
        _value = UiLight.Label("Value", string.Empty, 18, UiLight.Note);
        _caption.VerticalAlignment = _value.VerticalAlignment = VerticalAlignment.Center;
        var words = new VBoxContainer { Name = "Words", Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        words.AddThemeConstantOverride("separation", -3);
        words.AddChild(_caption);
        words.AddChild(_note);
        if (longValue)
        {
            UiLight.Trimmed(_value);
            _value.HorizontalAlignment = HorizontalAlignment.Right;
        }
        else
        {
            UiLight.Trimmed(_caption);
            words.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        }

        _line.AddChild(_icon);
        _line.AddChild(words);
        _line.AddChild(_value);
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _margin.AddChild(_line);
        AddChild(_margin);
        Relit = Colour;
        Fit(compact: false);
    }

    public string Caption => _caption.Text;

    public string Note => _note.Text;

    public string Value => _value.Text;

    /// <param name="quiet">Uses the dim colour, for something off or unavailable.</param>
    public void Set(string caption, string value, string note = "", bool quiet = false, Texture2D? icon = null)
    {
        _caption.Text = caption;
        _value.Text = value;
        _value.Visible = value.Length > 0;
        _note.Text = note;
        _note.Visible = note.Length > 0;
        _icon.Texture = icon;
        _icon.Visible = icon is not null;
        _quiet = quiet;
        TooltipText = _explained.Length > 0 ? caption + "\n" + _explained : note.Length > 0 ? caption + "\n" + note : value.Length > 0 ? caption + ": " + value : caption;
        AccessibilityName = caption;
        AccessibilityDescription = (value + " " + (_explained.Length > 0 ? _explained : note)).Trim();
        Fit(_compact);
    }

    /// <summary>Describes the option in the tooltip and for a screen reader, when its name is not enough.</summary>
    public void Explain(string text)
    {
        _explained = text;
        Set(Caption, Value, Note, _quiet, _icon.Texture);
    }

    public void Fit(bool compact)
    {
        _compact = compact;
        CustomMinimumSize = new Vector2(0f, _note.Visible ? compact ? 44f : 58f : compact ? 34f : 44f);
        _line.AddThemeConstantOverride("separation", compact ? 8 : 12);
        _margin.AddThemeConstantOverride("margin_left", compact ? 10 : 14);
        _margin.AddThemeConstantOverride("margin_right", compact ? 10 : 14);
        _icon.CustomMinimumSize = compact ? new Vector2(20f, 20f) : new Vector2(28f, 28f);
        _caption.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
        _value.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
        _note.AddThemeFontSizeOverride("font_size", compact ? 13 : 15);
        Relight();
    }

    private void Colour(bool lit)
    {
        // The base constructor lights the button before this class has its labels.
        if (_value is null) return;
        Color rest = _quiet ? UiLight.Dim : UiLight.Text;
        _caption.AddThemeColorOverride("font_color", lit ? UiLight.Ink : rest);
        foreach (Label label in new[] { _note, _value }) label.AddThemeColorOverride("font_color", lit ? UiLight.Ink : _quiet ? UiLight.Dim : UiLight.Note);
    }
}
