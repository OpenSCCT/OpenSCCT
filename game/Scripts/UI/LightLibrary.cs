using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// What the "In the light" pages behind the main menu's small links share (Demos, Maps and content): the bar, a heading with
/// the page's parts, the keys and the focus. The Career pages have <see cref="LightCareerFrame"/>.
/// </summary>
internal sealed class LightLibraryFrame
{
    private readonly MenuPage _page;
    private readonly Control _canvas;
    private readonly Action _enter;
    private readonly LightTopBar _bar;
    private readonly VBoxContainer _main;
    private readonly HBoxContainer _head = new() { Name = "PageHead" };
    private readonly Label _heading;
    private readonly List<LightButton> _parts = [];
    private readonly MenuDashboardService _data;
    private readonly IDisposable _watch;
    private Control? _last;
    private int _current;
    private float _edge;
    private bool _pad;

    /// <param name="parts">The page's parts beside the heading, each with what a press does.</param>
    /// <param name="enter">Gives the focus to the page's first choice.</param>
    public LightLibraryFrame(MenuPage page, Control canvas, string heading, (string Name, string Text, Action Open)[] parts, Action enter, params (string Keyboard, string Pad, string Text)[] keys)
    {
        _page = page;
        _canvas = canvas;
        _enter = enter;
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base };
        ground.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        canvas.AddChild(ground);
        _bar = new LightTopBar(LightTab.Home, Leave);
        canvas.AddChild(_bar);
        _data = MenuDashboardService.Get(page.GetTree());
        _data.Changed += OnData;
        _watch = _data.Watch();
        OnData();
        _main = new VBoxContainer { Name = "PageMain", AnchorRight = 1f, AnchorBottom = 1f };
        canvas.AddChild(_main);
        _heading = UiLight.Trimmed(UiLight.Label("PageHeading", heading, 38, UiLight.Text, UiLight.Wide));
        _head.AddChild(_heading);
        foreach ((string name, string text, Action open) in parts)
        {
            var part = new LightButton(name, open, UiLight.Slate) { Text = text, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            _parts.Add(part);
            _head.AddChild(part);
        }

        _main.AddChild(_head);
        Keys = new LightKeys(Leave, keys);
        canvas.AddChild(Keys);
        Show(0);
    }

    public LightKeys Keys { get; }

    public PlayRowSize? Size { get; private set; }

    /// <summary>The button of the part that is shown.</summary>
    public LightButton Current => _parts[_current];

    /// <summary>The page's own groups for Tab go between the heading and the keys. Hidden ones are passed over.</summary>
    public Func<IEnumerable<(Control Entry, Control[] Parts)>> Groups { get; set; } = static () => [];

    /// <summary>The long list and its lines, for Page Up and Page Down.</summary>
    public Func<(ScrollContainer Scroll, IReadOnlyList<Control> Rows)?> List { get; set; } = static () => null;

    /// <summary>The column of filters and settings at the left.</summary>
    public Control? Column { get; set; }

    public void Show(int part)
    {
        _current = part;
        for (int i = 0; i < _parts.Count; i++) _parts[i].Mark(i == part ? LightEdge.Bottom : LightEdge.None);
    }

    public void Add(Control body)
    {
        body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _main.AddChild(body);
    }

    /// <summary>Fits the frame to the window. True when the page has to fit its own parts too.</summary>
    public bool Fit(Vector2 layout)
    {
        PlayRowSize size = LightSheet.SizeOf(layout);
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        float edge = UiLight.Edge(compact, layout);
        _bar.Fit(compact, edge, layout.X);
        if (Size == size && Mathf.IsEqualApprox(_edge, edge)) return false;
        Size = size;
        _edge = edge;
        float foot = Keys.Fit(size), gap = compact ? 12f : medium ? 18f : 28f;
        _main.OffsetLeft = edge;
        _main.OffsetRight = -edge;
        _main.OffsetTop = (compact ? 56f : 72f) + gap;
        _main.OffsetBottom = -foot - gap;
        _main.AddThemeConstantOverride("separation", compact ? 8 : medium ? 14 : 20);
        _head.AddThemeConstantOverride("separation", compact ? 4 : 6);
        _heading.AddThemeFontSizeOverride("font_size", compact ? 23 : medium ? 32 : 40);
        foreach (LightButton part in _parts)
        {
            part.CustomMinimumSize = new Vector2(0f, compact ? 34f : 48f);
            part.Padding = compact ? 12f : 20f;
            part.AddThemeFontSizeOverride("font_size", compact ? 15 : 19);
            part.Relight();
        }

        return true;
    }

