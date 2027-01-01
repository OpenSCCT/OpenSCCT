using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Server;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The installed maps as tiles with their groups. The page places <see cref="Search"/> and <see cref="Random"/> and
/// calls <see cref="Process"/> every frame.
/// </summary>
public partial class LightMapPicker : VBoxContainer
{
    private readonly MapCatalog _maps;
    private readonly Action<string> _choose;
    private readonly List<LightMapTile> _tiles = [];
    private readonly List<(MapPlaylist Group, LightButton Button)> _groupButtons = [];
    private readonly HFlowContainer _groups = new() { Name = "Groups" };
    private readonly GridContainer _grid = new() { Name = "MapGrid" };
    private readonly ScrollContainer _scroll;
    private readonly Label _noMaps;
    private string _group = MapCatalog.AllMapsPlaylist, _wanted = string.Empty, _chosen;
    private bool _compact;
    private float _gridWidth;
    private int _reveal = -1;

    public LightMapPicker() : this(new MapCatalog(), [], string.Empty, static _ => { }, static () => { }) { }

    /// <param name="choose">Called when another map is chosen.</param>
    /// <param name="again">Called when the chosen map is pressed again.</param>
    public LightMapPicker(MapCatalog maps, IReadOnlyList<(string Id, string Title)> list, string chosen, Action<string> choose, Action again)
    {
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(again);
        _maps = maps;
        _choose = choose;
        _chosen = chosen;
        Name = "Maps";
        SizeFlagsVertical = SizeFlags.ExpandFill;
        Random = new LightButton("RandomMap", PickRandom, UiLight.Slate) { Text = "Random map", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        Search = new LineEdit { Name = "MapSearch", ClearButtonEnabled = true, MaxLength = 40, TooltipText = "Search by map name or code", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        UiLight.StyleField(Search);
        Search.TextChanged += text =>
        {
            _wanted = text.Trim();
            ShowMaps();
        };
        Search.TextSubmitted += _ => ShownTiles.FirstOrDefault()?.GrabFocus();

        _groups.AddThemeConstantOverride("h_separation", 6);
        _groups.AddThemeConstantOverride("v_separation", 6);
        AddChild(_groups);
        IReadOnlyList<MapPlaylist> groups = maps.GetMapFilters();
        foreach (MapPlaylist group in groups)
        {
            var button = new LightButton("Group" + _groupButtons.Count, () => ChooseGroup(group.Name), UiLight.Slate) { Text = group.Name, TooltipText = group.Description };
            _groupButtons.Add((group, button));
            _groups.AddChild(button);
        }

        _groups.Visible = groups.Count > 1;
        if (groups.Any(g => g.Name == SettingsStore.Current.ActiveMapPlaylist)) _group = SettingsStore.Current.ActiveMapPlaylist;
        _scroll = new ScrollContainer
        {
            Name = "MapScroll",
            SizeFlagsVertical = SizeFlags.ExpandFill,
            // The tiles' last width must not stop the page from getting narrower.
            HorizontalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            FollowFocus = true,
        };
        UiLight.StyleScroll(_scroll);
        _scroll.AddChild(_grid);
        AddChild(_scroll);
        _noMaps = UiLight.Label("NoMaps", string.Empty, 19, UiLight.Note);
        _noMaps.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _noMaps.SizeFlagsVertical = SizeFlags.ExpandFill;
        AddChild(_noMaps);

        // The catalog's own order first, then maps it does not list.
        var titles = list.ToDictionary(m => m.Id, m => m.Title, StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> order = maps.GetHostMaps().Select(m => m.Id).Where(titles.ContainsKey);
        if (maps.GetHostMaps().Count == 0) order = list.Select(m => m.Id);
        if (!order.Contains(chosen, StringComparer.OrdinalIgnoreCase)) order = order.Prepend(chosen);
        // Some maps have several versions with the same name.
        HashSet<string> shared = [.. titles.Keys.GroupBy(Spoken).Where(g => g.Count() > 1).Select(g => g.Key)];
        foreach (string id in order.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string title = Spoken(id);
            var tile = new LightMapTile(id, title, () =>
            {
                if (string.Equals(_chosen, id, StringComparison.OrdinalIgnoreCase)) again();
                else _choose(id);
            }, shared.Contains(title));
            _tiles.Add(tile);
            _grid.AddChild(tile);
        }

        ShowMaps();

        string Spoken(string id) => titles.GetValueOrDefault(id, id) is var name && name == id ? id : MenuSessions.Spoken(name);
    }

    public LineEdit Search { get; }

    public LightButton Random { get; }

    public IReadOnlyList<LightMapTile> ShownTiles => [.. _tiles.Where(t => t.Visible)];

    public string ChosenTitle => _tiles.FirstOrDefault(IsChosen)?.Title ?? _chosen;

    /// <summary>The chosen map if it is shown, else the first one.</summary>
    public LightMapTile? Current => _tiles.FirstOrDefault(t => t.Visible && IsChosen(t)) ?? ShownTiles.FirstOrDefault();

    public IEnumerable<(Control Entry, Control[] Parts)> TabGroups()
    {
        if (_groups.Visible) yield return (_groupButtons.FirstOrDefault(g => g.Group.Name == _group).Button ?? _groupButtons[0].Button, [_groups]);
        if (Current is { } tile) yield return (tile, [_grid]);
    }

    private bool IsChosen(LightMapTile tile) => string.Equals(tile.Map, _chosen, StringComparison.OrdinalIgnoreCase);

    /// <summary>Marks the session's map.</summary>
    public void Choose(string map)
    {
        _chosen = map;
        foreach (LightMapTile tile in _tiles) tile.Mark(IsChosen(tile) ? LightEdge.Bottom : LightEdge.None);
    }

    private void ChooseGroup(string name)
    {
        _group = name;
        HostScreen.RememberPlaylist(name);
        ShowMaps();
    }

    public void PickRandom()
    {
        LightMapTile[] others = [.. ShownTiles.Where(t => !IsChosen(t))];
        if (others.Length == 0) return;
        _choose(others[System.Random.Shared.Next(others.Length)].Map);
        // The button keeps the focus so it can be pressed again.
        Reveal();
    }

    /// <summary>Scrolls to the chosen map once the list has its layout.</summary>
    public void Reveal() => _reveal = 0;

    private void ShowMaps()
    {
        MapPlaylist? group = _group == MapCatalog.AllMapsPlaylist ? null : _groupButtons.Select(g => g.Group).FirstOrDefault(g => g.Name == _group);
        foreach (LightMapTile tile in _tiles)
        {
            tile.Visible = (group is null || group.Maps.Contains(tile.Map, StringComparer.OrdinalIgnoreCase)) &&
                (_wanted.Length == 0 || tile.Title.Contains(_wanted, StringComparison.OrdinalIgnoreCase) || tile.Map.Contains(_wanted, StringComparison.OrdinalIgnoreCase));
        }

        foreach ((MapPlaylist g, LightButton button) in _groupButtons) button.Mark(g.Name == _group ? LightEdge.Bottom : LightEdge.None);
        int shown = ShownTiles.Count;
        _scroll.Visible = shown > 0;
        _noMaps.Visible = shown == 0;
        _noMaps.Text = _wanted.Length > 0 ? "No map here is called “" + _wanted + "”. Try another name or choose All." : "No map of this group is installed.";
        int all = group is null ? _tiles.Count : _tiles.Count(t => group.Maps.Contains(t.Map, StringComparer.OrdinalIgnoreCase));
        Search.PlaceholderText = _compact ? "Search" : all == 1 ? "Search 1 map" : string.Create(CultureInfo.InvariantCulture, $"Search {all} maps");
        Reveal();
    }

    public void Fit(bool compact)
    {
        _compact = compact;
        AddThemeConstantOverride("separation", compact ? 8 : 14);
        Random.Text = compact ? "Random" : "Random map";
        Size(Random, compact ? 36f : 48f, compact ? 10f : 20f, compact ? 15 : 17);
        foreach ((_, LightButton button) in _groupButtons) Size(button, compact ? 32f : 42f, compact ? 10f : 16f, compact ? 14 : 17);
        Search.CustomMinimumSize = new Vector2(compact ? 140f : 230f, compact ? 36f : 48f);
        Search.AddThemeFontSizeOverride("font_size", compact ? 15 : 17);
        _noMaps.AddThemeFontSizeOverride("font_size", compact ? 16 : 19);
        _gridWidth = 0f;
        ShowMaps();

        static void Size(LightButton button, float tall, float padding, int font)
        {
            button.CustomMinimumSize = new Vector2(0f, tall);
            button.Padding = padding;
            button.AddThemeFontSizeOverride("font_size", font);
            button.Relight();
        }
    }

    /// <summary>Adapts to the width, scrolls to the chosen map and loads the pictures. Call every frame.</summary>
    public void Process()
    {
        FitGrid();
        // The list needs a few frames for its layout before it can scroll to the chosen map.
        if (_reveal >= 0 && ++_reveal == 4)
        {
            _reveal = -1;
            if (_scroll.IsVisibleInTree() && _tiles.FirstOrDefault(t => t.Visible && IsChosen(t)) is { } tile) _scroll.EnsureControlVisible(tile);
        }

        // Two pictures a frame, visible ones first. The page then opens at once.
        if (!_scroll.IsVisibleInTree() || _reveal >= 0) return;
        Rect2 view = _scroll.GetGlobalRect();
        foreach (LightMapTile tile in _tiles.Where(t => !t.Loaded && t.Visible).OrderBy(t => view.Intersects(t.GetGlobalRect()) ? 0 : 1).Take(2))
            tile.Load(MapImages.Wide(_maps, tile.Map));
    }

    private void FitGrid()
    {
        // Reserve the scroll bar's width so that nothing moves when it appears.
        float room = _scroll.Size.X - 14f;
        if (room < 100f || Mathf.IsEqualApprox(room, _gridWidth)) return;
        _gridWidth = room;
        int space = _compact ? 8 : 12, columns = Math.Max(1, (int)((room + space) / (_compact ? 150f : 216f)));
        _grid.Columns = columns;
        _grid.AddThemeConstantOverride("h_separation", space);
        _grid.AddThemeConstantOverride("v_separation", space);
        float wide = MathF.Floor((room - ((columns - 1) * space)) / columns);
        foreach (LightMapTile tile in _tiles) tile.Fit(wide, _compact);
        Reveal();
    }
}
