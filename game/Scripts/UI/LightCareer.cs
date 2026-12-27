using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;

namespace OpenScctGame.UI;

/// <summary>The parts of the career, side by side over each of its pages.</summary>
public enum CareerPart { Overview, Achievements, Matches, Stats }

/// <summary>The heading of a career page and the way to the others.</summary>
public partial class LightCareerHead : HBoxContainer
{
    private readonly Label _heading;
    private readonly List<LightButton> _tabs = [];

    public LightCareerHead() : this(CareerPart.Overview, static _ => { }) { }

    public LightCareerHead(CareerPart current, Action<CareerPart> open) : this("Career",
        [nameof(CareerPart.Overview), nameof(CareerPart.Achievements), nameof(CareerPart.Matches), nameof(CareerPart.Stats)],
        ["Overview", "Achievements", "Match history", "All stats"], (int)current, at => open((CareerPart)at)) { }

    /// <summary>The heading of any place with parts. Its name comes before the names of its buttons.</summary>
    public LightCareerHead(string place, IReadOnlyList<string> parts, IReadOnlyList<string> texts, int current, Action<int> open)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(texts);
        Name = place + "Head";
        _heading = UiLight.Trimmed(UiLight.Label(place + "Heading", place, 38, UiLight.Text, UiLight.Wide));
        AddChild(_heading);
        for (int i = 0; i < parts.Count; i++)
        {
            int at = i;
            var tab = new LightButton(place + parts[i], () => open(at), UiLight.Slate) { Text = texts[i], SizeFlagsVertical = SizeFlags.ShrinkCenter };
            _tabs.Add(tab);
            AddChild(tab);
        }

        Current = _tabs[current];
        Show((CareerPart)current);
    }

    public LightButton Current { get; private set; }

    public void Show(CareerPart current)
    {
        for (int i = 0; i < _tabs.Count; i++) _tabs[i].Mark(i == (int)current ? LightEdge.Bottom : LightEdge.None);
        Current = _tabs[(int)current];
    }

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact;
        AddThemeConstantOverride("separation", compact ? 4 : 6);
        _heading.AddThemeFontSizeOverride("font_size", compact ? 23 : size == PlayRowSize.Medium ? 32 : 40);
        foreach (LightButton tab in _tabs)
        {
            tab.CustomMinimumSize = new Vector2(0f, compact ? 34f : 48f);
            tab.Padding = compact ? 12f : 20f;
            tab.AddThemeFontSizeOverride("font_size", compact ? 15 : 19);
            tab.Relight();
        }
    }
}

/// <summary>A bar that fills from the left.</summary>
public partial class LightBar : ColorRect
{
    private readonly ColorRect _fill;

    public LightBar() : this("LightBar", UiLight.Paper) { }

    public LightBar(string name, Color colour)
    {
        Name = name;
        Color = UiLight.Ink;
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(0f, 8f);
        _fill = new ColorRect { Name = "Fill", Color = colour, AnchorBottom = 1f, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_fill);
    }

    public float Value { get => _fill.AnchorRight; set => _fill.AnchorRight = Math.Clamp(value, 0f, 1f); }

    /// <summary>On a lit row the empty part needs a tone of its own.</summary>
    public void Lit(bool lit)
    {
        Color = lit ? UiLight.Dim : UiLight.Ink;
        _fill.Color = lit ? UiLight.Ink : UiLight.Paper;
    }
}

/// <summary>An achievement on its way, on the Career page. A press opens it.</summary>
public partial class LightUnlockRow : LightButton
{
    private readonly MarginContainer _margin = new() { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };
    private readonly TextureRect _picture;
    private readonly Label _title, _count, _what, _reward;
    private readonly LightBar _bar = new("Bar", UiLight.Paper);

    public LightUnlockRow() : this("LightUnlockRow", null!, static () => { }) { }