    /// <summary>Shows the keys of the device in use and keeps the focus on the page.</summary>
    public void Process()
    {
        Keys.ShowKeys(_pad && SettingsStore.Current.Pad.Enabled);
        if (!_page.IsVisibleInTree() || _page.GetChildren().Concat(_canvas.GetChildren()).Any(c => c is ConfirmBox && !c.IsQueuedForDeletion())) return;
        if (_page.GetViewport().GuiGetFocusOwner() is { } focus && focus.IsVisibleInTree())
        {
            if (_canvas.IsAncestorOf(focus)) _last = focus;
        }
        else if (_last is { } last && GodotObject.IsInstanceValid(last) && last.IsVisibleInTree()) last.GrabFocus();
        else _enter();
    }

    /// <summary>Tab goes from group to group, Page Up and Page Down through the list. Up past the top row goes to the page's parts.</summary>
    public void Input(InputEvent input)
    {
        _pad = LightTopBar.FromPad(input, _pad);
        if (!_page.IsVisibleInTree() || input is not InputEventKey { Pressed: true } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        if (_page.GetViewport().GuiGetFocusOwner() is not { } focus || !new Control[] { _main, Keys, _bar }.Any(c => c.IsAncestorOf(focus))) return;
        if (key.Keycode == Key.Tab)
        {
            UiLight.NextGroup(
            [
                (Current, [_head]), .. Groups().Where(g => g.Entry.IsVisibleInTree()), (Keys.BackButton, [Keys]), ((Control)_bar.FindChild("TabHome", true, false), [_bar]),
            ], focus, key.ShiftPressed).GrabFocus();
        }
        else if (Beside(focus, key.Keycode) is { } next) next.GrabFocus();
        else if (key.Keycode == Key.Up && _main.IsAncestorOf(focus) && !_head.IsAncestorOf(focus) &&
            (focus.FindValidFocusNeighbor(Side.Top) is not { } above || above == focus || !_main.IsAncestorOf(above))) Current.GrabFocus();
        else if (key.Keycode is not (Key.Pageup or Key.Pagedown) || !Turn(focus, key.Keycode == Key.Pagedown ? 1 : -1)) return;
        _page.GetViewport().SetInputAsHandled();
    }

    /// <summary>
    /// The next choice of the column at the left. Its filters scroll and its settings stand far below them, which the
    /// arrows do not cross by themselves.
    /// </summary>
    private Control? Beside(Control focus, Key key)
    {
        if (key is not (Key.Up or Key.Down or Key.Left or Key.Right) || Column is not { } column || !column.IsAncestorOf(focus)) return null;
        Rect2 here = focus.GetGlobalRect();
        Control[] all = [.. column.FindChildren("*", nameof(Button), true, false).OfType<LightButton>().Where(b => b != focus && b.IsVisibleInTree() && !b.Disabled && b.FocusMode == Control.FocusModeEnum.All)];
        return key switch
        {
            Key.Down => all.Where(b => b.GetGlobalRect().Position.Y >= here.End.Y - 1f).OrderBy(b => MathF.Round(b.GetGlobalRect().Position.Y)).ThenBy(b => Off(b)).FirstOrDefault(),
            Key.Up => all.Where(b => b.GetGlobalRect().End.Y <= here.Position.Y + 1f).OrderByDescending(b => MathF.Round(b.GetGlobalRect().Position.Y)).ThenBy(b => Off(b)).FirstOrDefault(),
            Key.Right => Level(b => b.Position.X >= here.End.X - 1f),
            _ => Level(b => b.End.X <= here.Position.X + 1f),
        };

        float Off(Control other) => Math.Abs(other.GetGlobalRect().Position.X - here.Position.X);

        Control? Level(Func<Rect2, bool> side) => all.FirstOrDefault(b => side(b.GetGlobalRect()) && Math.Abs(b.GetGlobalRect().Position.Y - here.Position.Y) < 4f);
    }

    private bool Turn(Control focus, int direction)
    {
        if (List() is not { } list || list.Rows.Count == 0) return false;
        int at = -1;
        for (int i = 0; i < list.Rows.Count; i++)
            if (list.Rows[i] == focus) at = i;
        if (at < 0) return false;
        int lines = Math.Max(1, (int)(list.Scroll.Size.Y / (list.Rows[at].Size.Y + 4f)) - 1);
        list.Rows[Math.Clamp(at + (direction * lines), 0, list.Rows.Count - 1)].GrabFocus();
        return true;
    }

    public void Escape(InputEvent input)
    {
        if (!_page.IsVisibleInTree() || _page.IsQueuedForDeletion() || input is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        _page.GetViewport().SetInputAsHandled();
        Leave();
    }

    public void Release()
    {
        _data.Changed -= OnData;
        _watch.Dispose();
    }

    private void Leave() => FrontEnd.ShowMainMenu(_page.GetTree());

    private void OnData() => _bar.Show(_data);
}

/// <summary>
/// One line of a library: a map's picture, its name over a note, and its state over a detail. Keys and a click choose it,
/// Enter and a double-click open it. A pointer that only crosses it changes nothing.
/// </summary>
public partial class LightLibraryRow : LightButton
{
    private readonly TextureRect? _picture;
    private readonly PanelContainer? _frame;
    private readonly HBoxContainer _line = new() { Name = "Line", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _title, _note, _state, _detail;
    private readonly LightBar _bar = new("RowProgress", UiLight.Paper) { AnchorTop = 1f, AnchorRight = 1f, AnchorBottom = 1f, OffsetTop = -4f, CustomMinimumSize = Vector2.Zero, Visible = false };
    private readonly Action _chosen, _open;
    private bool _hovering, _mouse, _double;

    public LightLibraryRow() : this("LightLibraryRow", string.Empty, static () => { }, static () => { }) { }

    /// <param name="key">What the row stands for.</param>
    public LightLibraryRow(string name, string key, Action chosen, Action open, bool picture = true) : base(name, static () => { }, UiLight.Slate)
    {
        Key = key;
        _chosen = chosen;
        _open = open;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _line.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_line);
        if (picture)
        {
            _frame = new PanelContainer { Name = "Frame", MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };
            _frame.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Ink));
            _picture = new TextureRect
            {
                Name = "Picture",
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                TextureFilter = TextureFilterEnum.LinearWithMipmaps,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            _frame.AddChild(_picture);
            _line.AddChild(_frame);
        }

        VBoxContainer names = Stack("Names"), end = Stack("End");
        names.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _title = UiLight.Trimmed(UiLight.Label("Title", string.Empty, 19, UiLight.Text, UiLight.Semi));
        _note = UiLight.Trimmed(UiLight.Label("Note", string.Empty, 16, UiLight.Dim));
        names.AddChild(_title);
        names.AddChild(_note);
        _state = UiLight.Label("State", string.Empty, 18, UiLight.Text, UiLight.Semi);
        _detail = UiLight.Label("Detail", string.Empty, 16, UiLight.Dim);
        end.AddChild(_state);
        end.AddChild(_detail);
        AddChild(_bar);
        FocusEntered += () =>
        {
            if (!_hovering) _chosen();
        };
        Pressed += () =>
        {
            bool only = _mouse && !_double;
            _mouse = _double = false;
            _chosen();
            if (!only) _open();
        };
        Relit = lit =>
        {
            foreach (Label label in new[] { _title, _state }) label.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
            foreach (Label label in new[] { _note, _detail }) label.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Dim);
            _bar.Lit(lit);
        };
        Relight();

        VBoxContainer Stack(string stack)
        {
            var column = new VBoxContainer { Name = stack, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
            column.AddThemeConstantOverride("separation", -3);
            _line.AddChild(column);
            return column;
        }
    }

    public string Key { get; }

    public string Title => _title.Text;

    public string State => _state.Text;

    /// <summary>A map without a picture keeps the dark frame.</summary>
    public void Load(Texture2D? picture)
    {
        if (_picture is not null) _picture.Texture = picture;
    }

    /// <param name="progress">How far a download is, or null without one.</param>
    public void Set(string title, string note, string state, string detail, float? progress = null)
    {
        _title.Text = TooltipText = title;
        _note.Text = note;
        _state.Text = state;
        _detail.Text = detail;
        _state.Visible = state.Length > 0;
        _detail.Visible = detail.Length > 0;
        _bar.Visible = progress is not null;
        _bar.Value = progress ?? 0f;
        AccessibilityName = string.Join(", ", new[] { title, note, state, detail }.Where(t => t.Length > 0));
    }

    protected override void Hovered()
    {
        _hovering = true;
        GrabFocus();
        _hovering = false;
    }

    public override void _GuiInput(InputEvent @event)
    {
        base._GuiInput(@event);
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click)
        {
            _mouse = true;
            _double = click.DoubleClick;
        }
        else if (@event is InputEventKey or InputEventJoypadButton) _mouse = _double = false;
    }

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        CustomMinimumSize = new Vector2(0f, compact ? 50f : medium ? 60f : 72f);
        _line.AddThemeConstantOverride("separation", compact ? 8 : 16);
        _line.OffsetLeft = _frame is null ? compact ? 10f : 20f : 0f;
        _line.OffsetRight = compact ? -10f : -20f;
        if (_frame is not null) _frame.CustomMinimumSize = new Vector2(compact ? 44f : medium ? 58f : 88f, 0f);
        ((Control)_state.GetParent()).CustomMinimumSize = new Vector2(compact ? 84f : medium ? 108f : 126f, 0f);
        _title.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 19);
        _state.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
        foreach (Label label in new[] { _note, _detail }) label.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 14 : 16);
        Relight();
    }
}

