using SteamVersusMaps = OpenScct.Maps.SteamVersusMaps;
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using OpenScct.Core;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// Create Session (Enhanced 4.0's Create_Match LAN page, spec/game/lobby-and-match-creation.md; docs/MENUS.md): the
/// map browser beside tabbed game, rules and hosting settings. The model retains the original's session rules,
/// with direct choices and editable numbers. Hosting adds what the original took from Ubi.com (server name, UDP port, the
/// master to list on, listing and UPnP: rl:net.listing, rl:net.upnp). Create starts the listen server and opens the
/// Lobby Room. The values are kept for next time, as the original keeps them in the profile.
/// </summary>
public partial class HostScreen : MenuPage
{
    private LineEdit? _name;
    private SpinBox? _port;
    private CheckBox? _offline;
    private Label? _progressHint;
    private CheckBox? _listed;
    private CheckBox? _upnp;
    private CheckBox? _requireAccounts;
    private CheckBox? _record;
    private Label? _requireNote;
    private LineEdit? _master;
    private Label? _status;
    private BoxContainer? _columns;
    private Control? _mapPanel;
    private Label? _selectedMap;
    private Label? _voiceHint;
    private Label? _botHint;
    private Label? _listingHint;
    private ScrollContainer? _bodyScroll;
    private bool _creating;

    /// <summary>What the page sets besides the session's rules and password.</summary>
    private sealed record HostDraft(bool Offline, string Name, int Port, string Master, bool Listed, bool Upnp, bool RequireAccounts, bool Record);

    /// <summary>Opened from the Play page: Back goes there (the "In the light" look).</summary>
    public bool FromSessions { get; init; }

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    public TabContainer? SettingsTabs { get; private set; }

    /// <summary>The page's rules (tests and the menu pilot read and drive it).</summary>
    public CreateSessionModel? Model { get; private set; }

    public SessionRowsView? Rows { get; private set; }

    /// <summary>The map list with pictures.</summary>
    public MapPickerView? Picker { get; private set; }

    /// <summary>Create (the page's A button).</summary>
    public Button? HostButton { get; private set; }

    /// <summary>"Alternate Mode": opens the Alternate Mode page (enabled while Alternate is checked).</summary>
    public Button? AlternateButton { get; private set; }

    public Button? BotsButton { get; private set; }

    public override void _ExitTree()
    {
        if (Model is not null)
        {
            Model.Changed -= RefreshSummary;
        }

        if (_light) LeaveLight();
    }

    private void RefreshSummary()
    {
        if (AlternateButton is not null && Model is not null)
        {
            AlternateButton.Disabled = !Model.Setup.Alternate.On;
        }
        if (Model is null) return;
        if (_selectedMap is not null) _selectedMap.Text = Model.Text(SessionRow.Map);
        if (_voiceHint is not null) _voiceHint.Text = Model.VoiceHint;
        if (_botHint is not null) _botHint.Text = Model.BotHint;
    }

    /// <summary>Opens Customize bots over the page. Saved bots are kept at once: they are the host's, not this session's.</summary>
    private void OpenBots()
    {
        if (Model is { } model)
        {
            (int spies, int mercs) = BotLineupModel.HostAlone(model.Setup);
            var bots = new BotLineupModel(BotLineup.FromText(OnlineSettings.Current.HostBots), model.Setup, spies, mercs);
            AddChild(new BotLineupPanel(bots, lineup =>
            {
                OnlineSettings.Current.HostBots = lineup.ToText();
                OnlineSettings.Current.Save();
            }) { Note = spies > 0 ? "You count as a spy here. The lobby lists the bots for the side you pick there." : null });
        }
    }

    private void OpenAlternate()
    {
        if (Model is { } model)
        {
            AddChild(new AlternateModePanel(model.Setup.Alternate, editable: true, model.SetAlternate));
        }
    }

