using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Strategic map in the "In the light" look (docs/MENUS.md): the shown floor as large as the window allows, a button for
/// every floor with who is on it, and the names of the numbered places. The floors and markers are <see cref="StrategicMapModel"/>.
/// </summary>
public partial class StrategicMapScreen
{
    private readonly List<LightValueRow> _floorRows = [];
    private readonly List<Label> _sideCaptions = [];
    private bool _light, _padInUse;
    private PlayRowSize? _lightSize;
    private LightSheet? _sheet;
    private LightPlan? _plan;
    private LightLegend? _places;
    private VBoxContainer? _floorList;
    private HBoxContainer? _who;
    private StrategicMapLive _seen = StrategicMapLive.Nobody;

    /// <summary>The map's name beside the heading in the light look, when the page is told.</summary>
    public string About { get; init; } = string.Empty;

    /// <summary>The player's side, whose colour the team mates have in the light look.</summary>
    public bool Spy { get; init; }

    private void BuildLight()
    {
        _light = true;
        BuildCanvas(responsive: true);
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(ground);
        int floors = _model.Data.Floors.Count;
        _sheet = new LightSheet(PageCanvas, PageTitle, Close, (floors == 2 ? "1 or 2" : floors > 2 ? "1 to " + floors : string.Empty, string.Empty, "Show floor"), ("Enter", "A", "Select"), ("Esc", "B", "Back"));
        _sheet.About.Text = About;
        _sheet.Head.AddChild(_sheet.About);
        _view = new StrategicMapView(_model) { Name = "Map", Light = true, MateColour = Spy ? UiLight.Spy : UiLight.Merc };
        _plan = new LightPlan("Plan", floors == 0 ? "This map has no strategic map." : "This floor has no picture.", _view)
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _sheet.Left.AddChild(_plan);

        if (floors > 1)
        {
            Caption("Floors");
            _floorList = new VBoxContainer { Name = "Floors" };
            _sheet.Side.AddChild(_floorList);
            for (int i = 0; i < floors; i++)
            {
                int floor = i;
                var row = new LightValueRow("Floor" + (i + 1), () => ShowFloor(floor));
                _floorRows.Add(row);
            }

            // The highest floor is on top, as in the building.
            foreach (LightValueRow row in Enumerable.Reverse(_floorRows)) _floorList.AddChild(row);
        }

        if (Live is not null)
        {
            _who = new HBoxContainer { Name = "Markers" };
            _who.AddThemeConstantOverride("separation", 8);
            _sheet.Side.AddChild(_who);
            Marker("You", "You", UiLight.Paper);
            Marker("Mates", "Teammates", Spy ? UiLight.Spy : UiLight.Merc);
        }

        _places = new LightLegend(_model.Data.Legend);
        if (_places.Visible) Caption("Places");
        _sheet.Side.AddChild(_places);
        StrategicMapLive live = Now();
        _model.Open(live.You, live.Mates);
        _seen = live;
        FitLight();
        Refresh();
        ((Control?)_floorRows.ElementAtOrDefault(_model.FloorIndex) ?? _sheet.Close).GrabFocus();

        void Caption(string text)
        {
            Label caption = UiLight.Label(text + "Caption", text, 18, UiLight.Text, UiLight.Bold);
            _sideCaptions.Add(caption);
            _sheet.Side.AddChild(caption);
        }

        void Marker(string name, string text, Color colour)
        {
            var dot = new Panel { Name = name + "Dot", CustomMinimumSize = new Vector2(12f, 12f), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
            StyleBoxFlat round = UiLight.Fill(colour);
            round.SetCornerRadiusAll(6);
            dot.AddThemeStyleboxOverride("panel", round);
            _who!.AddChild(dot);
            _who.AddChild(UiLight.Label(name + "Text", text + "  ", 16, UiLight.Note));
        }
    }

    private void ShowFloor(int floor)
    {
        StrategicMapLive live = Now();
        _seen = live;
        if (_model.Go(floor, live.You, live.Mates)) Refresh();
    }

    private void RefreshLight()
    {
        _plan!.Picture = StrategicMapView.Load(_model.Picture);
        StrategicMapLive live = _seen;
        int? own = live.You is { } you ? _model.Data.FloorAt(you.Location.Z) : null;
        for (int i = 0; i < _floorRows.Count; i++)
        {
            int mates = live.Mates.Count(m => _model.Data.FloorAt(m.Location.Z) == i);
            string who = own == i ? "You are here" : mates == 1 ? "1 teammate" : mates > 1 ? mates + " teammates" : string.Empty;
            _floorRows[i].Set("Floor " + (i + 1), who);
            _floorRows[i].Mark(i == _model.FloorIndex ? LightEdge.Left : LightEdge.None);
        }

        _view!.QueueRedraw();
    }

    private void ProcessLight()
    {
        FitLight();
        _sheet!.ShowKeys(_padInUse && SettingsStore.Current.Pad.Enabled);
        if (IsVisibleInTree() && GetViewport().GuiGetFocusOwner() is null) _sheet.Close.GrabFocus();
    }

    private void FitLight()
    {
        PlayRowSize size = LightSheet.SizeOf(LayoutSize);
        if (_lightSize == size) return;
        _lightSize = size;
        bool compact = size == PlayRowSize.Compact;
        _sheet!.Fit(size);
        _floorList?.AddThemeConstantOverride("separation", compact ? 4 : 6);
        foreach (LightValueRow row in _floorRows) row.Fit(compact);
        foreach (Label caption in _sideCaptions) caption.AddThemeFontSizeOverride("font_size", compact ? 15 : 19);
        _places!.Fit(compact ? 15 : size == PlayRowSize.Medium ? 17 : 19, compact ? 2 : 5);
    }

    private void LightInput(InputEvent @event)
    {
        _padInUse = LightTopBar.FromPad(@event, _padInUse);
        if (!IsVisibleInTree() || IsQueuedForDeletion()) return;
        if (OwnKeys && @event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } or InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } && OwnKeys) Close();
        else if (@event is InputEventKey { Pressed: true } key && !key.IsCommandOrControlPressed() && !key.AltPressed)
        {
            int floor = (int)(key.Keycode - Key.Key1);
            if (key.Keycode == Key.Tab && GetViewport().GuiGetFocusOwner() is { } focus && PageCanvas.IsAncestorOf(focus))
                UiLight.NextGroup(LightGroups(), focus, key.ShiftPressed).GrabFocus();
            else if (floor >= 0 && floor < _floorRows.Count)
            {
                ShowFloor(floor);
                _floorRows[floor].GrabFocus();
            }
            else return;
        }
        else return;

        GetViewport().SetInputAsHandled();
    }

    private IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        if (_floorRows.Count > 0) yield return (_floorRows[_model.FloorIndex], [_floorList!]);
        yield return (_sheet!.Close, [_sheet.Close]);
    }
}
