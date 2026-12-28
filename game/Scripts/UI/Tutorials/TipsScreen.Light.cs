using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Provenance;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// The Tips part of Learn in the "In the light" look (docs/MENUS.md): a side's tips at the left, the one the focus is on
/// as a large picture with its words.
/// </summary>
public partial class TipsScreen
{
    private readonly List<LightValueRow> _tipRows = [];
    private LightCareerFrame? _frame;
    private HBoxContainer? _lightBody;
    private VBoxContainer? _nav, _rows;
    private LightScroll? _rowScroll;
    private LightChoices? _sides;
    private LightFigure? _figure;
    private LightLearnPanel? _panel;
    private int _team, _tip;
    private bool _under;

    /// <summary>Shows the page as it is without the game's menu texts (tests).</summary>
    internal bool PreviewEmpty { get; init; }

    private void BuildLight()
    {
        BuildCanvas(responsive: true);
        _frame = LightLearn.Frame(this, PageCanvas, LearnPart.Tips, FocusTip, ("Enter", "A", "Next tip"), ("Tab", string.Empty, "Next group"));
        _frame.Groups = () => _tipRows.Count == 0 ? [(_sides!.Current!, [_sides])] : [(_sides!.Current!, [_sides]), (_tipRows[_tip], [_rows!])];
        _lightBody = new HBoxContainer { Name = "TipsBody" };
        _frame.Add(_lightBody);
        _nav = new VBoxContainer { Name = "TipNav" };
        _lightBody.AddChild(_nav);
        _sides = LightSides.Create(ShowSide);
        _nav.AddChild(_sides);
        _rows = new VBoxContainer { Name = "TipRows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rowScroll = new LightScroll("TipScroll", _rows);
        _nav.AddChild(_rowScroll);
        _figure = new LightFigure("Picture", "The pictures come with the menu content.") { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _panel = new LightLearnPanel("TipPanel", _figure) { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightBody.AddChild(_panel);
        _tip = Math.Max(0, Tip);
        ShowSide(Team);
        FitLight();
        FocusTip();
    }

    [PortOf("uc:GUI.Tutorials_List:RefreshList", Spec = "spec/game/tutorials.md#rules")]
    [PortOf("uc:GUI.Tutorials_List:SwitchTeam", Spec = "spec/game/tutorials.md#rules")]
    private void ShowSide(int team)
    {
        if (_tipRows.Count > 0 && _team != team) _tip = 0;
        _team = LightLearn.Team = team;
        LightSides.Show(_sides!, team);
        foreach (LightValueRow old in _tipRows)
        {
            _rows!.RemoveChild(old);
            old.QueueFree();
        }

        _tipRows.Clear();
        IReadOnlyList<string> titles = PreviewEmpty ? [] : Titles(team);
        for (int i = 0; i < titles.Count; i++)
        {
            int at = i;
            var row = new LightValueRow("Tip" + i, static () => { });
            row.Set(LightLearn.Sentence(titles[i]), string.Empty);
            row.FocusEntered += () => ShowTip(at);
            LightLearn.OnEnter(row, () => _tipRows[(at + 1) % _tipRows.Count].GrabFocus());
            _tipRows.Add(row);
            _rows!.AddChild(row);
            row.Fit(_frame!.Size is null or PlayRowSize.Compact);
        }

        ShowTip(Math.Min(_tip, Math.Max(0, titles.Count - 1)));
    }

    [PortOf("uc:GUI.Tutorials_List:ListClick", Spec = "spec/game/tutorials.md#rules")]
    [PortOf("uc:GUI.Tutorials_Tuto:RefreshAll", Spec = "spec/game/tutorials.md#rules")]
    [PortOf("uc:GUI.Tutorials_Tuto:NextTutorial", Spec = "spec/game/tutorials.md#rules")]
    private void ShowTip(int tip)
    {
        _tip = tip;
        for (int i = 0; i < _tipRows.Count; i++) _tipRows[i].Mark(i == tip ? LightEdge.Left : LightEdge.None);
        string side = LightLearn.SideName(_team), key = _team == 0 ? "SPY" : "SENTRY";
        if (_tipRows.Count == 0)
        {
            _figure!.Picture = null;
            _panel!.Set(side + " tips", LightLearn.SideColour(_team), "No tips yet", "The tips come with the game’s menu content. Install it under Maps and content.");
            return;
        }

        _figure!.Picture = UiStyle.Assets?.Texture("Tutorials_PC", $"{key}_Tuto{tip + 1:00}");
        string title = _tipRows[tip].AccessibilityName, legend = LightLearn.Sentence(TutorialText.Item(TipSection, key + "_TutoLegend", tip));
        string text = LightLearn.Tidy(TutorialText.WithKeys(TutorialText.Item(TipSection, key + "_TutoExpli", tip), LightSides.Side(_team)));
        // The original repeats the title as the picture's caption.
        _panel!.Set($"{side} tip {tip + 1} of {_tipRows.Count}", LightLearn.SideColour(_team), title,
            legend.Length == 0 || string.Equals(legend, title, StringComparison.OrdinalIgnoreCase) ? text : legend + "\n" + text);
    }

    private void FocusTip() => (_tipRows.ElementAtOrDefault(_tip) ?? _sides!.Current ?? _frame!.Head.Current).GrabFocus();

    private void FitLight()
    {
        bool changed = _frame!.Fit(LayoutSize);
        PlayRowSize size = _frame.Size!.Value;
        bool under = LightSides.Under(LayoutSize, size);
        if (!changed && under == _under) return;
        _under = under;
        bool compact = size == PlayRowSize.Compact;
        _lightBody!.AddThemeConstantOverride("separation", compact ? 12 : 28);
        _nav!.CustomMinimumSize = new Vector2(compact ? 226f : size == PlayRowSize.Medium ? 264f : 320f, 0f);
        _nav.AddThemeConstantOverride("separation", compact ? 8 : 14);
        _rows!.AddThemeConstantOverride("separation", compact ? 2 : 4);
        _sides!.Fit(compact);
        foreach (LightValueRow row in _tipRows) row.Fit(compact);
        _panel!.Fit(size, under, under ? compact ? 0.45f : 0.34f : 0.36f);
    }

    private void ProcessLight()
    {
        FitLight();
        _frame!.Process();
    }

    public override void _Input(InputEvent @event) => _frame?.Input(@event);

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_frame is { } frame) frame.Escape(@event);
        else base._UnhandledKeyInput(@event);
    }

    public override void _ExitTree() => _frame?.Release();
}
