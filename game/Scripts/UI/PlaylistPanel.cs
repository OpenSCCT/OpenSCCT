using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Server;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The map playlist (docs/MENUS.md): the maps in their order at the left, the chosen one's mode and place at the right. It
/// opens over Create a session and over the lobby's Match rules. Nothing changes until Save playlist.
/// </summary>
public sealed partial class PlaylistPanel : BotDialog
{
    private readonly PlaylistEditModel _model;
    private readonly MapCatalog _maps;
    private readonly IReadOnlyList<(string Id, string Title)> _installed;
    private readonly EGameMode _mode;
    private readonly Action<HostPlaylist> _saved;
    private readonly List<LightOptionRow> _rows = [];
    private readonly System.Random _random = new();
    private HBoxContainer? _columns, _moves;
    private VBoxContainer? _list, _side, _entry;
    private LightScroll? _scroll;
    private Label? _none, _name, _modeCaption, _missing;
    private LightValueRow? _on, _repeat;
    private LightChoices? _modes;
    private LightButton? _add, _shuffle, _clear, _up, _down, _remove;

    /// <param name="installed">The maps a session can be made on.</param>
    /// <param name="mode">The mode a new entry gets when its map has it.</param>
    public PlaylistPanel(HostPlaylist playlist, MapCatalog maps, IReadOnlyList<(string Id, string Title)> installed, Func<string, IReadOnlyList<EGameMode>> modes, EGameMode mode,
        Action<HostPlaylist> saved) : base("MapPlaylist", "Map playlist")
    {
        var ids = new HashSet<string>(installed.Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
        _model = new PlaylistEditModel(playlist, ids.Contains, modes);
        (_maps, _installed, _mode, _saved) = (maps, installed, mode, saved);
    }

    /// <summary>The list as it is edited (tests).</summary>
    internal PlaylistEditModel Model => _model;

    protected override Vector2 LightSize => new(1180f, 740f);

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, "After a match or a series, the session goes to the next map of the list.");
        _add = window.HeadButton("AddMaps", "Add maps", () => { if (!Covered) AddChild(new PlaylistAddDialog(_model, _maps, _installed, _mode)); });
        _shuffle = window.HeadButton("ShufflePlaylist", "Shuffle", () => _model.Shuffle(_random));
        _clear = window.HeadButton("ClearPlaylist", "Remove all", () =>
        {
            _model.Clear();
            _add!.GrabFocus();
        });
        window.FootButton("PlaylistCancel", "Cancel", RequestClose);
        window.FootButton("PlaylistSave", "Save playlist", Save, main: true);