    public LightUnlockRow(string name, CareerUnlock unlock, Action pressed) : base(name, pressed, UiLight.Slate)
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_margin);
        var line = new HBoxContainer { Name = "Line", MouseFilter = MouseFilterEnum.Ignore };
        _margin.AddChild(line);
        _picture = new TextureRect
        {
            Name = "Picture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        line.AddChild(_picture);
        var column = new VBoxContainer { Name = "Column", Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        line.AddChild(column);
        (_title, _count) = Pair("Title", "Count", UiLight.Semi);
        (_what, _reward) = Pair("What", "Reward", null);
        column.AddChild(_bar);
        Relit = lit =>
        {
            foreach (Label label in new[] { _title, _count }) label.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
            foreach (Label label in new[] { _what, _reward }) label.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Dim);
            _bar.Lit(lit);
        };
        if (unlock is not null)
        {
            _title.Text = unlock.Achievement.Title;
            _count.Text = string.Create(CultureInfo.InvariantCulture, $"{unlock.Current:N0} of {unlock.Target:N0}");
            _what.Text = unlock.Achievement.Description.TrimEnd('.');
            _reward.Text = CareerModel.RewardWords(unlock.Rewards);
            _bar.Value = (float)unlock.Current / unlock.Target;
            _picture.Texture = CosmeticThumbs.For(unlock.Rewards[0], 128);
            TooltipText = unlock.Achievement.Description;
            AccessibilityName = _title.Text + ", " + _count.Text;
            AccessibilityDescription = _what.Text + ". " + _reward.Text;
        }

        Relight();

        (Label Left, Label Right) Pair(string left, string right, Font? font)
        {
            var row = new HBoxContainer { Name = left + "Line", MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 12);
            Label a = UiLight.Trimmed(UiLight.Label(left, string.Empty, 18, UiLight.Text, font)), b = UiLight.Label(right, string.Empty, 18, UiLight.Text, font);
            row.AddChild(a);
            row.AddChild(b);
            column.AddChild(row);
            return (a, b);
        }
    }

    public string Title => _title.Text;

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        float tall = compact ? 60f : medium ? 70f : 86f;
        CustomMinimumSize = new Vector2(0f, tall);
        int side = compact ? 4 : medium ? 7 : 9;
        foreach (string edge in new[] { "margin_left", "margin_top", "margin_bottom" }) _margin.AddThemeConstantOverride(edge, side);
        _margin.AddThemeConstantOverride("margin_right", compact ? 12 : 18);
        _picture.CustomMinimumSize = new Vector2(tall - (side * 2f), 0f);
        ((HBoxContainer)_picture.GetParent()).AddThemeConstantOverride("separation", compact ? 10 : 20);
        ((VBoxContainer)_bar.GetParent()).AddThemeConstantOverride("separation", compact ? 0 : 1);
        _bar.CustomMinimumSize = new Vector2(0f, compact ? 5f : 8f);
        foreach (Label label in new[] { _title, _count }) label.AddThemeFontSizeOverride("font_size", compact ? 15 : medium ? 17 : 20);
        foreach (Label label in new[] { _what, _reward }) label.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 14 : 16);
        // The small row has room for what to do. What it gives is in the picture.
        _reward.Visible = !compact;
        Relight();
    }
}

/// <summary>A played match on the Career page. A press opens its scoreboard.</summary>
public partial class LightMatchRow : LightButton
{
    private readonly TextureRect _picture;
    private readonly Label _map, _mode, _side, _outcome, _day;
    private readonly HBoxContainer _line;
    private readonly int? _team;
    private readonly bool _tall;
    private bool _hovering, _mouse, _double;

    public LightMatchRow() : this("LightMatchRow", null!, string.Empty, string.Empty, null, static () => { }) { }

    /// <param name="tall">The mode stands under the map and the day under the outcome: for a list beside other things.</param>
    public LightMatchRow(string name, CareerMatch match, string map, string mode, Texture2D? picture, Action pressed, bool tall = false) : this(name, match, map, mode, picture, pressed, tall, new Holder()) { }

