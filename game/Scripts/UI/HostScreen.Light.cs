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
/// need beside them and every other rule under Match Configuration, which takes the place of the maps. The rules and the way to
/// host are Create Session's own. What was set stays while the game runs, so leaving the page asks nothing.
/// </summary>
public partial class HostScreen
{
    private const int LowestPort = 1024;

    /// <summary>What was set and not hosted yet, while the game runs.</summary>
    private sealed record Kept(LobbySetup Setup, SessionPlan Plan, KeptRules KeptRules, bool PlayersChosen, string Password, SessionAccess Access, HostDraft Hosting);

    private static Kept? _kept;

    private bool _rulesOpen;
    private PlayRowSize? _lightSize;
    private Kept? _saved;
    private MapCatalog? _maps;
    private List<(string Id, string Title)> _installed = [];
    private string _hostName = string.Empty, _masterUrl = string.Empty, _portText = string.Empty, _typedPassword = string.Empty;
    private bool _isListed, _isUpnp, _needsAccount;
    private SessionAccess _access;
    private LightMapPicker? _picker;
    private LightRules? _rules;

    private LightTopBar? _topBar;
    private PanelContainer? _footer, _side;
    private HBoxContainer? _main;
    private VBoxContainer? _left, _rulesView, _settings, _sideColumn;
    private HBoxContainer? _head;
    private BoxContainer? _rulesColumns;
    private MarginContainer? _sideMargin;
    private PlayRowSize _headingSize = PlayRowSize.Wide;
    private Label? _heading, _accessHint, _summary, _hostingNote;
    private LineEdit? _passwordField;
    private LightChoices? _accessChoices;
    private LightValueRow? _moreRules, _presets, _listedRow, _upnpRow, _hideAddressRow, _accountsRow, _recordRow;
    private LightButton? _reset, _closeRules;
    private MenuDashboardService? _data;
    private IDisposable? _watch;
    private readonly List<Label> _captions = [];
    private readonly List<LineEdit> _fields = [];
    private readonly List<(Label Cap, string Keyboard, string Pad, Label? Text)> _keys = [];
    private LightButton? _back;

    /// <summary>The map tiles as shown (tests).</summary>
    internal IReadOnlyList<LightMapTile> ShownTiles => _picker!.ShownTiles;

    internal LineEdit MapSearch => _picker!.Search;

    internal bool RulesOpen => _rulesOpen;

    internal string Summary => _summary?.Text ?? string.Empty;

    /// <summary>Forgets what was set and not hosted (tests).</summary>
    internal static void ForgetDraft() => _kept = null;

