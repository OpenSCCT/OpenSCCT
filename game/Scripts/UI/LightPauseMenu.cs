using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>One line of <see cref="LightPauseMenu"/>. <paramref name="Apart"/> keeps it away from the line above.</summary>
public readonly record struct LightPauseChoice(string Name, string Title, string Note, Action Pressed, bool Apart = false);

/// <summary>
/// The In-Game Menu's column in the "In the light" look (docs/MENUS.md): one dark column at the left over the running game,
/// with the actions, a question or what is being waited for. The rest of the game stays in view. The middle of the screen,
/// where the pointer appears, has nothing to press.
/// </summary>
public partial class LightPauseMenu : MenuPage
{
    /// <summary>The note that names the key which closes the menu.</summary>
    public const string CloseKey = "Esc";

    private readonly string _heading, _line;
    private readonly IReadOnlyList<LightPauseChoice> _choices;
    private readonly List<LightRow> _rows = [];
    private readonly List<Control> _gaps = [];
    private readonly HashSet<Key> _pressed = [];
    private Panel? _panel;
    private MarginContainer? _margin;
    private VBoxContainer? _column;
    private Label? _title, _text;
    private (PlayRowSize Size, bool Tight, float Inset, float Width)? _fitted;
    private ulong _readyAt;
    private bool _pad;

    public LightPauseMenu() : this(string.Empty, string.Empty, []) { }

    public LightPauseMenu(string heading, string line, IReadOnlyList<LightPauseChoice> choices)
    {
        _heading = heading;
        _line = line;
        _choices = choices;
    }

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    /// <summary>The line that has the focus when the page opens. The first one when it is not there.</summary>
    public string? Enter { get; init; }

    /// <summary>False while the menu still takes no input (the original's first half second).</summary>
    public Func<bool> Live { get; init; } = static () => true;

    /// <summary>Window pixels at the left that belong to somebody else (a lesson's coach).</summary>
    public float Inset { get; set; }

    public IReadOnlyList<LightRow> Rows => _rows;