    private LightMatchRow(string name, CareerMatch match, string map, string mode, Texture2D? picture, Action pressed, bool tall, Holder holder)
        : base(name, () => holder.Row?.Press(pressed), UiLight.Slate)
    {
        holder.Row = this;
        _tall = tall;
        FocusEntered += () =>
        {
            if (!_hovering) Chosen?.Invoke();
        };
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _team = match?.Team;
        _line = new HBoxContainer { Name = "Line", MouseFilter = MouseFilterEnum.Ignore };
        _line.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_line);
        _picture = new TextureRect
        {
            Name = "Picture",
            Texture = picture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _line.AddChild(_picture);
        Container left = tall ? Stack("Names", expand: true) : _line;
        _map = Cell(left, "Map", map, UiLight.Semi);
        UiLight.Trimmed(_map);
        _mode = Cell(left, "Mode", mode);
        if (tall) UiLight.Trimmed(_mode);
        _side = Cell(_line, "Side", _team switch { 0 => "Spy", 1 => "Mercenary", _ => string.Empty }, UiLight.Semi);
        Container right = tall ? Stack("End", expand: false) : _line;
        _outcome = Cell(right, "Outcome", match?.Outcome ?? string.Empty, UiLight.Semi);
        _day = Cell(right, "Day", match is null ? string.Empty : CareerModel.Day(match.When, DateTimeOffset.UtcNow));
        if (!tall) _day.HorizontalAlignment = HorizontalAlignment.Right;
        TooltipText = map;
        AccessibilityName = string.Join(", ", new[] { map, mode, _side.Text, _outcome.Text, _day.Text }.Where(t => t.Length > 0));
        Relit = lit =>
        {
            foreach (Label label in new[] { _map, _outcome }) label.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
            _mode.AddThemeColorOverride("font_color", lit ? UiLight.Ink : tall ? UiLight.Dim : UiLight.Text);
            _day.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Dim);
            _side.AddThemeColorOverride("font_color", _team == 1 ? lit ? UiLight.MercLit : UiLight.Merc : lit ? UiLight.SpyLit : UiLight.Spy);
        };
        Relight();

        Container Stack(string stack, bool expand)
        {
            var column = new VBoxContainer { Name = stack, Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
            if (expand) column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            column.AddThemeConstantOverride("separation", -3);
            _line.AddChild(column);
            return column;
        }

        Label Cell(Container parent, string cell, string text, Font? font = null)
        {
            Label label = UiLight.Label(cell, text, 18, UiLight.Text, font);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.SizeFlagsVertical = SizeFlags.Fill;
            parent.AddChild(label);
            return label;
        }
    }

    /// <summary>The row reached from the press handler, which the base constructor takes before the row exists.</summary>
    private sealed class Holder
    {
        public LightMatchRow? Row { get; set; }
    }

    /// <summary>
    /// For a list with details beside it: keys and a click choose the row, Enter and a double-click open it. A pointer that
    /// only crosses the row changes nothing.
    /// </summary>
    public Action? Chosen { get; init; }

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

    private void Press(Action open)
    {
        bool only = Chosen is not null && _mouse && !_double;
        _mouse = _double = false;
        Chosen?.Invoke();
        if (!only) open();
    }

    public string Outcome => _outcome.Text;

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        CustomMinimumSize = new Vector2(0f, compact ? 38f : medium ? 48f : 58f);
        _line.AddThemeConstantOverride("separation", compact ? 8 : 16);
        _line.OffsetRight = compact ? -10f : -20f;
        _picture.CustomMinimumSize = new Vector2(compact ? 44f : medium ? 58f : 88f, 0f);
        _mode.Visible = !compact;
        _mode.CustomMinimumSize = new Vector2(medium ? 104f : 118f, 0f);
        if (_team == 1) _side.Text = size == PlayRowSize.Wide ? "Mercenary" : "Merc";
        _side.CustomMinimumSize = new Vector2(compact ? 38f : medium ? 44f : 110f, 0f);
        _outcome.CustomMinimumSize = new Vector2(compact ? 74f : medium ? 86f : 104f, 0f);
        _day.CustomMinimumSize = new Vector2(compact ? 76f : medium ? 88f : 90f, 0f);
        foreach (Label label in new[] { _map, _mode, _side, _outcome, _day })
            label.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : label == _map ? 19 : 18);
        if (_tall)
        {
            CustomMinimumSize = new Vector2(0f, compact ? 50f : medium ? 60f : 72f);
            _mode.Visible = true;
            _mode.CustomMinimumSize = Vector2.Zero;
            foreach (Label label in new[] { _mode, _day }) label.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 14 : 16);
        }

        Relight();
    }
}