    private void BuildLightPage()
    {
        BuildCanvas(responsive: true);
        _maps = OnlineService.Get(GetTree()).Catalog.Maps;
        List<(string Id, string Title)> list = _installed = Installed(_maps);
        OnlineSettings s = OnlineSettings.Current;
        _saved = new Kept(StartSetup(s, _maps, list), SessionPlan.Parse(s.HostPlan) ?? SessionPlan.Default, KeptRules.FromText(s.HostKeptRules), s.HostPlayersChosen, s.HostPassword, SessionDraft.AccessOf(s.HostOffline, s.HostPassword),
            new HostDraft(s.HostOffline, s.HostName.Length > 0 ? s.HostName : SettingsStore.Current.PlayerName + "’s game", s.HostPort, s.MasterUrl,
                s.HostListed, s.HostUpnp, s.HostRequireAccounts, s.RecordDemos));
        Kept start = _kept is { } kept && _maps.FindMap(kept.Setup.Map) is not null ? kept : _saved;
        Model = new CreateSessionModel(list, _maps.GetMapSettings, start.Setup, map => _maps.GetCatalogEntry(map)?.StatedPlayers, start.PlayersChosen);
        Model.LoadPlan(start.Plan, start.KeptRules);
        _access = start.Access;
        _typedPassword = start.Password;
        _hostName = start.Hosting.Name;
        _portText = start.Hosting.Port.ToString(CultureInfo.InvariantCulture);
        _masterUrl = start.Hosting.Master;
        (_isListed, _isUpnp, _needsAccount) = (start.Hosting.Listed, start.Hosting.Upnp, start.Hosting.RequireAccounts);
        // The model may correct a saved rule. That is not a change of the player's.
        var corrected = new CreateSessionModel(list, _maps.GetMapSettings, _saved.Setup, null, playersChosen: true);
        corrected.LoadPlan(_saved.Plan, _saved.KeptRules);
        _saved = _saved with { Setup = corrected.Setup, KeptRules = corrected.KeptRules };

        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base, MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(ground);
        _topBar = new LightTopBar(LightTab.Play, () => FrontEnd.ShowServerBrowser(GetTree()));
        PageCanvas.AddChild(_topBar);
        _main = new HBoxContainer { Name = "Main", AnchorRight = 1f, AnchorBottom = 1f };
        PageCanvas.AddChild(_main);
        _left = new VBoxContainer { Name = "Left", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _main.AddChild(_left);
        _rules = new LightRules(Model);
        _picker = new LightMapPicker(_maps, list, Model.Setup.Map, Model.SelectMap, () => HostButton!.GrabFocus());
        BuildHead();
        _left.AddChild(_picker);
        BuildSide();
        BuildRules();
        BuildKeys();
        _data = MenuDashboardService.Get(GetTree());
        _data.Changed += ShowTopBar;
        _watch = _data.Watch();
        ShowTopBar();
        Model.Changed += RefreshLight;
        FitLight();
        RefreshLight();
        (_picker.Current ?? (Control)HostButton!).GrabFocus();
        _picker.Reveal();
    }

    private void LeaveLight()
    {
        if (Model is not null) Model.Changed -= RefreshLight;
        if (_data is not null) _data.Changed -= ShowTopBar;
        _watch?.Dispose();
        _watch = null;
        if (Model is null || _saved is null) return;
        // A session that is being created is in the settings already.
        var now = new Kept(Model.Setup, Model.Plan, Model.KeptRules, Model.PlayersChosen, _typedPassword, _access, LightDraft());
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
        _head.AddChild(_picker!.Random);
        _head.AddChild(_picker.Search);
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

        _rules!.AddModes(_settings);
        _accessChoices = _rules.Choices(_settings, "Access", "Who can join", at => ChooseAccess((SessionAccess)at));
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
        _accessHint = _rules.Note("AccessHint");
        _settings.AddChild(_accessHint);
        _rules.AddPlaces(_settings);

        _moreRules = new LightValueRow("MoreRules", () => OpenRules(!_rulesOpen));
        _sideColumn.AddChild(Rule());
        _sideColumn.AddChild(_moreRules);
        _presets = LightRules.Open("SessionPresets", "Session presets", OpenPresets);
        _sideColumn.AddChild(_presets);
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

        static ColorRect Rule() => new() { Color = UiLight.Line, CustomMinimumSize = new Vector2(0f, 1f), MouseFilter = MouseFilterEnum.Ignore };
    }

    private void ChooseAccess(SessionAccess access)
    {
        _access = access;
        RefreshLight();
        if (access == SessionAccess.Password && _typedPassword.Length == 0) _passwordField!.Edit();
    }

    // ---- more rules -------------------------------------------------------------------------------------------------

    private void BuildRules()
    {
        _rulesView = new VBoxContainer { Name = "Rules", SizeFlagsVertical = SizeFlags.ExpandFill, Visible = false };
        _left!.AddChild(_rulesView);
        _rulesColumns = new BoxContainer { Name = "Columns", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rulesView.AddChild(new LightScroll("RulesScroll", _rulesColumns));
        _rulesColumns.AddChild(_rules!.RoundColumn(OpenAlternate, OpenPlaylist));
        AlternateButton = _rules.Alternate;
        VBoxContainer hosting = LightRules.Column("HostingColumn");
        _rulesColumns.AddChild(hosting);

        _rules.Section(hosting, "Bots");
        hosting.AddChild(_rules.Switch(SessionRow.Bots));
        hosting.AddChild(_rules.Switch(SessionRow.BotSkill));
        BotsButton = LightRules.Open("CustomizeBots", "Customize bots", OpenBots);
        hosting.AddChild(BotsButton);
        _rules.Section(hosting, "Hosting");
        TextRow(hosting, "ServerName", "Session name", _hostName, 32, text => _hostName = text);
        _listedRow = Toggle("Listed", () => _isListed = !_isListed);
        _accountsRow = Toggle("RequireAccounts", () => _needsAccount = !_needsAccount);
        _upnpRow = Toggle("Upnp", () => _isUpnp = !_isUpnp);
        _hideAddressRow = Toggle("HideAddress", () =>
        {
            OnlineSettings.Current.HostHideAddress = !OnlineSettings.Current.HostHideAddress;
            OnlineSettings.Current.Save();
        });
        hosting.AddChild(_listedRow);
        hosting.AddChild(_accountsRow);
        hosting.AddChild(_upnpRow);
        hosting.AddChild(_hideAddressRow);
        TextRow(hosting, "Port", "UDP port", _portText, 5, text => _portText = text.Trim());
        TextRow(hosting, "Master", "Session server", _masterUrl, 0, text => _masterUrl = text).PlaceholderText = "Empty for this network only";
        _hostingNote = _rules.Note("ProgressHint");
        hosting.AddChild(_hostingNote);
        _rules.Section(hosting, "On this PC");
        // Options has the same switch, so it is kept at once.
        _recordRow = Toggle("RecordDemos", () =>
        {
            OnlineSettings.Current.RecordDemos = !OnlineSettings.Current.RecordDemos;
            OnlineSettings.Current.Save();
        });
        _recordRow.TooltipText = DemoRecordingText.Tooltip;
        hosting.AddChild(_recordRow);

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

    /// <summary>The rules' longer heading is smaller in a small window.</summary>
    private void FitHeading() => UiLight.Style(_heading!, _headingSize switch
    {
        PlayRowSize.Compact => _rulesOpen ? 17 : 21,
        PlayRowSize.Medium => 32,
        _ => 38,
    }, UiLight.Text, UiLight.Wide);

    private void OpenRules(bool open)
    {
        _rulesOpen = open;
        _picker!.Visible = _picker.Random.Visible = _picker.Search.Visible = !open;
        _rulesView!.Visible = _reset!.Visible = _closeRules!.Visible = open;
        _heading!.Text = open ? "Match Configuration" : "Create a session";
        FitHeading();
        RefreshLight();
        if (open) _rules![SessionRow.SpyLives].Less.GrabFocus();
        else _moreRules!.GrabFocus();
        _picker.Reveal();
    }

    private LineEdit Field(string name, string text, Action<string> changed)
    {
        var field = new LineEdit { Name = name, Text = text };
        UiLight.StyleField(field);
        field.TextChanged += value => changed(value);
        _fields.Add(field);
        return field;
    }

    // ---- values -----------------------------------------------------------------------------------------------------

    private void RefreshLight()
    {
        if (Model is not { } model || _summary is null || _recordRow is null) return;
        _rules!.Refresh();
        _accessChoices!.Set(["Everyone", "With password", "Offline"], (int)_access);
        _passwordField!.Visible = _access != SessionAccess.Everyone;
        _passwordField.PlaceholderText = _access == SessionAccess.Offline ? "No password" : "Password";
        bool server = _masterUrl.Trim().Length > 0, online = server && _access != SessionAccess.Offline;
        _accessHint!.Text = SessionDraft.AccessHint(_access, server, _isListed);
        BotsButton!.Visible = model.Setup.Bots != BotFill.Off;
        _listedRow!.Set("Show under Find a session", LightRules.OnOff(_isListed));
        _accountsRow!.Set("Signed-in players only", LightRules.OnOff(_needsAccount));
        _upnpRow!.Set("Open the router port (UPnP)", LightRules.OnOff(_isUpnp));
        _hideAddressRow!.Set("Hide my IP address (relay only)", LightRules.OnOff(OnlineSettings.Current.HostHideAddress));
        _hideAddressRow.Visible = online;
        _recordRow.Set(DemoRecordingText.Label, LightRules.OnOff(OnlineSettings.Current.RecordDemos));
        // These three work through the session server or the open port, which an offline session has not.
        _listedRow.Visible = _accountsRow.Visible = online;
        _upnpRow.Visible = _access != SessionAccess.Offline;
        _hostingNote!.Text = !online ? "All equipment is unlocked for everyone in the session. Rounds and XP are kept on this PC, not on your account."
            : AccountSettings.Current.SignedIn ? "Rounds count for your account. Equipment needs its level."
            : "You are signed out, so your rounds are kept on this PC. Equipment needs its level.";
        _picker!.Choose(model.Setup.Map);
        _moreRules!.Set("Match Configuration", SessionDraft.RulesNote(model));
        _moreRules.Mark(_rulesOpen ? LightEdge.Left : LightEdge.None);
        _summary.Text = SessionDraft.Summary(model, _picker.ChosenTitle);
        KeepFocus();
    }

    /// <summary>A change can hide the item in use. The nearest place that is always there takes over.</summary>
    private void KeepFocus()
    {
        if (!IsInsideTree() || GetViewport().GuiGetFocusOwner() is not null || _lightSize is null) return;
        if (_rulesOpen) _closeRules!.GrabFocus();
        else HostButton!.GrabFocus();
    }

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
        float edge = UiLight.Edge(compact, LayoutSize);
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
            _picker!.Fit(compact);
            _rules!.Fit(size, _settings!);
            _headingSize = size;
            FitHeading();
            foreach (LightButton button in new[] { _reset!, _closeRules! }) Size(button, compact ? 36f : 48f, compact ? 10f : 20f, compact ? 15 : 17);
            foreach (LineEdit field in _fields)
            {
                field.CustomMinimumSize = new Vector2(0f, compact ? 36f : 44f);
                field.AddThemeFontSizeOverride("font_size", compact ? 15 : 17);
            }

            bool medium = size == PlayRowSize.Medium;
            foreach (Label caption in _captions) caption.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
            _accessChoices!.Fit(compact || medium);
            foreach (LightValueRow row in _rulesColumns!.FindChildren("*", nameof(Button), true, false).OfType<LightValueRow>().Append(_moreRules!).Append(_presets!)) row.Fit(compact || (medium && (row == _moreRules || row == _presets)));
            _side!.CustomMinimumSize = new Vector2(compact ? 312f : size == PlayRowSize.Medium ? 400f : 500f, 0f);
            int margin = compact ? 12 : medium ? 18 : 28, low = compact ? 10 : medium ? 12 : 16;
            foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _sideMargin!.AddThemeConstantOverride(side, side is "margin_top" or "margin_bottom" ? low : margin);
            _sideColumn!.AddThemeConstantOverride("separation", compact ? 5 : medium ? 6 : 7);
            _settings!.AddThemeConstantOverride("separation", compact ? 4 : medium ? 3 : 6);
            foreach (Label text in new[] { _summary!, _status! })
            {
                text.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 15 : 17);
                text.AddThemeConstantOverride("line_spacing", -4);
            }

            _rulesColumns.Vertical = compact;
            _rulesColumns.AddThemeConstantOverride("separation", compact ? 10 : 28);
            Size((LightButton)HostButton!, compact ? 46f : medium ? 50f : 64f, 8f, compact ? 18 : 22);
        }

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

        _picker!.Process();
    }