/// <summary>The chosen line of a library at the right: its picture, what is known about it and what can be done with it.</summary>
public partial class LightDetailPanel : PanelContainer
{
    private const int MostFacts = 7;
    private const int MostInLine = 6;

    /// <summary>A lower picture is only a strip.</summary>
    private const float LeastPicture = 56f;

    private readonly PanelContainer _stage = new() { Name = "Stage", SizeFlagsVertical = SizeFlags.ExpandFill, ClipContents = true };
    private readonly TextureRect _picture;
    private readonly MarginContainer _margin = new() { Name = "Margin" };
    private readonly VBoxContainer _inside = new() { Name = "Inside" }, _text = new() { Name = "Text", SizeFlagsHorizontal = SizeFlags.ExpandFill }, _buttons = new() { Name = "Buttons" };
    private readonly LightScroll _scroll;
    private readonly Label _title, _state, _note, _noPicture;
    private readonly LightBar _bar = new("PanelProgress", UiLight.Paper) { Visible = false };
    private readonly List<(HBoxContainer Line, Label Caption, Label Value)> _facts = [];
    private readonly HBoxContainer _teams = new() { Name = "Teams", Visible = false };
    private readonly List<HBoxContainer> _rows = [];
    private readonly List<LightButton> _actions = [];
    private (string Name, int Team)[] _players = [];
    private PlayRowSize? _size;
    private int _names;
    private bool _pictured;

