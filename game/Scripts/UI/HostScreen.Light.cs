using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Create a session page of the "In the light" look (docs/MENUS.md): the maps as pictures, the choices most sessions
/// need beside them and every other rule under More rules, which takes the place of the maps. The rules and the way to
/// host are Create Session's own. What was set stays while the game runs, so leaving the page asks nothing.
/// </summary>
public partial class HostScreen
{
    private const int LowestPort = 1024;

    /// <summary>What was set and not hosted yet, while the game runs.</summary>
    private sealed record Kept(LobbySetup Setup, bool PlayersChosen, string Password, SessionAccess Access, HostDraft Hosting);

    private static Kept? _kept;

    private bool _light, _rulesOpen;
    private PlayRowSize? _lightSize;
    private float _gridWidth;
    private Kept? _saved;
    private MapCatalog? _maps;
    private string _hostName = string.Empty, _masterUrl = string.Empty, _portText = string.Empty, _typedPassword = string.Empty;
    private bool _isListed, _isUpnp, _needsAccount;
    private SessionAccess _access;
    private string _group = MapCatalog.AllMapsPlaylist, _wanted = string.Empty;
    private int _reveal = -1;

    private LightTopBar? _topBar;
    private PanelContainer? _footer, _side;
    private HBoxContainer? _main;
    private VBoxContainer? _left, _mapsView, _rulesView, _settings, _sideColumn;
    private HBoxContainer? _head;
    private HFlowContainer? _groups;
    private ScrollContainer? _mapScroll;
    private BoxContainer? _rulesColumns;
    private GridContainer? _grid;
    private MarginContainer? _sideMargin;
    private Label? _heading, _noMaps, _accessHint, _summary, _hostingNote, _voiceNote;
    private LineEdit? _search, _passwordField;
    private LightChoices? _modes, _accessChoices, _places;
    private LightValueRow? _moreRules, _bots, _skill, _listedRow, _upnpRow, _accountsRow, _recordRow;
    private LightButton? _random, _reset, _closeRules;
    private MenuDashboardService? _data;
    private IDisposable? _watch;
    private readonly List<LightMapTile> _tiles = [];
    private readonly List<(MapPlaylist Group, LightButton Button)> _groupButtons = [];
    private readonly Dictionary<SessionRow, LightStepper> _steppers = [];
    private readonly Dictionary<SessionRow, LightValueRow> _switches = [];
    private readonly List<Label> _captions = [], _sections = [];
    private readonly List<LineEdit> _fields = [];
    private readonly List<(Label Cap, string Keyboard, string Pad, Label? Text)> _keys = [];
    private LightButton? _back;

    /// <summary>The map tiles as shown (tests).</summary>
    internal IReadOnlyList<LightMapTile> ShownTiles => [.. _tiles.Where(t => t.Visible)];

    internal bool RulesOpen => _rulesOpen;

    internal string Summary => _summary?.Text ?? string.Empty;

    /// <summary>Forgets what was set and not hosted (tests).</summary>
    internal static void ForgetDraft() => _kept = null;