/// <summary>Named numbers under a heading. A side's card has that side's colour.</summary>
public partial class LightStatCard : PanelContainer
{
    private readonly VBoxContainer _column = new() { Name = "Column" };
    private readonly Label _title;
    private readonly List<Label> _words = [];
    private readonly List<HSeparator> _lines = [];
    private HBoxContainer? _score;
    private Label? _big, _after;
    private LightBar? _bar;
    private bool _spread;
    private int _most = int.MaxValue;

    public LightStatCard() : this("LightStatCard", string.Empty) { }

    public LightStatCard(string name, string title, Color? colour = null)
    {
        Name = name;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddChild(_column);
        _title = UiLight.Label("Title", title, 20, colour ?? UiLight.Text, UiLight.Bold);
        _column.AddChild(_title);
    }

    /// <summary>The large number under the heading, with its words and an optional bar.</summary>
    public void Score(string number, string words, float? share, Color colour)
    {
        if (_score is null)
        {
            _score = new HBoxContainer { Name = "Score" };
            _score.AddThemeConstantOverride("separation", 6);
            _big = UiLight.Label("Number", string.Empty, 46, UiLight.Text, UiLight.Wide);
            _after = UiLight.Label("Words", string.Empty, 19, UiLight.Note);
            _after.VerticalAlignment = VerticalAlignment.Bottom;
            _after.SizeFlagsVertical = SizeFlags.Fill;
            _score.AddChild(_big);
            _score.AddChild(_after);
            _bar = new LightBar("Bar", colour);
            _column.AddChild(_score);
            _column.AddChild(_bar);
            _spread = true;
        }

        _big!.Text = number;
        _after!.Text = words;
        _bar!.Value = share ?? 0f;
        _bar.Visible = share is not null;
    }

    public void Rows(IEnumerable<(string Label, string Value)> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        foreach (Label label in _words) label.GetParent().QueueFree();
        foreach (HSeparator line in _lines) line.QueueFree();
        _words.Clear();
        _lines.Clear();
        foreach ((string label, string value) in rows)
        {
            var line = new HSeparator { Name = "Rule", MouseFilter = MouseFilterEnum.Ignore };
            line.AddThemeStyleboxOverride("separator", new StyleBoxLine { Color = UiLight.Line, Thickness = 1 });
            line.AddThemeConstantOverride("separation", 1);
            _column.AddChild(line);
            _lines.Add(line);
            var row = new HBoxContainer { Name = "Stat", SizeFlagsVertical = _spread ? SizeFlags.ExpandFill : SizeFlags.Fill, MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 10);
            Label a = UiLight.Label("Label", label, 18, UiLight.Text), b = UiLight.Label("Value", value, 18, UiLight.Text, UiLight.Semi);
            a.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            a.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            foreach (Label cell in new[] { a, b })
            {
                cell.VerticalAlignment = VerticalAlignment.Center;
                cell.SizeFlagsVertical = SizeFlags.Fill;
                row.AddChild(cell);
            }

            _column.AddChild(row);
            _words.Add(a);
            _words.Add(b);
        }
    }

    /// <summary>A low window has room for the first rows only.</summary>
    public int Most
    {
        get => _most;
        set
        {
            _most = value;
            for (int i = 0; i < _lines.Count; i++) _lines[i].Visible = ((Control)_words[i * 2].GetParent()).Visible = i < _most;
        }
    }

    public void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate, compact ? 10f : medium ? 16f : 24f, compact ? 6f : medium ? 12f : 18f));
        _column.AddThemeConstantOverride("separation", compact ? 2 : _spread ? 4 : 6);
        _title.AddThemeFontSizeOverride("font_size", compact ? 16 : 20);
        _big?.AddThemeFontSizeOverride("font_size", compact ? 24 : medium ? 32 : 42);
        _after?.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 19);
        if (_big is not null && _after is not null)
        {
            // Both stand on one line although their letters differ in size.
            float drop = _big.GetThemeFont("font").GetDescent(_big.GetThemeFontSize("font_size")) - _after.GetThemeFont("font").GetDescent(_after.GetThemeFontSize("font_size"));
            _after.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginBottom = Math.Max(0f, drop) });
        }

        _bar?.SetDeferred(Control.PropertyName.CustomMinimumSize, new Vector2(0f, compact ? 5f : 8f));
        foreach (Label label in _words) label.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
    }
}