    /// <summary>Tab and Shift+Tab go from group to group: the arrows walk inside one.</summary>
    public override void _Input(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Keycode: Key.Tab } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        // A page over this one has its own order.
        if (GetViewport().GuiGetFocusOwner() is not { } focus || !PageCanvas.IsAncestorOf(focus)) return;
        UiLight.NextGroup(Groups(), focus, key.ShiftPressed).GrabFocus();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>The groups in order: where each is entered and what belongs to it.</summary>
    private IEnumerable<(Control Entry, Control[] Parts)> Groups()
    {
        if (_rulesOpen)
        {
            yield return (_closeRules!, [_head!]);
            yield return (_rules![SessionRow.SpyLives].Less, [_rulesColumns!.GetNode<Control>("RulesColumn")]);
            yield return (_rules.Row(SessionRow.Bots), [_rulesColumns.GetNode<Control>("HostingColumn")]);
        }
        else
        {
            yield return (_picker!.Search, [_head!]);
            foreach (var group in _picker.TabGroups()) yield return group;
        }

        yield return (_rules!.Modes.Current!, [_rules.Modes]);
        yield return (_accessChoices!.Current!, [_accessChoices, _passwordField!]);
        yield return (_rules.Places.Current!, [_rules.Places]);
        yield return (_rules[SessionRow.MaxPlayers].Less, [.. LightRules.Numbers.Select(r => _rules[r])]);
        yield return (_moreRules!, [_moreRules!, _presets!]);
        yield return (HostButton!, [HostButton!]);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!IsVisibleInTree() || IsQueuedForDeletion() || @event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        GoBack();
    }
}