    private void BuildLightPage()
    {
        _light = true;
        BuildCanvas(responsive: true);
        _maps = OnlineService.Get(GetTree()).Catalog.Maps;
        List<(string Id, string Title)> list = Installed(_maps);
        OnlineSettings s = OnlineSettings.Current;
        _saved = new Kept(StartSetup(s, _maps, list), s.HostPlayersChosen, s.HostPassword, SessionDraft.AccessOf(s.HostOffline, s.HostPassword),
            new HostDraft(s.HostOffline, s.HostName.Length > 0 ? s.HostName : SettingsStore.Current.PlayerName + "’s game", s.HostPort, s.MasterUrl,
                s.HostListed, s.HostUpnp, s.HostRequireAccounts, s.RecordDemos));
        Kept start = _kept is { } kept && _maps.FindMap(kept.Setup.Map) is not null ? kept : _saved;
        Model = new CreateSessionModel(list, _maps.GetMapSettings, start.Setup, map => _maps.GetCatalogEntry(map)?.StatedPlayers, start.PlayersChosen);
        _access = start.Access;
        _typedPassword = start.Password;
        _hostName = start.Hosting.Name;
        _portText = start.Hosting.Port.ToString(CultureInfo.InvariantCulture);
        _masterUrl = start.Hosting.Master;
        (_isListed, _isUpnp, _needsAccount) = (start.Hosting.Listed, start.Hosting.Upnp, start.Hosting.RequireAccounts);
        // The model may correct a saved rule. That is not a change of the player's.
        _saved = _saved with { Setup = new CreateSessionModel(list, _maps.GetMapSettings, _saved.Setup, null, playersChosen: true).Setup };

        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base, MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(ground);
        _topBar = new LightTopBar(LightTab.Play, () => FrontEnd.ShowServerBrowser(GetTree()));
        PageCanvas.AddChild(_topBar);
        _main = new HBoxContainer { Name = "Main", AnchorRight = 1f, AnchorBottom = 1f };
        PageCanvas.AddChild(_main);
        _left = new VBoxContainer { Name = "Left", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _main.AddChild(_left);
        BuildHead();
        BuildMaps(list);
        BuildSide();
        BuildRules();
        BuildKeys();
        _data = MenuDashboardService.Get(GetTree());
        _data.Changed += ShowTopBar;
        _watch = _data.Watch();
        ShowTopBar();
        Model.Changed += RefreshLight;
        FitLight();
        ShowMaps();
        RefreshLight();
        FocusMap();
    }

    private void LeaveLight()
    {
        if (Model is not null) Model.Changed -= RefreshLight;
        if (_data is not null) _data.Changed -= ShowTopBar;
        _watch?.Dispose();
        _watch = null;
        if (Model is null || _saved is null) return;
        // A session that is being created is in the settings already.
        var now = new Kept(Model.Setup, Model.PlayersChosen, _typedPassword, _access, LightDraft());
        _kept = _creating || now == _saved ? null : now;
    }

    private void ShowTopBar() => _topBar!.Show(_data!);

    private HostDraft LightDraft() => new(_access == SessionAccess.Offline, _hostName, PortNumber ?? OnlineSettings.Current.HostPort, _masterUrl, _isListed,
        _isUpnp, _needsAccount, OnlineSettings.Current.RecordDemos);

    private int? PortNumber => int.TryParse(_portText, NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is >= LowestPort and <= 65535 ? port : null;

    // ---- the maps ---------------------------------------------------------------------------------------------------

    private void BuildHead()
    {
        _head = new HBoxContainer { Name = "Head" };
        _head.AddThemeConstantOverride("separation", 10);
        _heading = UiLight.Trimmed(UiLight.Label("Heading", "Create a session", 38, UiLight.Text, UiLight.Wide));
        _head.AddChild(_heading);
        _random = HeadButton("RandomMap", "Random map", PickRandom);
        _search = Field("MapSearch", string.Empty, text =>
        {
            _wanted = text.Trim();
            ShowMaps();
        });
        _search.ClearButtonEnabled = true;
        _search.MaxLength = 40;
        _search.TooltipText = "Search by map name or code";
        _search.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _search.TextSubmitted += _ => ShownTiles.FirstOrDefault()?.GrabFocus();
        _head.AddChild(_search);
        _reset = HeadButton("MapDefaults", "Map defaults", () => Model!.ResetToMap());
        _reset.TooltipText = "Takes the map’s own rules back";
        _closeRules = HeadButton("CloseRules", "Back to maps", () => OpenRules(false));
        _reset.Visible = _closeRules.Visible = false;
        _left!.AddChild(_head);

        LightButton HeadButton(string name, string text, Action pressed)
        {
            var button = new LightButton(name, pressed, UiLight.Slate) { Text = text, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            _head!.AddChild(button);
            return button;
        }
    }

    private void BuildMaps(List<(string Id, string Title)> list)
    {
        _mapsView = new VBoxContainer { Name = "Maps", SizeFlagsVertical = SizeFlags.ExpandFill };
        _left!.AddChild(_mapsView);
        _groups = new HFlowContainer { Name = "Groups" };
        _groups.AddThemeConstantOverride("h_separation", 6);
        _groups.AddThemeConstantOverride("v_separation", 6);
        _mapsView.AddChild(_groups);
        IReadOnlyList<MapPlaylist> groups = _maps!.GetMapFilters();
        foreach (MapPlaylist group in groups)
        {
            var button = new LightButton("Group" + _groupButtons.Count, () => ChooseGroup(group.Name), UiLight.Slate)
            {
                Text = group.Name,
                TooltipText = group.Description,
            };
            _groupButtons.Add((group, button));
            _groups.AddChild(button);
        }

        _groups.Visible = groups.Count > 1;
        if (groups.Any(g => g.Name == SettingsStore.Current.ActiveMapPlaylist)) _group = SettingsStore.Current.ActiveMapPlaylist;
        _mapScroll = new ScrollContainer
        {
            Name = "MapScroll",
            SizeFlagsVertical = SizeFlags.ExpandFill,
            // The tiles' last width must not keep the page from getting narrower.
            HorizontalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            FollowFocus = true,
        };
        UiLight.StyleScroll(_mapScroll);
        _grid = new GridContainer { Name = "MapGrid" };
        _mapScroll.AddChild(_grid);
        _mapsView.AddChild(_mapScroll);
        _noMaps = UiLight.Label("NoMaps", string.Empty, 19, UiLight.Note);
        _noMaps.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _noMaps.SizeFlagsVertical = SizeFlags.ExpandFill;
        _mapsView.AddChild(_noMaps);

        // The catalog's own order first, then maps it does not list.
        var titles = list.ToDictionary(m => m.Id, m => m.Title, StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> order = _maps.GetHostMaps().Select(m => m.Id).Where(titles.ContainsKey);
        if (_maps.GetHostMaps().Count == 0) order = list.Select(m => m.Id);
        if (!order.Contains(Model!.Setup.Map, StringComparer.OrdinalIgnoreCase)) order = order.Prepend(Model.Setup.Map);
        // The game has several versions of some maps under one name.
        HashSet<string> shared = [.. titles.Keys.GroupBy(Spoken).Where(g => g.Count() > 1).Select(g => g.Key)];
        foreach (string id in order.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string title = Spoken(id);
            var tile = new LightMapTile(id, title, () => ChooseMap(id), shared.Contains(title));
            _tiles.Add(tile);
            _grid.AddChild(tile);
        }

        string Spoken(string id) => titles.GetValueOrDefault(id, id) is var name && name == id ? id : MenuSessions.Spoken(name);
    }

    private void ChooseGroup(string name)
    {
        _group = name;
        RememberPlaylist(name);
        ShowMaps();
    }

    /// <summary>Another map takes its own rules. A press on the chosen one goes on to the large button.</summary>
    private void ChooseMap(string id)
    {
        if (string.Equals(Model!.Setup.Map, id, StringComparison.OrdinalIgnoreCase)) HostButton!.GrabFocus();
        else Model.SelectMap(id);
    }

    private void PickRandom()
    {
        LightMapTile[] others = [.. ShownTiles.Where(t => !Chosen(t))];
        if (others.Length == 0) return;
        LightMapTile tile = others[Random.Shared.Next(others.Length)];
        Model!.SelectMap(tile.Map);
        // The button keeps the focus, for another try.
        _reveal = 0;
    }

    private bool Chosen(LightMapTile tile) => string.Equals(tile.Map, Model!.Setup.Map, StringComparison.OrdinalIgnoreCase);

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
        _mapScroll!.Visible = shown > 0;
        _noMaps!.Visible = shown == 0;
        _noMaps.Text = _wanted.Length > 0 ? "No map here is called “" + _wanted + "”. Try another name or choose All." : "No map of this group is installed.";
        int all = group is null ? _tiles.Count : _tiles.Count(t => group.Maps.Contains(t.Map, StringComparer.OrdinalIgnoreCase));
        _search!.PlaceholderText = _lightSize == PlayRowSize.Compact ? "Search" : all == 1 ? "Search 1 map" : string.Create(CultureInfo.InvariantCulture, $"Search {all} maps");
        _reveal = 0;
    }

    private void FocusMap()
    {
        Control target = _tiles.FirstOrDefault(t => t.Visible && Chosen(t)) ?? ShownTiles.FirstOrDefault() ?? (Control)HostButton!;
        target.GrabFocus();
        _reveal = 0;
    }

    // ---- the settings beside them -----------------------------------------------------------------------------------

    private void BuildSide()
    {
        _side = new PanelContainer { Name = "Side" };
        _side.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        _main!.AddChild(_side);
        _sideMargin = new MarginContainer { Name = "Margin" };
        _side.AddChild(_sideMargin);
        _sideColumn = new VBoxContainer { Name = "Column" };
        _sideMargin.AddChild(_sideColumn);
        _settings = new VBoxContainer { Name = "Settings", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _sideColumn.AddChild(new LightScroll("SettingsScroll", _settings));

        _modes = Choices("Mode", "Mode", at => Model!.SelectMode(Modes()[at]));
        _accessChoices = Choices("Access", "Who can join", at => ChooseAccess((SessionAccess)at));
        _passwordField = Field("Password", string.Empty, text =>
        {
            string allowed = CreateSessionModel.FilterPassword(text);
            if (allowed != text)
            {
                int caret = _passwordField!.CaretColumn - (text.Length - allowed.Length);
                _passwordField.Text = allowed;
                _passwordField.CaretColumn = Math.Max(0, caret);
            }

            _typedPassword = allowed;
        });
        _passwordField.MaxLength = LobbySetup.MaxPasswordLength;
        _passwordField.Text = _typedPassword;
        _passwordField.TextSubmitted += _ => HostButton!.GrabFocus();
        _settings.AddChild(_passwordField);
        _accessHint = LightNote("AccessHint");
        _settings.AddChild(_accessHint);
        _places = Choices("Places", "Empty places", ChoosePlaces);
        foreach (SessionRow row in new[] { SessionRow.MaxPlayers, SessionRow.BotsPerSide, SessionRow.SpyBots, SessionRow.MercBots, SessionRow.TimeLimit })
            _settings.AddChild(Stepper(row));

        _moreRules = new LightValueRow("MoreRules", () => OpenRules(!_rulesOpen));
        _sideColumn.AddChild(Rule());
        _sideColumn.AddChild(_moreRules);
        _sideColumn.AddChild(Rule());
        _summary = UiLight.Label("Summary", string.Empty, 17, UiLight.Note);
        _status = UiLight.Label("Status", string.Empty, 17, UiLight.Text);
        _status.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Line, 12f, 7f));
        _status.Visible = false;
        _summary.AutowrapMode = _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _sideColumn.AddChild(_summary);
        _sideColumn.AddChild(_status);
        var create = new LightButton("Host", CreateLight, UiLight.Line) { Text = "Create session" };
        if (UiLight.Bold is { } bold) create.AddThemeFontOverride("font", bold);
        HostButton = create;
        _sideColumn.AddChild(create);

        LightChoices Choices(string name, string caption, Action<int> chosen)
        {
            Label label = UiLight.Label(name + "Caption", caption, 16, UiLight.Dim);
            _captions.Add(label);
            _settings!.AddChild(label);
            var choices = new LightChoices(name, chosen);
            _settings.AddChild(choices);
            return choices;
        }

        static ColorRect Rule() => new() { Color = UiLight.Line, CustomMinimumSize = new Vector2(0f, 1f), MouseFilter = MouseFilterEnum.Ignore };
    }

    private void ChooseAccess(SessionAccess access)
    {
        _access = access;
        RefreshLight();
        if (access == SessionAccess.Password && _typedPassword.Length == 0) _passwordField!.Edit();
    }

    private void ChoosePlaces(int at)
    {
        LobbySetup s = Model!.Setup;
        BotFill bots = at switch
        {
            0 => BotFill.Fill,
            1 => BotFill.Off,
            _ => s.Bots is BotFill.PerSide or BotFill.Custom ? s.Bots : BotFill.Custom,
        };
        // Exact teams start with somebody in them.
        bool nobody = bots == BotFill.Custom && s is { SpyBots: 0, MercBots: 0 };
        Model.Load(s with { Bots = bots, SpyBots = nobody ? 1 : s.SpyBots, MercBots = nobody ? 1 : s.MercBots });
    }

    // ---- more rules -------------------------------------------------------------------------------------------------

    private void BuildRules()
    {
        _rulesView = new VBoxContainer { Name = "Rules", SizeFlagsVertical = SizeFlags.ExpandFill, Visible = false };
        _left!.AddChild(_rulesView);
        _rulesColumns = new BoxContainer { Name = "Columns", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rulesView.AddChild(new LightScroll("RulesScroll", _rulesColumns));
        VBoxContainer rules = Column("RulesColumn"), hosting = Column("HostingColumn");

        Section(rules, "Round");
        foreach (SessionRow row in new[] { SessionRow.SpyLives, SessionRow.MercLives, SessionRow.Respawn, SessionRow.ActiveDisks, SessionRow.DisksToTake })
            rules.AddChild(Stepper(row));
        rules.AddChild(Switch(SessionRow.Practice));
        rules.AddChild(Switch(SessionRow.Alternate));
        AlternateButton = Open("AlternateMode", "Set alternate rules", OpenAlternate);
        rules.AddChild(AlternateButton);
        Section(rules, "Between matches");
        rules.AddChild(Switch(SessionRow.Revenge));
        rules.AddChild(Stepper(SessionRow.GamesInARow));
        rules.AddChild(Switch(SessionRow.RandomMap));
        rules.AddChild(Switch(SessionRow.AutoBalance));
        Section(rules, "Voice");
        rules.AddChild(Switch(SessionRow.VoiceChat));
        _voiceNote = LightNote("VoiceHint");
        rules.AddChild(_voiceNote);
        rules.AddChild(Switch(SessionRow.VoiceInLobby));

        Section(hosting, "Bots");
        _bots = Switch(SessionRow.Bots);
        _skill = Switch(SessionRow.BotSkill);
        hosting.AddChild(_bots);
        hosting.AddChild(_skill);
        BotsButton = Open("CustomizeBots", "Customize bots", OpenBots);
        hosting.AddChild(BotsButton);
        Section(hosting, "Hosting");
        TextRow(hosting, "ServerName", "Session name", _hostName, 32, text => _hostName = text);
        _listedRow = Toggle("Listed", () => _isListed = !_isListed);
        _accountsRow = Toggle("RequireAccounts", () => _needsAccount = !_needsAccount);
        _upnpRow = Toggle("Upnp", () => _isUpnp = !_isUpnp);
        hosting.AddChild(_listedRow);
        hosting.AddChild(_accountsRow);
        hosting.AddChild(_upnpRow);
        TextRow(hosting, "Port", "UDP port", _portText, 5, text => _portText = text.Trim());
        TextRow(hosting, "Master", "Session server", _masterUrl, 0, text => _masterUrl = text).PlaceholderText = "Empty for this network only";
        _hostingNote = LightNote("ProgressHint");
        hosting.AddChild(_hostingNote);
        Section(hosting, "On this PC");
        // Options has the same switch, so it is kept at once.
        _recordRow = Toggle("RecordDemos", () =>
        {
            OnlineSettings.Current.RecordDemos = !OnlineSettings.Current.RecordDemos;
            OnlineSettings.Current.Save();
        });
        _recordRow.TooltipText = DemoRecordingText.Tooltip;
        hosting.AddChild(_recordRow);

        VBoxContainer Column(string name)
        {
            var column = new VBoxContainer { Name = name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 6);
            _rulesColumns!.AddChild(column);
            return column;
        }

        void Section(VBoxContainer column, string text)
        {
            Label label = UiLight.Label("Section", text, 20, UiLight.Text, UiLight.Bold);
            _sections.Add(label);
            column.AddChild(label);
        }

        LightValueRow Open(string name, string caption, Action pressed)
        {
            var row = new LightValueRow(name, pressed);
            row.Set(caption, "Open");
            return row;
        }

        LightValueRow Toggle(string name, Action change) => new(name, () =>
        {
            change();
            RefreshLight();
        });

        LineEdit TextRow(VBoxContainer column, string name, string caption, string text, int most, Action<string> changed)
        {
            var line = new HBoxContainer { Name = name + "Line" };
            Label label = UiLight.Label(name + "Caption", caption, 18, UiLight.Text);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            label.SizeFlagsStretchRatio = 0.6f;
            label.VerticalAlignment = VerticalAlignment.Center;
            _captions.Add(label);
            LineEdit field = Field(name, text, value =>
            {
                changed(value);
                RefreshLight();
            });
            field.MaxLength = most;
            field.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            line.AddChild(label);
            line.AddChild(field);
            column.AddChild(line);
            return field;
        }
    }

    private void OpenRules(bool open)
    {
        _rulesOpen = open;
        _mapsView!.Visible = _random!.Visible = _search!.Visible = !open;
        _rulesView!.Visible = _reset!.Visible = _closeRules!.Visible = open;
        _heading!.Text = open ? "More rules" : "Create a session";
        RefreshLight();
        if (open) _steppers[SessionRow.SpyLives].Less.GrabFocus();
        else _moreRules!.GrabFocus();
        _reveal = 0;
    }

    private LightStepper Stepper(SessionRow row)
    {
        var stepper = new LightStepper(row.ToString(), by => Model!.Step(row, by));
        _steppers[row] = stepper;
        return stepper;
    }

    private LightValueRow Switch(SessionRow row)
    {
        var button = new LightValueRow(row.ToString(), () => Model!.Step(row, 1));
        _switches[row] = button;
        return button;
    }

    private LineEdit Field(string name, string text, Action<string> changed)
    {
        var field = new LineEdit { Name = name, Text = text };
        UiLight.StyleField(field);
        field.TextChanged += value => changed(value);
        _fields.Add(field);
        return field;
    }

    private static Label LightNote(string name)
    {
        Label note = UiLight.Label(name, string.Empty, 15, UiLight.Dim);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return note;
    }

    // ---- values -----------------------------------------------------------------------------------------------------

    private static string Caption(CreateSessionModel model, SessionRow row) => row switch
    {
        SessionRow.MaxPlayers => "Places",
        SessionRow.TimeLimit => "Minutes",
        SessionRow.BotsPerSide => model.Setup.Mode == EGameMode.GM_MercDeathMatch ? "Bot pairs" : "Bots on each side",
        SessionRow.SpyLives => model.Setup.Mode == EGameMode.GM_MercDeathMatch ? "Kills to win" : "Spy lives",
        SessionRow.MercLives => "Mercenary lives",
        SessionRow.Respawn => "Seconds to respawn",
        SessionRow.ActiveDisks => "Disks on the map",
        SessionRow.DisksToTake => "Disks to take",
        SessionRow.GamesInARow => "Matches in a row",
        SessionRow.Revenge => "Return match, sides swapped",
        SessionRow.RandomMap => "Random map next",
        SessionRow.AutoBalance => "Balance the sides",
        SessionRow.VoiceChat => "Voice chat",
        SessionRow.VoiceInLobby => "Voice in the lobby",
        SessionRow.Practice => "Practice: endless lives, no stats",
        SessionRow.Alternate => "Alternate rules",
        SessionRow.BotSkill => "Bot skill",
        _ => model.Caption(row),
    };

    private void RefreshLight()
    {
        if (Model is not { } model || _summary is null || _recordRow is null) return;
        EGameMode[] modes = Modes();
        _modes!.Set([.. modes.Select(LobbySetup.ModeName)], Array.IndexOf(modes, model.Setup.Mode));
        _accessChoices!.Set(["Everyone", "With password", "Offline"], (int)_access);
        _places!.Set(["Fill with bots", "Leave open", "Set teams"], model.Setup.Bots switch { BotFill.Fill => 0, BotFill.Off => 1, _ => 2 });
        _passwordField!.Visible = _access != SessionAccess.Everyone;
        _passwordField.PlaceholderText = _access == SessionAccess.Offline ? "No password" : "Password";
        bool server = _masterUrl.Trim().Length > 0, online = server && _access != SessionAccess.Offline;
        _accessHint!.Text = SessionDraft.AccessHint(_access, server, _isListed);
        foreach ((SessionRow row, LightStepper stepper) in _steppers)
        {
            stepper.Visible = model.Visible(row);
            string value = model.Text(row);
            stepper.Set(Caption(model, row), value == CreateSessionModel.InfiniteText ? "No limit" : value);
        }

        foreach ((SessionRow row, LightValueRow button) in _switches)
        {
            button.Visible = model.Visible(row);
            button.Set(Caption(model, row), CreateSessionModel.IsCheck(row) ? OnOff(model.Checked(row)) : model.Text(row));
        }

        AlternateButton!.Visible = model.Setup.Alternate.On;
        BotsButton!.Visible = model.Setup.Bots != BotFill.Off;
        _voiceNote!.Text = model.VoiceHint;
        _listedRow!.Set("Show under Find a session", OnOff(_isListed));
        _accountsRow!.Set("Signed-in players only", OnOff(_needsAccount));
        _upnpRow!.Set("Open the router port (UPnP)", OnOff(_isUpnp));
        _recordRow.Set(DemoRecordingText.Label, OnOff(OnlineSettings.Current.RecordDemos));
        // These three work through the session server or the open port, which an offline session has not.
        _listedRow.Visible = _accountsRow.Visible = online;
        _upnpRow.Visible = _access != SessionAccess.Offline;
        _hostingNote!.Text = !online ? "Rounds, achievements and XP are kept on this PC. Nothing counts for your account."
            : AccountSettings.Current.SignedIn ? "Rounds count for your account."
            : "You are signed out, so your rounds are kept on this PC.";
        _moreRules!.Set("More rules", SessionDraft.RulesNote(model));
        _moreRules.Mark(_rulesOpen ? LightEdge.Left : LightEdge.None);
        _summary.Text = SessionDraft.Summary(model, _tiles.FirstOrDefault(Chosen)?.Title ?? model.Setup.Map);
        foreach (LightMapTile tile in _tiles) tile.Mark(Chosen(tile) ? LightEdge.Bottom : LightEdge.None);
        KeepFocus();

        static string OnOff(bool on) => on ? "On" : "Off";
    }

    /// <summary>A change can hide the item in use. The nearest place that is always there takes over.</summary>
    private void KeepFocus()
    {
        if (!IsInsideTree() || GetViewport().GuiGetFocusOwner() is not null || _lightSize is null) return;
        if (_rulesOpen) _closeRules!.GrabFocus();
        else HostButton!.GrabFocus();
    }

    /// <summary>The map's modes in the order every map shows them, Story first.</summary>
    private EGameMode[] Modes() => [.. Model!.Modes.OrderBy(m => MapCatalog.MenuModes.Contains(m) ? MapCatalog.MenuModes.ToList().IndexOf(m) : int.MaxValue)];

    private void CreateLight()
    {
        if (_access == SessionAccess.Password && _typedPassword.Length == 0)
        {
            Say("Type a password first, or let everyone join.");
            _passwordField!.Edit();
            return;
        }

        if (PortNumber is null)
        {
            if (!_rulesOpen) OpenRules(true);
            Say(string.Create(CultureInfo.InvariantCulture, $"The UDP port must be a number from {LowestPort} to 65535."));
            _fields.First(f => f.Name == "Port").Edit();
            return;
        }

        Model!.SetPassword(SessionDraft.PasswordFor(_access, _typedPassword));
        Host();

        void Say(string text)
        {
            _status!.Text = text;
            _status.Show();
        }
    }

    // ---- layout and keys --------------------------------------------------------------------------------------------

    private void BuildKeys()
    {
        _footer = new PanelContainer { Name = "Footer", AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f, GrowVertical = GrowDirection.Begin };
        PageCanvas.AddChild(_footer);
        var line = new HBoxContainer { Name = "Line", Alignment = BoxContainer.AlignmentMode.End };
        line.AddThemeConstantOverride("separation", 9);
        _footer.AddChild(line);
        Hint("Select", "Enter", "A", "Select");
        Hint("Group", "Tab", string.Empty, "Next group");
        Hint("Back", "Esc", "B", null);
        _back = new LightButton("Back", GoBack) { Text = "Back", Padding = 9f };
        _back.AddThemeFontSizeOverride("font_size", 16);
        _back.Relight();
        line.AddChild(_back);

        void Hint(string name, string keyboard, string pad, string? text)
        {
            Label cap = UiLight.KeyCap(keyboard);
            cap.Name = name + "Key";
            line.AddChild(cap);
            Label? label = text is null ? null : UiLight.Label(name + "Text", text + "  ", 16, UiLight.Note);
            if (label is not null) line.AddChild(label);
            _keys.Add((cap, keyboard, pad, label));
        }
    }

    private void GoBack()
    {
        if (_rulesOpen) OpenRules(false);
        else if (FromSessions) FrontEnd.ShowServerBrowser(GetTree());
        else FrontEnd.ShowMainMenu(GetTree());
    }

    private void FitLight()
    {
        float width = LayoutSize.X, height = LayoutSize.Y;
        PlayRowSize size = width < 1240f || height < 700f ? PlayRowSize.Compact : width < 1500f || height < 840f ? PlayRowSize.Medium : PlayRowSize.Wide;
        bool compact = size == PlayRowSize.Compact;
        float edge = compact ? 20f : 48f;
        _topBar!.Fit(compact, edge, width);
        if (_lightSize != size)
        {
            _lightSize = size;
            float foot = compact ? 44f : 56f, gap = compact ? 12f : size == PlayRowSize.Medium ? 18f : 28f;
            _main!.OffsetLeft = edge;
            _main.OffsetRight = -edge;
            _main.OffsetTop = _topBar.OffsetBottom + gap;
            _main.OffsetBottom = -foot - gap;
            _main.AddThemeConstantOverride("separation", compact ? 12 : 28);
            _footer!.OffsetTop = -foot;
            _footer.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, edge));
            _left!.AddThemeConstantOverride("separation", compact ? 8 : 14);
            _mapsView!.AddThemeConstantOverride("separation", compact ? 8 : 14);
            UiLight.Style(_heading!, compact ? 21 : size == PlayRowSize.Medium ? 32 : 38, UiLight.Text, UiLight.Wide);
            foreach (LightButton button in new[] { _random!, _reset!, _closeRules! }) Size(button, compact ? 36f : 48f, compact ? 10f : 20f, compact ? 15 : 17);
            foreach ((_, LightButton button) in _groupButtons) Size(button, compact ? 32f : 42f, compact ? 10f : 16f, compact ? 14 : 17);
            foreach (LineEdit field in _fields)
            {
                field.CustomMinimumSize = new Vector2(field == _search ? compact ? 140f : 230f : 0f, compact ? 36f : field == _search ? 48f : 44f);
                field.AddThemeFontSizeOverride("font_size", compact ? 15 : 17);
            }

            bool medium = size == PlayRowSize.Medium;
            _random!.Text = compact ? "Random" : "Random map";
            foreach (Label caption in _captions) caption.AddThemeFontSizeOverride("font_size", caption.GetParent() == _settings ? compact || medium ? 14 : 16 : compact ? 15 : 18);
            foreach (Label section in _sections) section.AddThemeFontSizeOverride("font_size", compact ? 17 : 20);
            foreach (LightChoices choices in new[] { _modes!, _accessChoices!, _places! }) choices.Fit(compact || size == PlayRowSize.Medium);
            foreach (LightStepper stepper in _steppers.Values) stepper.Fit(compact || (size == PlayRowSize.Medium && stepper.GetParent() == _settings));
            foreach (LightValueRow row in _rulesColumns!.FindChildren("*", nameof(Button), true, false).OfType<LightValueRow>().Append(_moreRules!)) row.Fit(compact || (medium && row == _moreRules));
            _side!.CustomMinimumSize = new Vector2(compact ? 312f : size == PlayRowSize.Medium ? 400f : 500f, 0f);
            int margin = compact ? 12 : medium ? 18 : 28, low = compact ? 10 : medium ? 12 : 22;
            foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _sideMargin!.AddThemeConstantOverride(side, side is "margin_top" or "margin_bottom" ? low : margin);
            _sideColumn!.AddThemeConstantOverride("separation", compact ? 5 : medium ? 6 : 10);
            _settings!.AddThemeConstantOverride("separation", compact ? 4 : medium ? 3 : 7);
            foreach (Label text in new[] { _summary!, _status! })
            {
                text.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 15 : 17);
                text.AddThemeConstantOverride("line_spacing", -4);
            }

            _noMaps!.AddThemeFontSizeOverride("font_size", compact ? 16 : 19);
            foreach (Label note in new[] { _accessHint!, _hostingNote!, _voiceNote! })
            {
                note.AddThemeFontSizeOverride("font_size", compact || medium ? 13 : 15);
                note.AddThemeConstantOverride("line_spacing", -3);
            }


            _rulesColumns.Vertical = compact;
            _rulesColumns.AddThemeConstantOverride("separation", compact ? 10 : 28);
            Size((LightButton)HostButton!, compact ? 46f : medium ? 50f : 64f, 8f, compact ? 18 : 22);
            _gridWidth = 0f;
            ShowMaps();
        }

        // Room for the scroll bar is kept free, so its coming and going moves nothing.
        float room = _mapScroll!.Size.X - 14f;
        if (room < 100f || Mathf.IsEqualApprox(room, _gridWidth)) return;
        _gridWidth = room;
        int space = compact ? 8 : 12, columns = Math.Max(1, (int)((room + space) / (compact ? 150f : 216f)));
        _grid!.Columns = columns;
        _grid.AddThemeConstantOverride("h_separation", space);
        _grid.AddThemeConstantOverride("v_separation", space);
        float wide = MathF.Floor((room - ((columns - 1) * space)) / columns);
        foreach (LightMapTile tile in _tiles) tile.Fit(wide, compact);
        _reveal = 0;

        static void Size(LightButton button, float tall, float padding, int font)
        {
            button.CustomMinimumSize = new Vector2(0f, tall);
            button.Padding = padding;
            button.AddThemeFontSizeOverride("font_size", font);
            button.Relight();
        }
    }