        _columns = new HBoxContainer { Name = "Columns", SizeFlagsVertical = SizeFlags.ExpandFill };
        window.Body.AddChild(_columns);
        _none = LightWindow.Words("NoMaps", UiLight.Note);
        _none.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        LightWindow.Write(_none, "The playlist is empty. Add maps one by one, or take a ready-made playlist.");
        _columns.AddChild(_none);
        _list = new VBoxContainer { Name = "List", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _scroll = new LightScroll("ListScroll", _list) { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _columns.AddChild(_scroll);
        _side = new VBoxContainer { Name = "Side" };
        _columns.AddChild(_side);
        _on = new LightValueRow("PlaylistOn", () => _model.SetOn(!_model.Playlist.On));
        _repeat = new LightValueRow("PlaylistRepeat", () => _model.SetRepeat(!_model.Playlist.Repeat));
        _side.AddChild(_on);
        _side.AddChild(_repeat);
        _entry = new VBoxContainer { Name = "Entry" };
        _side.AddChild(_entry);
        _name = UiLight.Trimmed(UiLight.Label("EntryName", string.Empty, 22, UiLight.Text, UiLight.Bold));
        _entry.AddChild(_name);
        _missing = LightWindow.Words("EntryMissing", UiLight.Text);
        _entry.AddChild(_missing);
        _modeCaption = UiLight.Label("EntryModeCaption", "Mode", 16, UiLight.Dim);
        _entry.AddChild(_modeCaption);
        _modes = new LightChoices("EntryMode", at => _model.SetMode(_model.Modes(_model.Entry!)[at]));
        _entry.AddChild(_modes);
        _moves = new HBoxContainer { Name = "Moves" };
        _entry.AddChild(_moves);
        _up = Move("MoveUp", "Move up", () => _model.Move(-1));
        _down = Move("MoveDown", "Move down", () => _model.Move(1));
        _remove = Move("RemoveMap", "Remove", () =>
        {
            _model.Remove();
            if (_model.Entry is null) _add!.GrabFocus();
        });

        window.Groups = () => _model.Entry is null ? [] : [(_rows[_model.Selected], [_scroll]), (_on, [_on, _repeat]), (_modes.Current!, [_entry])];
        window.Home = () => _model.Entry is null ? _add : _rows[_model.Selected];
        window.Fitted = Fit;
        _model.Changed += Refresh;
        Refresh();
        window.Refit();
        window.Home()?.GrabFocus();

        LightButton Move(string name, string text, Action pressed)
        {
            var button = new LightButton(name, pressed, UiLight.Line) { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _moves!.AddChild(button);
            return button;
        }
    }

    public override void _ExitTree()
    {
        _model.Changed -= Refresh;
        base._ExitTree();
    }

    private void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact;
        _columns!.AddThemeConstantOverride("separation", compact ? 12 : 24);
        _list!.AddThemeConstantOverride("separation", compact ? 3 : 5);
        _side!.CustomMinimumSize = new Vector2(compact ? 330f : size == PlayRowSize.Medium ? 430f : 470f, 0f);
        _side.AddThemeConstantOverride("separation", compact ? 5 : 8);
        _entry!.AddThemeConstantOverride("separation", compact ? 5 : 9);
        _moves!.AddThemeConstantOverride("separation", compact ? 5 : 8);
        foreach (LightOptionRow row in _rows) row.Fit(compact);
        foreach (LightValueRow row in new[] { _on!, _repeat! }) row.Fit(compact);
        _modes!.Fit(compact);
        _name!.AddThemeFontSizeOverride("font_size", compact ? 17 : 22);
        _modeCaption!.AddThemeFontSizeOverride("font_size", compact ? 14 : 16);
        _missing!.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
        foreach (LightButton button in new[] { _up!, _down!, _remove! }) LightWindow.Sized(button, compact ? 34f : 44f, 4f, compact ? 14 : 17);
        _none!.CustomMinimumSize = new Vector2(compact ? 640f : 760f, 0f);
        _none.AddThemeFontSizeOverride("font_size", compact ? 16 : 20);
    }

    private string Title(string map) => MenuSessions.Spoken(MapTitles.Of(_maps, map));

    private void Refresh()
    {
        IReadOnlyList<PlaylistEntry> entries = _model.Playlist.Entries;
        bool listed = GetViewport().GuiGetFocusOwner() is { } owner && _list!.IsAncestorOf(owner);
        while (_rows.Count < entries.Count)
        {
            int at = _rows.Count;
            var row = new LightOptionRow("Entry" + at, () => Press(at));
            row.Fit(Window!.Compact);
            _rows.Add(row);
            _list!.AddChild(row);
        }

        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].Visible = i < entries.Count;
            if (i >= entries.Count) continue;
            bool here = _model.IsInstalled(entries[i]);
            _rows[i].Set($"{i + 1}. {Title(entries[i].Map)}", LobbySetup.ModeName(entries[i].Mode), here ? string.Empty : "Not installed. It will be skipped.", quiet: !here);
            _rows[i].Mark(i == _model.Selected ? LightEdge.Left : LightEdge.None);
        }