    public override void _Ready()
    {
        BuildCanvas(responsive: true);
        _readyAt = Time.GetTicksMsec() + LightButton.RetargetMs;
        var shade = new ColorRect { Name = "Dim", Color = UiLight.Ink with { A = 0.32f }, MouseFilter = MouseFilterEnum.Ignore };
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(shade);
        _panel = new Panel { Name = "Column", AnchorBottom = 1f };
        _panel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Ink with { A = 0.92f }));
        PageCanvas.AddChild(_panel);
        _column = new VBoxContainer { Name = "Lines", Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        _column.AddThemeConstantOverride("separation", 0);
        var scroll = new LightScroll("ColumnScroll", _column);
        _margin = new MarginContainer { Name = "Margin" };
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _margin.AddChild(scroll);
        _panel.AddChild(_margin);
        // A short list stands in the middle of the column's height.
        _column.GetParent<Control>().SizeFlagsVertical = SizeFlags.ExpandFill;
        _title = UiLight.Label("Heading", _heading, 40, UiLight.Text, UiLight.Wide);
        _text = UiLight.Label("Line", _line, 18, UiLight.Note);
        _title.AutowrapMode = _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.Visible = _line.Length > 0;
        _column.AddChild(_title);
        _column.AddChild(_text);
        Gap();
        foreach (LightPauseChoice choice in _choices)
        {
            if (choice.Apart) Gap();
            var row = new LightRow(choice.Name, () =>
            {
                if (Live() && Time.GetTicksMsec() >= _readyAt) choice.Pressed();
            });
            row.Set(choice.Title, choice.Note);
            _rows.Add(row);
            _column.AddChild(row);
        }

        for (int i = 0; i < _rows.Count; i++)
        {
            LightRow row = _rows[i];
            row.FocusNeighborTop = row.FocusPrevious = row.GetPathTo(_rows[(i + _rows.Count - 1) % _rows.Count]);
            row.FocusNeighborBottom = row.FocusNext = row.GetPathTo(_rows[(i + 1) % _rows.Count]);
            row.FocusNeighborLeft = row.FocusNeighborRight = row.GetPathTo(row);
        }

        FitColumn();
        TakeFocus();

        void Gap()
        {
            var gap = new Control { Name = "Gap" + _gaps.Count, MouseFilter = MouseFilterEnum.Ignore };
            _gaps.Add(gap);
            _column.AddChild(gap);
        }
    }

    private void TakeFocus() => (_rows.FirstOrDefault(r => Enter is not null && r.Name == Enter) ?? _rows.FirstOrDefault())?.GrabFocus();

    public override void _Process(double delta)
    {
        base._Process(delta);
        FitColumn();
        string close = _pad && SettingsStore.Current.Pad.Enabled ? "B" : CloseKey;
        for (int i = 0; i < _rows.Count; i++)
            if (_choices[i].Note == CloseKey && _rows[i].Note != close) _rows[i].Set(_choices[i].Title, close);
        if (IsVisibleInTree() && GetViewport().GuiGetFocusOwner() is null) TakeFocus();
    }

    /// <summary>A key that was already down when the menu opened, such as an arrow key used to walk, does not move through it.</summary>
    public override void _Input(InputEvent @event)
    {
        _pad = LightTopBar.FromPad(@event, _pad);
        if (@event is not InputEventKey key || !IsVisibleInTree()) return;
        Key code = key.PhysicalKeycode == Key.None ? key.Keycode : key.PhysicalKeycode;
        if (!key.Pressed) _pressed.Remove(code);
        else if (!key.Echo && Live()) _pressed.Add(code);
        else if (key.Echo && !_pressed.Contains(code)) GetViewport().SetInputAsHandled();
    }

    private void FitColumn()
    {
        PlayRowSize size = LightSheet.SizeOf(LayoutSize);
        bool tight = LayoutSize.Y < 840f;
        // On a very wide window the column comes in from the edge, still clear of the middle.
        float room = UiLight.Edge(size == PlayRowSize.Compact, LayoutSize);
        float inset = Math.Max(Inset / PageCanvas.Scale.X, room < 200f ? 0f : room);
        if (_fitted == (size, tight, inset, LayoutSize.X)) return;
        _fitted = (size, tight, inset, LayoutSize.X);
        bool compact = size == PlayRowSize.Compact;
        float width = Math.Min(compact ? 372f : size == PlayRowSize.Medium ? 470f : 560f, LayoutSize.X - inset);
        _panel!.OffsetLeft = inset;
        _panel.OffsetRight = inset + width;
        int edge = compact ? 6 : 22, side = compact ? 18 : 26;
        foreach (string margin in new[] { "margin_left", "margin_right" }) _margin!.AddThemeConstantOverride(margin, edge);
        foreach (string margin in new[] { "margin_top", "margin_bottom" }) _margin!.AddThemeConstantOverride(margin, compact ? 10 : 24);
        UiLight.Style(_title!, compact ? 27 : size == PlayRowSize.Medium ? 36 : 46, UiLight.Text, UiLight.Wide);
        int title = _title!.GetThemeFontSize("font_size");
        _title.AddThemeConstantOverride("line_spacing", Mathf.RoundToInt((title * 1.1f) - _title.GetThemeFont("font").GetHeight(title)));
        UiLight.Style(_text!, compact ? 15 : 18, UiLight.Note);
        // The words start where the words of the lines under them do.
        foreach (Label label in new[] { _title, _text! }) label.AddThemeStyleboxOverride("normal", UiLight.Fill(Colors.Transparent, side));
        foreach (Control gap in _gaps) gap.CustomMinimumSize = new Vector2(0f, compact ? 12f : tight ? 18f : 26f);
        foreach (LightRow row in _rows) row.Fit(compact, tight);
    }
}