    private void ProcessLight()
    {
        FitLight();
        foreach ((Label cap, string keyboard, string pad, Label? text) in _keys)
        {
            string key = _topBar!.KeyName(keyboard, pad);
            if (cap.Text != key && key.Length > 0) cap.Text = key;
            if (cap.Visible != key.Length > 0) cap.Visible = key.Length > 0;
            if (text is not null) text.Visible = cap.Visible;
        }

        // The list needs a few frames to find its sizes before it can show the chosen map.
        if (_reveal >= 0 && ++_reveal == 4)
        {
            _reveal = -1;
            if (_mapScroll!.IsVisibleInTree() && _tiles.FirstOrDefault(t => t.Visible && Chosen(t)) is { } tile) _mapScroll.EnsureControlVisible(tile);
        }

        LoadPictures();
    }

    /// <summary>Two pictures a frame, those in view first, so that the page opens at once.</summary>
    private void LoadPictures()
    {
        if (!_mapScroll!.IsVisibleInTree() || _reveal >= 0) return;
        Rect2 view = _mapScroll.GetGlobalRect();
        foreach (LightMapTile tile in _tiles.Where(t => !t.Loaded && t.Visible).OrderBy(t => view.Intersects(t.GetGlobalRect()) ? 0 : 1).Take(2))
            tile.Load(MapImages.Wide(_maps, tile.Map));
    }

