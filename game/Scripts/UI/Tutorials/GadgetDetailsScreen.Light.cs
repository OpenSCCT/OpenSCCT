using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Provenance;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// The Gadgets part of Learn in the "In the light" look (docs/MENUS.md): a side's gadgets as large pictures, the one the
/// focus is on with its explanation and its figures beside them.
/// </summary>
public partial class GadgetDetailsScreen
{
    private const int LightColumns = 4;

    private readonly List<LightLearnTile> _gadgetTiles = [];
    private LightCareerFrame? _frame;
    private HBoxContainer? _lightBody;
    private VBoxContainer? _left;
    private GridContainer? _gadgetGrid;
    private LightChoices? _sides;
    private LightFigure? _figure;
    private LightLearnPanel? _panel;
    private int _team, _gadget;

    /// <summary>Shows the page as it is without the game's menu texts (tests).</summary>
    internal bool PreviewEmpty { get; init; }

    private void BuildLight()
    {
        BuildCanvas(responsive: true);
        _frame = LightLearn.Frame(this, PageCanvas, LearnPart.Gadgets, FocusGadget, ("Enter", "A", "Next gadget"), ("Tab", string.Empty, "Next group"));
        _frame.Groups = () => _gadgetTiles.Count == 0 ? [(_sides!.Current!, [_sides])] : [(_sides!.Current!, [_sides]), (_gadgetTiles[_gadget], [_gadgetGrid!])];
        _lightBody = new HBoxContainer { Name = "GadgetsBody" };
        _frame.Add(_lightBody);
        _left = new VBoxContainer { Name = "GadgetSide", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightBody.AddChild(_left);
        _sides = LightSides.Create(ShowSide);
        _sides.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _left.AddChild(_sides);
        _gadgetGrid = new GridContainer { Name = "GadgetGrid", Columns = LightColumns, SizeFlagsVertical = SizeFlags.ExpandFill };
        _left.AddChild(_gadgetGrid);
        _figure = new LightFigure("Picture", "The pictures come with the menu content.") { Aspect = 1f };
        _panel = new LightLearnPanel("GadgetPanel", _figure, factsBeside: true);
        _lightBody.AddChild(_panel);
        _gadget = Math.Max(0, Gadget);
        ShowSide(Team);
        FitLight();
        FocusGadget();
    }

    [PortOf("uc:GUI.Tuto_Gadgets:RefreshList", Spec = "spec/game/tutorials.md#rules")]
    [PortOf("uc:GUI.Tuto_Gadgets:SwitchTeam", Spec = "spec/game/tutorials.md#rules")]
    private void ShowSide(int team)
    {
        if (_gadgetTiles.Count > 0 && _team != team) _gadget = 0;
        _team = LightLearn.Team = team;
        LightSides.Show(_sides!, team);
        foreach (LightLearnTile old in _gadgetTiles)
        {
            _gadgetGrid!.RemoveChild(old);
            old.QueueFree();
        }

        _gadgetTiles.Clear();
        IReadOnlyList<string> titles = PreviewEmpty ? [] : Titles(team);
        for (int i = 0; i < titles.Count; i++)
        {
            int at = i;
            // The suit that was a gadget once is the Cloak every spy has. It keeps its place here.
            string title = IsCloak(team, i) ? "Cloak" : LightLearn.Sentence(titles[i]);
            var tile = new LightLearnTile("Gadget" + i, title, new LightFigure("Picture", string.Empty) { Aspect = 1f, Picture = Icon(team, i), Tint = LightLearn.SideColour(team) },
                static () => { }) { SizeFlagsVertical = SizeFlags.ExpandFill, Note = IsCloak(team, i) ? "Uses no slot" : Facts(i).FirstOrDefault().Value ?? string.Empty };
            tile.FocusEntered += () => ShowGadget(at);
            LightLearn.OnEnter(tile, () => _gadgetTiles[(at + 1) % _gadgetTiles.Count].GrabFocus());
            _gadgetTiles.Add(tile);
            _gadgetGrid!.AddChild(tile);
            if (_frame!.Size is { } size) FitTile(tile, size);
        }

        // Without a gadget the words take the page.
        _left!.SizeFlagsHorizontal = titles.Count > 0 ? SizeFlags.ExpandFill : SizeFlags.Fill;
        _panel!.SizeFlagsHorizontal = titles.Count > 0 ? SizeFlags.Fill : SizeFlags.ExpandFill;
        ShowGadget(Math.Min(_gadget, Math.Max(0, titles.Count - 1)));
    }

    /// <summary>The legend's lines, "Range : 3 m (radius)", as names and values.</summary>
    private IEnumerable<(string Name, string Value)> Facts(int gadget)
    {
        foreach (string line in TutorialText.Item(GadgetSection, (_team == 0 ? "Spy" : "Merc") + "_TutorialLegend", gadget).Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            string value = LightLearn.Tidy(line[(colon + 1)..]);
            yield return colon < 0 ? (value, string.Empty) : (LightLearn.Tidy(line[..colon]), value.Length > 0 ? char.ToUpper(value[0], CultureInfo.CurrentCulture) + LightLearn.Sentence(value)[1..] : value);
        }
    }

    [PortOf("uc:GUI.Tuto_Gadgets:ListClick", Spec = "spec/game/tutorials.md#rules")]
    [PortOf("uc:GUI.Tuto_OneGadget:RefreshAll", Spec = "spec/game/tutorials.md#rules")]
    [PortOf("uc:GUI.Tuto_OneGadget:NextTutorial", Spec = "spec/game/tutorials.md#rules")]
    private void ShowGadget(int gadget)
    {
        _gadget = gadget;
        for (int i = 0; i < _gadgetTiles.Count; i++) _gadgetTiles[i].Mark(i == gadget ? LightEdge.Bottom : LightEdge.None);
        string side = LightLearn.SideName(_team);
        Color colour = LightLearn.SideColour(_team);
        _figure!.Tint = colour;
        _figure.Picture = _gadgetTiles.Count == 0 ? null : Icon(_team, gadget);
        if (_gadgetTiles.Count == 0)
            _panel!.Set(side + " gadgets", colour, "No gadgets yet", "The gadgets come with the game’s menu content. Install it under Maps and content.");
        else if (IsCloak(_team, gadget))
            _panel!.Set("Every spy has it", colour, "Cloak", "Cloak is built into every spy’s suit and uses no gadget slot. Its key and the choice between Hold and Toggle are in Options, under the spy’s bindings.");
        else
            _panel!.Set(side + " gadget", colour, _gadgetTiles[gadget].Title,
                LightLearn.Tidy(TutorialText.Item(GadgetSection, (_team == 0 ? "Spy" : "Merc") + "_TutorialText", gadget)), [.. Facts(gadget)]);
    }

    private void FocusGadget() => (_gadgetTiles.ElementAtOrDefault(_gadget) ?? _sides!.Current ?? (Control)_frame!.Head.Current).GrabFocus();

    private static void FitTile(LightLearnTile tile, PlayRowSize size) => tile.Fit(size, size == PlayRowSize.Compact ? 90f : 110f, size == PlayRowSize.Compact ? 2 : 1);

    private void FitLight()
    {
        if (_frame!.Fit(LayoutSize))
        {
            PlayRowSize size = _frame.Size!.Value;
            bool compact = size == PlayRowSize.Compact;
            _lightBody!.AddThemeConstantOverride("separation", compact ? 12 : 28);
            _left!.AddThemeConstantOverride("separation", compact ? 8 : 14);
            _sides!.CustomMinimumSize = new Vector2(compact ? 240f : 320f, 0f);
            _sides.Fit(compact);
            int gap = compact ? 6 : 10;
            _gadgetGrid!.AddThemeConstantOverride("h_separation", gap);
            _gadgetGrid.AddThemeConstantOverride("v_separation", gap);
            foreach (LightLearnTile tile in _gadgetTiles) FitTile(tile, size);
            _panel!.Fit(size, under: true, compact ? 0.66f : 0.58f);
        }

        float panel = _frame.Size == PlayRowSize.Compact ? 340f : _frame.Size == PlayRowSize.Medium ? 440f : Math.Clamp(LayoutSize.X * 0.32f, 540f, 660f);
        if (_panel!.CustomMinimumSize.X != panel) _panel.CustomMinimumSize = new Vector2(panel, 0f);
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