        _none!.Visible = entries.Count == 0;
        _scroll!.Visible = _side!.Visible = entries.Count > 0;
        _shuffle!.Disabled = entries.Count < 2;
        _clear!.Disabled = entries.Count == 0;
        _add!.Disabled = _model.Playlist.IsFull;
        _on!.Set("Play the playlist", LightRules.OnOff(_model.Playlist.On));
        _repeat!.Set("Start over after the last map", LightRules.OnOff(_model.Playlist.Repeat));
        if (_model.Entry is not { } entry) return;
        _name!.Text = Title(entry.Map);
        LightWindow.Write(_missing!, _model.IsInstalled(entry) ? null : "This map is not installed here. It will be skipped.");
        IReadOnlyList<EGameMode> modes = _model.Modes(entry);
        _modes!.Set([.. modes.Select(LobbySetup.ModeName)], modes.ToList().IndexOf(entry.Mode));
        _up!.Disabled = !_model.CanMove(-1);
        _down!.Disabled = !_model.CanMove(1);
        if (listed) _rows[_model.Selected].GrabFocus();
    }

    /// <summary>The first press chooses a map, the second goes on to its mode.</summary>
    private void Press(int at)
    {
        if (at == _model.Selected) _modes!.Current?.GrabFocus();
        else _model.Select(at);
    }

    private void Save()
    {
        if (Covered) return;
        Close();
        if (_model.IsChanged) _saved(_model.Playlist);
    }

    protected override void RequestClose()
    {
        if (_model.IsChanged)
            ConfirmBox.Open(this, new ConfirmBox { Question = "Discard the changes to the playlist?", YesCaption = "Discard", NoCaption = "Keep editing", Yes = Close });
        else Close();
    }
}

/// <summary>Adds maps to the playlist: the ready-made playlists first, then every installed map. It stays open for more.</summary>
public sealed partial class PlaylistAddDialog(PlaylistEditModel model, MapCatalog maps, IReadOnlyList<(string Id, string Title)> installed, EGameMode mode) : BotDialog("AddToPlaylist", "Add maps")
{
    protected override Vector2 LightSize => new(860f, 700f);

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, "Press a map to add it at the end. Press a ready-made playlist to add all of its maps.");
        var list = new VBoxContainer { Name = "List", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var scroll = new LightScroll("ListScroll", list);
        window.Body.AddChild(scroll);
        var rows = new List<LightOptionRow>();
        var titles = new List<Label>();
        Title("Ready-made playlists");
        foreach (MapPlaylist ready in MapPlaylists.ReadyMade(maps))
        {
            LightOptionRow row = Row("Ready" + rows.Count, () => Said(model.Add(ready), MapPlaylists.Title(ready)));
            row.Set(MapPlaylists.Title(ready), SessionPresetWords.Count(ready.Maps.Count, "map"),
                LobbySetup.ModeName(ready.Mode) + (ready.Missing.Count > 0 ? $". {ready.Missing.Count} more not installed." : string.Empty));
        }

        Title("Maps");
        foreach ((string id, string title) in installed)
        {
            string name = MenuSessions.Spoken(title);
            LightOptionRow row = Row("Add_" + id, () => Said(model.Add(id, mode) ? 1 : 0, name));
            row.Set(name, id == title ? string.Empty : id);
        }

        window.FootButton("AddDone", "Done", RequestClose, main: true);
        window.Groups = () => [(rows[0], [scroll])];
        window.Home = () => rows[0];
        window.Fitted = size =>
        {
            bool compact = size == PlayRowSize.Compact;
            list.AddThemeConstantOverride("separation", compact ? 3 : 5);
            foreach (LightOptionRow row in rows) row.Fit(compact);
            foreach (Label title in titles) title.AddThemeFontSizeOverride("font_size", compact ? 17 : 20);
        };
        window.Refit();
        rows[0].GrabFocus();

        void Title(string text)
        {
            Label title = UiLight.Label("Section", text, 20, UiLight.Text, UiLight.Bold);
            titles.Add(title);
            list.AddChild(title);
        }

        LightOptionRow Row(string name, Action pressed)
        {
            var row = new LightOptionRow(name, pressed);
            rows.Add(row);
            list.AddChild(row);
            return row;
        }

        void Said(int added, string what) => Tell(window.Status, added == 0 ? $"The playlist is full. {HostPlaylist.MaxEntries} maps are the most."
            : $"{what} added. The playlist has {SessionPresetWords.Count(model.Playlist.Entries.Count, "map")}.");
    }
}