    /// <summary>Tab and Shift+Tab go from group to group: the arrows walk inside one.</summary>
    public override void _Input(InputEvent @event)
    {
        if (!_light || @event is not InputEventKey { Pressed: true, Keycode: Key.Tab } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        // A page over this one has its own order.
        if (GetViewport().GuiGetFocusOwner() is not { } focus || !PageCanvas.IsAncestorOf(focus)) return;
        (Control Entry, Control[] Parts)[] groups = [.. Groups()];
        int at = Array.FindIndex(groups, g => g.Parts.Any(p => p == focus || p.IsAncestorOf(focus)));
        int next = at < 0 ? 0 : (at + (key.ShiftPressed ? -1 : 1) + groups.Length) % groups.Length;
        groups[next].Entry.GrabFocus();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>The groups in order: where each is entered and what belongs to it.</summary>
    private IEnumerable<(Control Entry, Control[] Parts)> Groups()
    {
        if (_rulesOpen)
        {
            yield return (_closeRules!, [_head!]);
            yield return (_steppers[SessionRow.SpyLives].Less, [_rulesColumns!.GetNode<Control>("RulesColumn")]);
            yield return (_bots!, [_rulesColumns.GetNode<Control>("HostingColumn")]);
        }
        else
        {
            yield return (_search!, [_head!]);
            if (_groups!.Visible) yield return ((_groupButtons.FirstOrDefault(g => g.Group.Name == _group).Button ?? _groupButtons[0].Button), [_groups]);
            if ((_tiles.FirstOrDefault(t => t.Visible && Chosen(t)) ?? ShownTiles.FirstOrDefault()) is { } tile) yield return (tile, [_grid!]);
        }

        yield return (_modes!.Current!, [_modes]);
        yield return (_accessChoices!.Current!, [_accessChoices, _passwordField!]);
        yield return (_places!.Current!, [_places]);
        yield return (_steppers[SessionRow.MaxPlayers].Less, [.. _steppers.Values.Where(s => s.GetParent() == _settings)]);
        yield return (_moreRules!, [_moreRules!]);
        yield return (HostButton!, [HostButton!]);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!_light)
        {
            base._UnhandledKeyInput(@event);
            return;
        }

        if (!IsVisibleInTree() || IsQueuedForDeletion() || @event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        GoBack();
    }
}