    public LightDetailPanel() : this("DetailPanel") { }

    public LightDetailPanel(string name)
    {
        Name = name;
        AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        var column = new VBoxContainer { Name = "Column" };
        column.AddThemeConstantOverride("separation", 0);
        AddChild(column);
        _stage.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Ink));
        column.AddChild(_stage);
        _picture = new TextureRect
        {
            Name = "Picture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _stage.AddChild(_picture);
        _noPicture = UiLight.Label("NoPicture", string.Empty, 16, UiLight.Dim);
        _noPicture.HorizontalAlignment = HorizontalAlignment.Center;
        _noPicture.VerticalAlignment = VerticalAlignment.Center;
        _noPicture.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _stage.AddChild(_noPicture);
        column.AddChild(_margin);
        _margin.AddChild(_inside);
        _scroll = new LightScroll("TextScroll", _text);
        _inside.AddChild(_scroll);
        _inside.AddChild(_buttons);
        _title = Wrapped(UiLight.Label("PanelTitle", string.Empty, 28, UiLight.Text, UiLight.Bold), 2);
        _text.AddChild(_title);
        _state = Wrapped(UiLight.Label("PanelState", string.Empty, 18, UiLight.Text, UiLight.Semi), 2);
        _text.AddChild(_state);
        _text.AddChild(_bar);
        for (int i = 0; i < MostFacts; i++)
        {
            var line = new HBoxContainer { Name = "Fact" + i, Visible = false };
            Label caption = UiLight.Label("Caption", string.Empty, 18, UiLight.Dim), value = Wrapped(UiLight.Label("Value", string.Empty, 18, UiLight.Text), 2);
            caption.SizeFlagsVertical = SizeFlags.ShrinkBegin;
            value.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            line.AddChild(caption);
            line.AddChild(value);
            _facts.Add((line, caption, value));
            _text.AddChild(line);
        }

        _text.AddChild(_teams);
        _note = UiLight.Label("PanelNote", string.Empty, 16, UiLight.Note);
        _note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.AddChild(_note);
        foreach (Label label in new[] { _title, _note }.Concat(_facts.Select(f => f.Value))) label.AddThemeConstantOverride("line_spacing", 0);

        static Label Wrapped(Label label, int lines)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.MaxLinesVisible = lines;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.MouseFilter = MouseFilterEnum.Pass;
            return label;
        }
    }

    /// <summary>The first action that can be used now, for Tab.</summary>
    public LightButton? Entry => _actions.FirstOrDefault(b => b.Visible);

    /// <summary>Adds a button. Those of one row share its width.</summary>
    public LightButton Add(int row, string name, string text, Action pressed)
    {
        while (_rows.Count <= row)
        {
            var line = new HBoxContainer { Name = "Actions" + _rows.Count };
            _rows.Add(line);
            _buttons.AddChild(line);
        }

        var button = new LightButton(name, pressed, UiLight.Line) { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _actions.Add(button);
        _rows[row].AddChild(button);
        return button;
    }

    /// <param name="noPicture">Said in the picture's place where there is none. Null leaves the place out.</param>
    /// <param name="facts">Empty values are left out.</param>
    public void Show(string title, string state, Texture2D? picture, string? noPicture, IReadOnlyList<(string Caption, string Value)> facts, string note)
    {
        ArgumentNullException.ThrowIfNull(facts);
        _pictured = picture is not null || noPicture is not null;
        _picture.Texture = picture;
        _noPicture.Text = picture is null ? noPicture ?? string.Empty : string.Empty;
        _title.Text = _title.TooltipText = title;
        _state.Text = state;
        _state.Visible = state.Length > 0;
        (string Caption, string Value)[] known = [.. facts.Where(f => f.Value.Length > 0)];
        for (int i = 0; i < _facts.Count; i++)
        {
            (HBoxContainer line, Label caption, Label value) = _facts[i];
            line.Visible = i < known.Length;
            if (i >= known.Length) continue;
            caption.Text = known[i].Caption;
            value.Text = value.TooltipText = known[i].Value;
            value.MaxLinesVisible = 3;
        }

        _note.Text = note;
        _note.Visible = note.Length > 0;
        _players = [];
        ShowPlayers();
    }

    /// <summary>Who is in it: by side where there is room, else in one line of the facts.</summary>
    public void Players((string Name, int Team)[] players)
    {
        _players = players.Length == 0 ? [("Not recorded", -1)] : players;
        ShowPlayers();
    }

    /// <summary>How far a download is, or null without one.</summary>
    public void Progress(string state, float? value)
    {
        if (_state.Text != state) _state.Text = state;
        _state.Visible = state.Length > 0;
        _bar.Visible = value is not null;
        _bar.Value = value ?? 0f;
    }

    /// <summary>
    /// Changes the buttons. When the one with the focus goes away, the next takes the focus. Right goes from the chosen row
    /// to the first button. Left goes back to that row, not to another one that is level with the button.
    /// </summary>
    public void Offer(Action change, Control? otherwise)
    {
        ArgumentNullException.ThrowIfNull(change);
        LightButton? had = _actions.FirstOrDefault(b => b.HasFocus());
        change();
        foreach (HBoxContainer row in _rows) row.Visible = row.GetChildren().OfType<Control>().Any(c => c.Visible);
        if (had is { Visible: false }) (Entry ?? otherwise)?.GrabFocus();
        if (otherwise is null || !IsInsideTree() || !otherwise.IsInsideTree()) return;
        otherwise.FocusNeighborRight = Entry is { } entry ? otherwise.GetPathTo(entry) : new NodePath();
        foreach (HBoxContainer row in _rows)
            if (row.GetChildren().OfType<LightButton>().FirstOrDefault(b => b.Visible) is { } first) first.FocusNeighborLeft = first.GetPathTo(otherwise);
    }

    /// <summary>The words get the height they need, the picture what is left of it. Words that need more than there is scroll.</summary>
    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        float around = _margin.GetThemeConstant("margin_top") + _margin.GetThemeConstant("margin_bottom") + _inside.GetThemeConstant("separation") + _buttons.GetCombinedMinimumSize().Y;
        float room = Math.Max(0f, Size.Y - around), words = MathF.Ceiling(_text.GetCombinedMinimumSize().Y);
        bool picture = _pictured && room - words >= LeastPicture;
        if (_stage.Visible != picture) _stage.Visible = picture;
        // A place without a picture stays small. A real one takes all the room that is left.
        bool empty = _picture.Texture is null;
        var place = new Vector2(0f, empty && picture ? Math.Min(room - words, 150f) : 0f);
        if (_stage.CustomMinimumSize != place) _stage.CustomMinimumSize = place;
        SizeFlags stage = empty ? SizeFlags.Fill : SizeFlags.ExpandFill;
        if (_stage.SizeFlagsVertical != stage) _stage.SizeFlagsVertical = stage;
        SizeFlags fill = picture && !empty ? SizeFlags.Fill : SizeFlags.ExpandFill;
        if (_margin.SizeFlagsVertical != fill) _margin.SizeFlagsVertical = fill;
        var least = new Vector2(0f, Math.Min(words, room));
        if (_scroll.CustomMinimumSize != least) _scroll.CustomMinimumSize = least;
    }

    private void ShowPlayers()
    {
        foreach (Node old in _teams.GetChildren())
        {
            _teams.RemoveChild(old);
            old.QueueFree();
        }

        _teams.Visible = false;
        (HBoxContainer line, Label caption, Label value) = _facts[^1];
        line.Visible = false;
        if (_players.Length == 0 || _size is not { } size) return;
        if (_names == 0 || _players.Any(p => p.Team is not (0 or 1)))
        {
            line.Visible = true;
            caption.Text = "Players";
            int first = _players.Length > MostInLine ? MostInLine - 1 : _players.Length;
            value.Text = string.Join(", ", _players.Take(first).Select(p => p.Name)) +
                (first < _players.Length ? string.Create(CultureInfo.InvariantCulture, $" and {_players.Length - first} more") : string.Empty);
            value.TooltipText = string.Join(", ", _players.Select(p => p.Name));
            value.MaxLinesVisible = size == PlayRowSize.Compact ? 6 : 4;
            return;
        }

        _teams.Visible = true;
        int letters = size == PlayRowSize.Medium ? 15 : 17;
        foreach (int team in new[] { 0, 1 })
        {
            string[] names = [.. _players.Where(p => p.Team == team).Select(p => p.Name)];
            var column = new VBoxContainer { Name = team == 0 ? "Spies" : "Mercs", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 0);
            _teams.AddChild(column);
            column.AddChild(UiLight.Label("Side", team == 0 ? "Spies" : "Mercs", letters, team == 0 ? UiLight.Spy : UiLight.Merc, UiLight.Bold));
            // The last line says how many more there are.
            int shown = names.Length > _names ? _names - 1 : names.Length;
            foreach (string name in names.Take(shown))
            {
                Label player = UiLight.Trimmed(UiLight.Label("Player", name, letters, UiLight.Note));
                player.TooltipText = name;
                column.AddChild(player);
            }

            if (names.Length <= shown) continue;
            Label more = UiLight.Label("More", string.Create(CultureInfo.InvariantCulture, $"and {names.Length - shown} more"), letters, UiLight.Dim);
            more.TooltipText = string.Join("\n", names.Skip(shown));
            more.MouseFilter = MouseFilterEnum.Pass;
            column.AddChild(more);
        }
    }

    public void Fit(PlayRowSize size, float height)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        int names = compact || height < 790f ? 0 : medium ? 3 : 5;
        if (_size == size && _names == names) return;
        _size = size;
        _names = names;
        CustomMinimumSize = new Vector2(compact ? 216f : medium ? 344f : 460f, 0f);
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _margin.AddThemeConstantOverride(side, compact ? 12 : medium ? 16 : 24);
        _text.AddThemeConstantOverride("separation", compact ? 3 : medium ? 5 : 8);
        _buttons.AddThemeConstantOverride("separation", compact ? 4 : 8);
        _inside.AddThemeConstantOverride("separation", compact ? 8 : 12);
        _teams.AddThemeConstantOverride("separation", medium ? 18 : 30);
        _title.AddThemeFontSizeOverride("font_size", compact ? 18 : medium ? 24 : 28);
        _state.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
        foreach (Label label in new[] { _note, _noPicture }) label.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 16);
        foreach ((_, Label caption, Label value) in _facts)
        {
            foreach (Label label in new[] { caption, value })
            {
                label.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
            }

            caption.CustomMinimumSize = new Vector2(compact ? 54f : 84f, 0f);
        }

        foreach (HBoxContainer row in _rows) row.AddThemeConstantOverride("separation", compact ? 6 : 10);
        foreach (LightButton button in _actions)
        {
            LightCareerFrame.FitButton(button, compact);
            button.Padding = compact ? 4f : 10f;
            button.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
            button.Relight();
        }

        ShowPlayers();
    }
}
