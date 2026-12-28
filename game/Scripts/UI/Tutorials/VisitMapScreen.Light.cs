using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Provenance;
using OpenScct.Server;
using OpenScctGame.Play.Session;

namespace OpenScctGame.UI;

/// <summary>
/// The Visit a map part of Learn in the "In the light" look (docs/MENUS.md): the maps as pictures, the side to visit as
/// and the way in beside them.
/// </summary>
public partial class VisitMapScreen
{
    private LightCareerFrame? _frame;
    private HBoxContainer? _lightBody, _find;
    private VBoxContainer? _left;
    private LightMapPicker? _picker;
    private LightFigure? _figure;
    private TextureRect? _visitor;
    private LightLearnPanel? _panel;
    private LightChoices? _sides;
    private LightButton? _start;

    /// <summary>Shows the page as it is without a map to visit (tests).</summary>
    internal bool PreviewEmpty { get; init; }

    /// <summary>The map and the side that Start visit takes (tests).</summary>
    internal (string? Map, PlaySide Side) Choice => (_map, _lastSide);

    private void BuildLight()
    {
        BuildCanvas(responsive: true);
        _frame = LightLearn.Frame(this, PageCanvas, LearnPart.Visit, FocusMap, ("Enter", "A", "Select"), ("Tab", string.Empty, "Next group"));
        _frame.Groups = LightGroups;
        _lightBody = new HBoxContainer { Name = "VisitBody" };
        _frame.Add(_lightBody);
        _left = new VBoxContainer { Name = "VisitMaps", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightBody.AddChild(_left);
        MapCatalog maps = MapImages.Default;
        List<MapCatalogEntry> visitable = PreviewEmpty ? [] : Visitable(maps);
        _map = visitable.Find(e => Same(e.Id, _lastMap ?? FirstMap))?.Id ?? visitable.Find(e => Same(e.Id, FirstMap))?.Id ?? visitable.FirstOrDefault()?.Id;
        if (_map is { } first)
        {
            _picker = new LightMapPicker(maps, [.. visitable.Select(e => (e.Id, MapTitles.Of(maps, e.Id)))], first, ChooseMap, () => _start!.GrabFocus());
            _find = new HBoxContainer { Name = "Find" };
            _picker.Search.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _find.AddChild(_picker.Search);
            _find.AddChild(_picker.Random);
            _left.AddChild(_find);
            _left.AddChild(_picker);
        }
        else
        {
            _left.Visible = false;
        }

        // The chosen map large, with who visits it in front.
        _figure = new LightFigure("MapPicture", string.Empty) { Aspect = 16f / 9f, Fills = true };
        _visitor = new TextureRect { Name = "Portrait", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = MouseFilterEnum.Ignore };
        _visitor.AnchorLeft = _map is null ? 0f : 0.5f;
        _visitor.AnchorRight = _visitor.AnchorBottom = 1f;
        _figure.AddChild(_visitor);
        _panel = new LightLearnPanel("VisitPanel", _figure);
        if (_map is null) _panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _lightBody.AddChild(_panel);
        _sides = LightSides.Create(ChooseSide);
        _sides.Visible = _map is not null;
        _panel.Words.AddChild(_sides);
        _panel.Words.AddChild(new Control { Name = "Gap", SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _start = new LightButton("Launch", () =>
        {
            if (_map is null) FrontEnd.ShowContent(GetTree());
            else Launch();
        }, UiLight.Line) { Text = _map is null ? "Maps and content" : "Start visit" };
        if (UiLight.Bold is { } bold) _start.AddThemeFontOverride("font", bold);
        _panel.Words.AddChild(_start);
        ChooseSide(_lastSide == PlaySide.Merc ? 1 : 0);
        FitLight();
        FocusMap();
        _picker?.Reveal();
    }

    private void ChooseMap(string map)
    {
        _map = _lastMap = map;
        _picker!.Choose(map);
        ShowChoice();
    }

    [PortOf("uc:GUI.Visit_Map_Set:InternalOnKeyEvent", Spec = "spec/game/tutorials.md#rules")]
    private void ChooseSide(int team)
    {
        _lastSide = LightSides.Side(team);
        LightLearn.Team = team;
        LightSides.Show(_sides!, team);
        _visitor!.Texture = UiStyle.Assets?.Texture("GUIContent", team == 1 ? "MN_DEFperso" : "MN_ATTperso");
        if (_map is { } map) _picker!.Choose(map);
        ShowChoice();
    }

    private void ShowChoice()
    {
        int team = _lastSide == PlaySide.Merc ? 1 : 0;
        if (_map is null)
        {
            _panel!.Set("Visit a map", UiLight.Note, "No map yet", "No map to visit is installed. You can get maps under Maps and content.");
            return;
        }

        _figure!.Picture = MapImages.Wide(MapImages.Default, _map);
        _panel!.Set(team == 0 ? "Visit as a spy" : "Visit as a mercenary", LightLearn.SideColour(team), _picker?.ChosenTitle ?? "No map",
            "Explore alone. Paths and hints on the map help you and your equipment never runs out.");
    }

    private void FocusMap() => (_picker?.Current ?? _start!).GrabFocus();

    private IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        if (_picker is { } picker)
        {
            yield return (picker.Search, [_find!]);
            foreach (var group in picker.TabGroups()) yield return group;
        }

        yield return (_sides!.Current!, [_sides]);
        yield return (_start!, [_start!]);
    }

    private void FitLight()
    {
        if (_frame!.Fit(LayoutSize))
        {
            PlayRowSize size = _frame.Size!.Value;
            bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
            _lightBody!.AddThemeConstantOverride("separation", compact ? 12 : 28);
            _left!.AddThemeConstantOverride("separation", compact ? 8 : 14);
            _find?.AddThemeConstantOverride("separation", compact ? 6 : 10);
            _picker?.Fit(compact);
            _sides!.Fit(compact);
            _start!.CustomMinimumSize = new Vector2(0f, compact ? 42f : medium ? 52f : 60f);
            _start.AddThemeFontSizeOverride("font_size", compact ? 18 : medium ? 21 : 24);
            _start.Relight();
            _panel!.Fit(size, under: true, compact ? 0.58f : 0.52f);
        }

        float panel = _frame.Size == PlayRowSize.Compact ? 262f : _frame.Size == PlayRowSize.Medium ? 372f : Math.Clamp(LayoutSize.X * 0.28f, 460f, 580f);
        if (_panel!.CustomMinimumSize.X != panel) _panel.CustomMinimumSize = new Vector2(panel, 0f);
    }

    private void ProcessLight()
    {
        FitLight();
        _picker?.Process();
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