    public override void _Ready()
    {
        Name = "Host";
        if (UiStyle.IsLight && !OperatingSystem.IsBrowser())
        {
            BuildLightPage();
            return;
        }

        BuildFrame("Create Session", 1500f, responsive: true);
        _bodyScroll = PageCanvas.GetNode<ScrollContainer>("BodyScroll");
        OnlineSettings s = OnlineSettings.Current;
        MapCatalog maps = OnlineService.Get(GetTree()).Catalog.Maps;
        List<(string Id, string Title)> list = Installed(maps);
        LobbySetup start = StartSetup(s, maps, list);
        Model = new CreateSessionModel(list, maps.GetMapSettings, start, map => maps.GetCatalogEntry(map)?.StatedPlayers, s.HostPlayersChosen);
        Model.SetPassword(s.HostPassword);
        Rows = new SessionRowsView(Model, CreateSessionModel.Rows, showPassword: true, form: true);
        Body.AddChild(Rows);
        _columns = new BoxContainer { Name = "HostColumns" };
        _columns.AddThemeConstantOverride("separation", 20);
        Body.AddChild(_columns);

        VBoxContainer mapList = Panel(_columns, "Maps", "Selected map");
        _mapPanel = (Control)mapList.GetParent();
        _mapPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _mapPanel.SizeFlagsStretchRatio = 1.35f;
        mapList.AddThemeConstantOverride("separation", 10);
        _selectedMap = new Label
        {
            Name = "SelectedMap", AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = UiStyle.MenuFocus,
        };
        _selectedMap.AddThemeFontSizeOverride("font_size", 22);
        mapList.AddChild(_selectedMap);
        mapList.AddChild(Note("Select a map below. Its game mode supplies the starting rules."));
        Picker = new MapPickerView(Model, maps, list, height: 220f, playlist: SettingsStore.Current.ActiveMapPlaylist,
            playlistChosen: RememberPlaylist, compact: true) { SizeFlagsVertical = SizeFlags.ExpandFill };
        mapList.AddChild(Picker);

        SettingsTabs = new TabContainer { Name = "SettingsTabs", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _columns.AddChild(SettingsTabs);
        VBoxContainer game = SettingsTab("Game");
        _name = Field(game, "Session name", new LineEdit
        {
            Name = "ServerName", MaxLength = 32,
            Text = s.HostName.Length > 0 ? s.HostName : SettingsStore.Current.PlayerName + "'s game",
        });
        Rows.MoveRowsTo(game, SessionRow.Mode, SessionRow.TimeLimit, SessionRow.VoiceChat);
        _voiceHint = Note("");
        _voiceHint.Name = "VoiceHint";
        game.AddChild(_voiceHint);
        Heading(game, "Players & bots");
        Rows.MoveRowsTo(game, SessionRow.MaxPlayers, SessionRow.Bots, SessionRow.BotsPerSide,
            SessionRow.SpyBots, SessionRow.MercBots, SessionRow.BotSkill);
        _botHint = Note("");
        _botHint.Name = "BotHint";
        game.AddChild(_botHint);
        BotsButton = UiStyle.MenuButton("Customize bots", OpenBots, "CustomizeBots");
        BotsButton.CustomMinimumSize = new Vector2(0, 36);
        game.AddChild(BotsButton);
        Heading(game, "Your recording");
        _record = Toggle(game, DemoRecordingText.Label, "RecordDemos", s.RecordDemos);
        _record.TooltipText = DemoRecordingText.Tooltip;
        game.AddChild(Note("Save full match replays to Demos on this computer. You can change this in the lobby; each player chooses for themselves."));

        VBoxContainer rules = SettingsTab("Rules");
        Heading(rules, "Round & objectives");
        Rows.MoveRowsTo(rules, SessionRow.SpyLives, SessionRow.MercLives, SessionRow.Respawn,
            SessionRow.ActiveDisks, SessionRow.DisksToTake);
        rules.AddChild(Note("Set lives to 0 for unlimited respawns."));
        Heading(rules, "Teams & rotation");
        Rows.MoveRowsTo(rules, SessionRow.Revenge, SessionRow.GamesInARow, SessionRow.RandomMap, SessionRow.AutoBalance,
            SessionRow.VoiceInLobby);
        Heading(rules, "Extra rules");
        Rows.MoveRowsTo(rules, SessionRow.Practice, SessionRow.Alternate);
        AlternateButton = UiStyle.MenuButton("Configure alternate rules", OpenAlternate, "AlternateMode");
        AlternateButton.CustomMinimumSize = new Vector2(0, 36);
        rules.AddChild(AlternateButton);

        VBoxContainer net = SettingsTab("Hosting");
        Heading(net, "Progress");
        _offline = Toggle(net, "Offline session", "OfflineSession", s.HostOffline);
        _offline.TooltipText = "Hosts without the master server. Progress, cosmetics and stats are the ones kept on this PC.";
        _progressHint = Note("");
        _progressHint.Name = "ProgressHint";
        net.AddChild(_progressHint);
        Heading(net, "Access & discovery");
        _listed = Toggle(net, "Show in the server browser", "Listed", s.HostListed);
        _listingHint = Note("");
        net.AddChild(_listingHint);
        Rows.MoveRowsTo(net, SessionRow.Password);
        net.AddChild(Note("Leave the password empty to let anyone join."));
        _requireAccounts = Toggle(net, "Signed-in players only", "RequireAccounts", s.HostRequireAccounts);
        _requireNote = new Label { Name = "RequireAccountsNote", Modulate = UiStyle.MenuFocus, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        net.AddChild(_requireNote);
        Heading(net, "Connection");
        _upnp = Toggle(net, "Open router port automatically (UPnP)", "Upnp", s.HostUpnp);
        _port = Field(net, "UDP port", new SpinBox { Name = "Port", MinValue = 1024, MaxValue = 65535, Value = s.HostPort, Rounded = true });
        _master = Field(net, "Master server", new LineEdit { Name = "Master", Text = s.MasterUrl, PlaceholderText = "Leave empty for LAN / direct connections" });
        net.AddChild(Note("Public sessions can use the master server's relay when a direct connection is unavailable."));
        _master.TextChanged += _ => { ShowRequireAccounts(); ShowListingHint(); };
        _listed.Toggled += _ => ShowListingHint();
        _offline.Toggled += _ => { ShowRequireAccounts(); ShowListingHint(); };
        ShowRequireAccounts();
        ShowListingHint();
        Rows.Hide(); // The map is selected through the browser; every other row now lives in a settings tab.
        Model.Changed += RefreshSummary;
        RefreshSummary();

        _status = new Label
        {
            Name = "Status", Visible = false, Modulate = UiStyle.MenuFocus,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            AnchorLeft = 0.1f, AnchorRight = 0.9f, AnchorTop = 1, AnchorBottom = 1,
            OffsetTop = -112, OffsetBottom = -80, HorizontalAlignment = HorizontalAlignment.Center,
        };
        PageCanvas.AddChild(_status);

        var originalSetup = Model.Setup;
        var originalPassword = Model.Password;
        HostDraft originalNetwork = Draft();
        void Back()
        {
            if (Model.Setup != originalSetup || Model.Password != originalPassword || Draft() != originalNetwork)
                ConfirmBox.Open(this, new ConfirmBox
                {
                    Question = "Discard changes to the session setup?", YesCaption = "Discard", NoCaption = "Keep editing",
                    Yes = () => FrontEnd.ShowMainMenu(GetTree()),
                });
            else FrontEnd.ShowMainMenu(GetTree());
        }
        PageButton("Back", Back, "Back");
        HostButton = PageButton("Create session", Host, "Host");
        FitHostLayout();
        Picker.FocusSearch();
    }

    /// <summary>The installed maps a match can be played on, with the names the menus show.</summary>
    private static List<(string Id, string Title)> Installed(MapCatalog maps)
    {
        var list = new List<(string Id, string Title)>();
        foreach (MapListEntry m in maps.ListMaps())
        {
            if (maps.GetCatalogEntry(m.Id)?.Kind is MapKind.Menu or MapKind.Training) continue;
            list.Add((m.Id, MapTitles.Of(maps, m.Id)));
        }

        return list;
    }

    private HostDraft Draft() => _light ? LightDraft() : new(_offline!.ButtonPressed, _name!.Text, (int)_port!.Value, _master!.Text,
        _listed!.ButtonPressed, _upnp!.ButtonPressed, _requireAccounts!.ButtonPressed, _record!.ButtonPressed);

    private VBoxContainer SettingsTab(string title)
    {
        var scroll = new ScrollContainer
        {
            Name = title, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true,
        };
        SettingsTabs!.AddChild(scroll);
        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (string side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 14);
        scroll.AddChild(margin);
        var content = new VBoxContainer { Name = title + "Fields", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 10);
        margin.AddChild(content);
        return content;
    }

    private static Label Note(string text)
    {
        var note = new Label { Text = text, Modulate = UiStyle.Dim, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        note.AddThemeFontSizeOverride("font_size", 14);
        return note;
    }

    private static void Heading(Container parent, string text)
    {
        var heading = new Label { Text = text, Modulate = UiStyle.MenuFocus, CustomMinimumSize = new Vector2(0, 30) };
        heading.AddThemeFontSizeOverride("font_size", 16);
        parent.AddChild(heading);
    }

    private static CheckBox Toggle(Container parent, string text, string name, bool value)
    {
        var toggle = new CheckBox { Name = name, Text = text, ButtonPressed = value, CustomMinimumSize = new Vector2(0, 36) };
        parent.AddChild(toggle);
        return toggle;
    }

    /// <summary>The session would be registered with a master, as the page stands.</summary>
    private bool LinksMaster => _offline is { ButtonPressed: false } && (_master?.Text.Trim().Length ?? 0) > 0;

    private void ShowListingHint()
    {
        if (_listingHint is null) return;
        _listed!.Disabled = _upnp!.Disabled = _offline!.ButtonPressed;
        _master!.Editable = !_offline.ButtonPressed;
        _progressHint!.Text = !LinksMaster
            ? "All equipment is unlocked for everyone in the session. Rounds, achievements and XP are kept on this PC. You wear your offline cosmetics. Nothing counts for your account."
            : AccountSettings.Current.SignedIn
            ? "Rounds count for your account through the master server. Offline progress is not used. Equipment needs its level, with bots too: tick Offline session to unlock all of it."
            : "You are signed out, so rounds are kept on this PC. Offline cosmetics are worn in offline sessions only. Equipment needs its level, with bots too: tick Offline session to unlock all of it.";
        _listingHint.Text = _listed.ButtonPressed && LinksMaster
            ? "Players can find this session in the server browser."
            : "Players can join through LAN or a direct address.";
    }

    /// <summary>Keeps the map list's playlist for the next time (settings key <c>active_map_playlist</c>).</summary>
    internal static void RememberPlaylist(string name)
    {
        GameSettings settings = SettingsStore.Current;
        if (settings.ActiveMapPlaylist != name)
        {
            settings.ActiveMapPlaylist = name;
            SettingsStore.Save(settings);
        }
    }

    /// <summary>The last session's values when its map is still installed, else the first map's defaults. The player
    /// slots are the host's last pick, else what the map gets (<see cref="CreateSessionModel.FollowedPlayers"/>).</summary>
    internal static LobbySetup StartSetup(OnlineSettings s, MapCatalog maps, List<(string Id, string Title)> list)
    {
        int Players(string map) => s.HostPlayersChosen ? s.HostMaxPlayers : CreateSessionModel.FollowedPlayers(maps.GetCatalogEntry(map)?.StatedPlayers);
        if (s.HostSetup.Length > 0)
        {
            LobbySetup last = LobbySetup.FromOptions(s.HostSetup).WithStandardFeatures();
            if (maps.FindMap(last.Map) is not null)
            {
                return last with { MaxPlayers = Players(last.Map) };
            }
        }

        string map = maps.FindMap(SteamVersusMaps.DefaultHostMap) is not null ? SteamVersusMaps.DefaultHostMap : list.Count > 0 ? list[0].Id : MapCatalog.TestBox;
        return LobbySetup.ForMap(map, EGameMode.GM_Multi, maps.GetMapSettings(map), Players(map));
    }

    /// <summary>Signed-in players only needs a master (the tickets come from it).</summary>
    private void ShowRequireAccounts()
    {
        if (_requireAccounts is null || _requireNote is null)
        {
            return;
        }

        bool master = LinksMaster;
        _requireAccounts.Disabled = !master;
        _requireNote.Visible = !master;
        _requireNote.Text = "Signed-in players only needs a master server: players get their tickets from it.";
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_light) ProcessLight();
        else FitHostLayout();
    }

    private void FitHostLayout()
    {
        if (_columns is null || _mapPanel is null || SettingsTabs is null) return;
        bool stacked = AvailableBodyWidth < 1100;
        _columns.Vertical = stacked;
        float statusHeight = _status?.Visible == true ? Math.Max(40, _status.GetCombinedMinimumSize().Y + 8) : 0;
        if (_bodyScroll is not null) _bodyScroll.OffsetBottom = -78 - statusHeight;
        if (_status is not null) _status.OffsetTop = -80 - statusHeight;
        float height = Math.Max(440, LayoutSize.Y - 168 - statusHeight);
        _mapPanel.CustomMinimumSize = new Vector2(0, stacked ? 480 : height);
        SettingsTabs.CustomMinimumSize = new Vector2(stacked ? 0 : 430, stacked ? 540 : height);
    }

    private static T Field<T>(Container parent, string label, T control)
        where T : Control
    {
        var field = new VBoxContainer();
        field.AddThemeConstantOverride("separation", 6);
        parent.AddChild(field);
        field.AddChild(new Label { Text = label });
        control.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        control.CustomMinimumSize = new Vector2(0, 38);
        field.AddChild(control);
        return control;
    }

    private async void Host()
    {
        if (_creating) return;
        HostDraft draft = Draft();
        bool linksMaster = !draft.Offline && draft.Master.Trim().Length > 0;
        _creating = true;
        HostButton!.Disabled = true;
        HostButton.Text = "Creating session…";
        _status!.Text = "Preparing your session…";
        _status.Show();
        FitHostLayout();
        OnlineSettings s = OnlineSettings.Current;
        LobbySetup setup = Model!.Setup;
        s.HostName = draft.Name.Trim();
        s.HostPort = draft.Port;
        s.HostMaxPlayers = setup.MaxPlayers;
        s.HostPlayersChosen = Model.PlayersChosen;
        s.HostPassword = Model.Password;
        s.MasterUrl = draft.Master.Trim();
        s.HostOffline = draft.Offline;
        s.HostListed = draft.Listed;
        s.HostUpnp = draft.Upnp;
        s.HostRequireAccounts = draft.RequireAccounts;
        s.RecordDemos = draft.Record;
        s.HostSetup = setup.ToOptions();
        s.Save();

        OnlineService service = OnlineService.Get(GetTree());
        var request = new HostRequest
        {
            Name = s.HostName.Length > 0 ? s.HostName : "OpenSCCT game",
            Setup = setup,
            BotLineup = BotLineup.FromText(s.HostBots),
            Port = s.HostPort,
            MaxPlayers = setup.MaxPlayers,
            Password = Model.Password.Length > 0 ? Model.Password : null,
            Listed = s.HostListed,
            Upnp = s.HostUpnp && !s.HostOffline,
            MasterUrl = linksMaster ? s.MasterUrl : null,
            InviteKey = s.InviteKey.Length > 0 ? s.InviteKey : null,
            LanPort = s.LanPort,
            RequireAccounts = s.HostRequireAccounts && linksMaster,
        };
        // Give the busy state a rendered frame before synchronous host setup or appearance preparation.
        SceneTree tree = GetTree();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (!IsInstanceValid(this) || !IsInsideTree() || tree.CurrentScene != this) return;
        AccountService.Get(tree).PrepareAppearance(() =>
        {
            if (!IsInstanceValid(this) || !IsInsideTree() || tree.CurrentScene != this) return;
            if (!service.Host(request))
            {
                _creating = false;
                HostButton.Disabled = false;
                HostButton.Text = "Create session";
                _status.Text = service.LastError ?? "Could not host.";
                _status.Show();
            }
        });
    }

    /// <summary>The page's port as text (tests).</summary>
    public string PortText => (_light ? Draft().Port : (int)(_port?.Value ?? 0)).ToString(CultureInfo.InvariantCulture);
}
