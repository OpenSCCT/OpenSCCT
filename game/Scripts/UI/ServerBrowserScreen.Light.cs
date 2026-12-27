using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using Godot;
using OpenScct.Core;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The Play page of the "In the light" look (docs/MENUS.md): the same search and the same ways to join as the Sessions
/// page, drawn as a list with filters and the selected session beside it. The online list comes from
/// <see cref="MenuDashboardService"/>, which asks again while the page is open.
/// </summary>
public partial class ServerBrowserScreen
{
    /// <summary>A session that answered directly is dropped when it has been silent this long.</summary>
    private const ulong SilentMs = 12_000;

    private static readonly (string Mode, string Label)[] ConnectModes =
        [("auto", "automatic"), ("direct", "direct only"), ("intro", "NAT punch only"), ("relay", "relay only")];

    private bool _light, _firstRows = true;
    private PlayRowSize? _lightSize;
    private LightTopBar? _topBar;
    private PanelContainer? _footer, _details, _detailsPicture;
    private HBoxContainer? _main, _header;
    private VBoxContainer? _listColumn, _rowsBox, _message;
    private HFlowContainer? _chips;
    private Control? _headerEnd, _joinHint;
    private ScrollContainer? _scroll;
    private Label? _pageTitle, _count, _messageTitle, _messageText;
    private Label? _detailsMap, _detailsName, _detailsFacts, _detailsWatching, _detailsReason;
    private TextureRect? _detailsImage;
    private MarginContainer? _detailsMargin;
    private VBoxContainer? _detailsColumn, _detailsNames;
    private HBoxContainer? _teams;
    private LightButton? _joinLight, _watchLight, _messageButton, _connect, _saveKey, _refreshKey, _backKey;
    private readonly List<LightButton> _headButtons = [];
    private readonly Dictionary<string, LightButton> _filterButtons = [];
    private readonly Dictionary<string, LightPlayRow> _playRows = new(StringComparer.Ordinal);
    private readonly List<(Label Key, string Keyboard, string Pad)> _keyCaps = [];
    private IReadOnlyList<SessionItem> _shownItems = [];
    private SessionItem? _chosen;
    private string? _chosenKey;
    private SessionFilter _filter;
    private MenuDashboardService? _data;
    private IDisposable? _watch;
    private object? _mergedList;
    private double _expire;
    private int _joinTeam = -1;
    private string _detailsShown = string.Empty;

    protected override Vector2 ResponsiveReference => _light ? new(1600f, 900f) : base.ResponsiveReference;

    /// <summary>The rows as shown, in order, and the selected session (tests).</summary>
    internal IReadOnlyList<LightPlayRow> ShownPlayRows => [.. _shownItems.Select(s => _playRows[s.Key])];

    internal SessionItem? Chosen => _chosen;

    internal LightButton? JoinLight => _joinLight;

    /// <summary>Joins the selected session on one side (tests).</summary>
    internal void JoinSide(int team) => JoinChosen(team);

    /// <summary>Isolated runs: a ping for a listed session, which no server answers there.</summary>
    internal void SetPing(string id, int pingMs)
    {
        if (!AccountSettings.Isolated) throw new InvalidOperationException("Session previews require isolated settings.");
        if (Find("master:" + id) is not { } row) return;
        row.PingMs = pingMs;
        ShowLightList();
    }

    private void BuildLightPage()
    {
        _light = true;
        BuildCanvas(responsive: true);
        _service = OnlineService.Get(GetTree());
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base, MouseFilter = MouseFilterEnum.Ignore };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(ground);
        _topBar = new LightTopBar(LightTab.Play, FocusList);
        PageCanvas.AddChild(_topBar);
        _main = new HBoxContainer { Name = "Main", AnchorRight = 1f, AnchorBottom = 1f };
        PageCanvas.AddChild(_main);
        BuildList();
        BuildDetails();
        BuildLightKeys();
        FitLight();
        _data = MenuDashboardService.Get(GetTree());
        _data.Changed += OnLightData;
        _watch = _data.Watch();
        _filterButtons["All"].GrabFocus();
        Refresh();
        if (DiscordJoinId is { Length: > 0 } wanted)
        {
            _chosenKey = "master:" + wanted;
            if (AskJoinPassword)
            {
                _passwordJoinId = wanted;
                ShowDetails();
                _password!.Edit();
            }
            else
            {
                JoinByMasterId(wanted, JoinIdName);
                _joinPassword = JoinIdPassword;
            }
        }
    }

    private void LeaveLight()
    {
        if (_data is not null) _data.Changed -= OnLightData;
        _watch?.Dispose();
        _watch = null;
    }

    // ---- building ---------------------------------------------------------------------------------------------------

    private void BuildList()
    {
        _listColumn = new VBoxContainer { Name = "ListColumn", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _main!.AddChild(_listColumn);
        var head = new HBoxContainer { Name = "Head" };
        head.AddThemeConstantOverride("separation", 10);
        _pageTitle = UiLight.Label("Heading", "Find a session", 38, UiLight.Text, UiLight.Wide);
        _pageTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_pageTitle);
        head.AddChild(HeadButton("JoinAddress", "Join by address", () => FrontEnd.Show(GetTree(), new JoinWithIpScreen { FromSessions = true })));
        head.AddChild(HeadButton("CreateSession", "Create a session", () => FrontEnd.ShowHost(GetTree())));
        _listColumn.AddChild(head);

        _status = UiLight.Label("Status", string.Empty, 17, UiLight.Text);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Line, 16f, 9f));
        _status.Visible = false;
        _listColumn.AddChild(_status);

        _chips = new HFlowContainer { Name = "Filters" };
        _chips.AddThemeConstantOverride("h_separation", 6);
        _chips.AddThemeConstantOverride("v_separation", 6);
        _listColumn.AddChild(_chips);
        Chip("All", "All", () => _filter = _filter with { Source = null });
        Chip("Internet", "Internet", () => _filter = _filter with { Source = SessionSource.Internet });
        Chip("Local", "Local network", () => _filter = _filter with { Source = SessionSource.Local });
        Chip("Saved", "Saved", () => _filter = _filter with { Source = SessionSource.Saved });
        _chips.AddChild(new Control { Name = "ChipGap", CustomMinimumSize = new Vector2(12f, 0f), MouseFilter = MouseFilterEnum.Ignore });
        Chip("SpyPlace", "Has a spy place", () => _filter = _filter with { SpyPlace = !_filter.SpyPlace });
        Chip("MercPlace", "Has a merc place", () => _filter = _filter with { MercPlace = !_filter.MercPlace });
        Chip("HideFull", "Hide full", () => _filter = _filter with { HideFull = !_filter.HideFull });
        Chip("NoPassword", "No password", () => _filter = _filter with { NoPassword = !_filter.NoPassword });

        _header = new HBoxContainer { Name = "Header", MouseFilter = MouseFilterEnum.Ignore };
        _header.AddThemeConstantOverride("separation", 0);
        foreach ((string name, string text) in new[] { ("HeadMap", "Map and host"), ("HeadMode", "Mode"), ("HeadSpies", "Spies"), ("HeadMercs", "Mercenaries"), ("HeadPing", "Ping"), ("HeadStatus", "Status") })
        {
            Label label = UiLight.Label(name, text, 16, UiLight.Dim);
            if (name == "HeadMap") label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _header.AddChild(label);
        }

        // Keeps the headings over their columns beside the rows' own margin and the scroll bar.
        _headerEnd = new Control { Name = "End", MouseFilter = MouseFilterEnum.Ignore };
        _header.AddChild(_headerEnd);

        _listColumn.AddChild(_header);
        _scroll = new ScrollContainer
        {
            Name = "SessionScroll",
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        _rowsBox = new VBoxContainer { Name = "Rows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rowsBox.AddThemeConstantOverride("separation", 4);
        _scroll.AddChild(_rowsBox);
        // The theme's bar is green, which only means spies here.
        VScrollBar bar = _scroll.GetVScrollBar();
        bar.AddThemeStyleboxOverride("scroll", UiLight.Fill(UiLight.Ink));
        foreach (string state in new[] { "grabber", "grabber_highlight", "grabber_pressed" })
            bar.AddThemeStyleboxOverride(state, UiLight.Fill(state == "grabber" ? UiLight.Line : UiLight.Note));
        _listColumn.AddChild(_scroll);

        _message = new VBoxContainer { Name = "ListMessage", SizeFlagsVertical = SizeFlags.ExpandFill };
        _message.AddThemeConstantOverride("separation", 10);
        _messageTitle = UiLight.Label("MessageTitle", string.Empty, 26, UiLight.Text, UiLight.Bold);
        _messageText = UiLight.Label("MessageText", string.Empty, 19, UiLight.Note);
        _messageTitle.AutowrapMode = _messageText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _messageButton = new LightButton("MessageButton", PressMessage, UiLight.Slate)
        {
            CustomMinimumSize = new Vector2(240f, 48f),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
        };
        _messageButton.AddThemeFontSizeOverride("font_size", 18);
        _message.AddChild(_messageTitle);
        _message.AddChild(_messageText);
        _message.AddChild(_messageButton);
        _listColumn.AddChild(_message);

        var foot = new HBoxContainer { Name = "ListFoot" };
        _count = UiLight.Trimmed(UiLight.Label("Count", string.Empty, 17, UiLight.Dim));
        _count.VerticalAlignment = VerticalAlignment.Center;
        foot.AddChild(_count);
        _connect = new LightButton("ConnectMode", NextConnectMode) { Padding = 12f, CustomMinimumSize = new Vector2(0f, 34f) };
        _connect.AddThemeFontSizeOverride("font_size", 16);
        _connect.TooltipText = "How to reach an online session. Automatic tries a direct connection, then a NAT punch, then the relay.";
        _connect.Relight();
        foot.AddChild(_connect);
        _listColumn.AddChild(foot);
        ShowConnectMode();

        LightButton HeadButton(string name, string text, Action pressed)
        {
            var button = new LightButton(name, pressed, UiLight.Slate) { Text = text, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            _headButtons.Add(button);
            return button;
        }

        void Chip(string name, string text, Action change)
        {
            var button = new LightButton("Filter" + name, () =>
            {
                change();
                ShowLightList();
            }, UiLight.Slate)
            { Text = text };
            _filterButtons[name] = button;
            _chips!.AddChild(button);
        }
    }

    private void BuildDetails()
    {
        _details = new PanelContainer { Name = "Details" };
        _details.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        _main!.AddChild(_details);
        var column = new VBoxContainer { Name = "Column" };
        column.AddThemeConstantOverride("separation", 0);
        _details.AddChild(column);
        _detailsPicture = new PanelContainer { Name = "Picture", ClipContents = true };
        _detailsPicture.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Ink));
        _detailsImage = new TextureRect
        {
            Name = "Image",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _detailsPicture.AddChild(_detailsImage);
        column.AddChild(_detailsPicture);
        _detailsMargin = new MarginContainer { Name = "Margin", SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddChild(_detailsMargin);
        _detailsColumn = new VBoxContainer { Name = "Facts" };
        _detailsMargin.AddChild(_detailsColumn);
        _detailsNames = new VBoxContainer { Name = "Names" };
        _detailsNames.AddThemeConstantOverride("separation", -4);
        _detailsMap = Line("DetailsMap", trim: true);
        _detailsName = Line("DetailsName", trim: true);
        _detailsMap.Reparent(_detailsNames);
        _detailsName.Reparent(_detailsNames);
        _detailsColumn.AddChild(_detailsNames);
        _detailsFacts = Line("DetailsFacts");
        _teams = new HBoxContainer { Name = "Teams" };
        _detailsColumn.AddChild(_teams);
        _detailsWatching = Line("DetailsWatching", trim: true);
        _detailsColumn.AddChild(new Control { Name = "Gap", SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _detailsReason = Line("DetailsReason");
        _password = new LineEdit { Name = "Password", PlaceholderText = "Password", Secret = true, MaxLength = LobbySetup.MaxPasswordLength, Visible = false };
        _password.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Ink, 14f, 4f));
        StyleBoxFlat typing = UiLight.Fill(UiLight.Paper, 14f, 4f);
        _password.AddThemeStyleboxOverride("focus", typing);
        if (UiLight.Semi is { } font) _password.AddThemeFontOverride("font", font);
        // The field is lit while it has the focus, like every other item.
        _password.FocusEntered += () => PasswordInk(lit: true);
        _password.FocusExited += () => PasswordInk(lit: false);
        _password.TextSubmitted += _ => PressJoin();
        PasswordInk(lit: false);
        _detailsColumn.AddChild(_password);
        _joinLight = new LightButton("Join", PressJoin, UiLight.Line);
        if (UiLight.Bold is { } bold) _joinLight.AddThemeFontOverride("font", bold);
        JoinButton = _joinLight;
        _detailsColumn.AddChild(_joinLight);
        _watchLight = new LightButton("Watch", () => JoinChosen(SessionProtocol.SpectatorTeam), UiLight.Base) { Text = "Watch instead" };
        _detailsColumn.AddChild(_watchLight);

        Label Line(string name, bool trim = false)
        {
            Label label = UiLight.Label(name, string.Empty, 18, UiLight.Text);
            if (trim) UiLight.Trimmed(label);
            else label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _detailsColumn!.AddChild(label);
            return label;
        }

        void PasswordInk(bool lit)
        {
            _password!.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
            _password.AddThemeColorOverride("caret_color", UiLight.Ink);
            _password.AddThemeColorOverride("font_placeholder_color", lit ? UiLight.Ink with { A = 0.7f } : UiLight.Dim);
        }
    }

    private void BuildLightKeys()
    {
        _footer = new PanelContainer { Name = "Footer", AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f, GrowVertical = GrowDirection.Begin };
        PageCanvas.AddChild(_footer);
        var line = new HBoxContainer { Name = "Line", Alignment = BoxContainer.AlignmentMode.End };
        line.AddThemeConstantOverride("separation", 4);
        _footer.AddChild(line);
        var join = new HBoxContainer { Name = "JoinHint", MouseFilter = MouseFilterEnum.Ignore };
        join.AddThemeConstantOverride("separation", 9);
        Label enter = UiLight.KeyCap("Enter");
        enter.Name = "JoinKey";
        _keyCaps.Add((enter, "Enter", "A"));
        join.AddChild(enter);
        join.AddChild(UiLight.Label("JoinText", "Join", 16, UiLight.Note));
        join.AddChild(new Control { Name = "KeyGap", CustomMinimumSize = new Vector2(6f, 0f), MouseFilter = MouseFilterEnum.Ignore });
        _joinHint = join;
        line.AddChild(join);
        _saveKey = Hint("SaveAddress", "F", null, "Save session", ToggleSaved);
        _refreshKey = Hint("Refresh", "R", null, "Refresh", Refresh);
        _backKey = Hint("Back", "Esc", "B", "Back", () => FrontEnd.ShowMainMenu(GetTree()));
        RefreshButton = _refreshKey;
        BackButton = _backKey;

        LightButton Hint(string name, string key, string? pad, string text, Action pressed)
        {
            Label cap = UiLight.KeyCap(key);
            cap.Name = name + "Key";
            line.AddChild(cap);
            _keyCaps.Add((cap, key, pad ?? string.Empty));
            var button = new LightButton(name, pressed) { Text = text, Padding = 9f };
            button.AddThemeFontSizeOverride("font_size", 16);
            button.Relight();
            line.AddChild(button);
            return button;
        }
    }

    // ---- layout -----------------------------------------------------------------------------------------------------

    private void FitLight()
    {
        float width = LayoutSize.X, height = LayoutSize.Y;
        PlayRowSize size = width < 1240f || height < 700f ? PlayRowSize.Compact : width < 1500f || height < 840f ? PlayRowSize.Medium : PlayRowSize.Wide;
        bool compact = size == PlayRowSize.Compact;
        float edge = compact ? 20f : 48f;
        _topBar!.Fit(compact, edge, width);
        FitPicture();
        if (_lightSize == size) return;
        _lightSize = size;
        float foot = compact ? 44f : 56f, gap = compact ? 12f : size == PlayRowSize.Medium ? 18f : 28f;
        _main!.OffsetLeft = edge;
        _main.OffsetRight = -edge;
        _main.OffsetTop = _topBar.OffsetBottom + gap;
        _main.OffsetBottom = -foot - gap;
        _main.AddThemeConstantOverride("separation", compact ? 12 : 28);
        _footer!.OffsetTop = -foot;
        _footer.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, edge));
        _listColumn!.AddThemeConstantOverride("separation", compact ? 8 : 14);
        UiLight.Style(_pageTitle!, compact ? 26 : 38, UiLight.Text, UiLight.Wide);
        foreach (LightButton button in _headButtons) Size(button, compact ? 38f : 48f, compact ? 12f : 22f, compact ? 15 : 17);
        foreach ((string name, LightButton button) in _filterButtons)
        {
            Size(button, compact ? 34f : 44f, compact ? 10f : size == PlayRowSize.Medium ? 11f : 16f, compact ? 14 : size == PlayRowSize.Medium ? 15 : 17);
            button.Text = name switch
            {
                "SpyPlace" => size == PlayRowSize.Wide ? "Has a spy place" : "Spy place",
                "MercPlace" => size == PlayRowSize.Wide ? "Has a merc place" : "Merc place",
                _ => button.Text,
            };
        }

        ((Control)_chips!.GetNode("ChipGap")).Visible = !compact;
        foreach (Label label in _header!.GetChildren().OfType<Label>())
        {
            UiLight.Style(label, compact ? 14 : 16, UiLight.Dim);
            string column = label.Name;
            float wide = column switch
            {
                "HeadMode" => PlayColumns.Mode(size),
                "HeadSpies" or "HeadMercs" => PlayColumns.Side(size),
                "HeadPing" => PlayColumns.Ping(size),
                "HeadStatus" => PlayColumns.Status(size),
                _ => -1f,
            };
            if (column == "HeadMercs") label.Text = size != PlayRowSize.Wide ? "Mercs" : "Mercenaries";
            label.Visible = wide != 0f;
            if (wide > 0f) label.CustomMinimumSize = new Vector2(wide, 0f);
            else label.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginLeft = compact ? 10f : 14f });
        }

        foreach (LightPlayRow row in _playRows.Values) row.Fit(size);
        UiLight.Style(_messageTitle!, compact ? 21 : 26, UiLight.Text, UiLight.Bold);
        UiLight.Style(_messageText!, compact ? 16 : 19, UiLight.Note);
        UiLight.Style(_count!, compact ? 15 : 17, UiLight.Dim);
        _details!.CustomMinimumSize = new Vector2(compact ? 268f : size == PlayRowSize.Medium ? 370f : 460f, 0f);
        int side = compact ? 14 : size == PlayRowSize.Medium ? 20 : 26;
        foreach (string margin in new[] { "margin_left", "margin_right", "margin_bottom" }) _detailsMargin!.AddThemeConstantOverride(margin, side);
        _detailsMargin!.AddThemeConstantOverride("margin_top", compact ? 10 : 16);
        _detailsColumn!.AddThemeConstantOverride("separation", compact ? 6 : 10);
        _teams!.AddThemeConstantOverride("separation", compact ? 12 : 28);
        UiLight.Style(_detailsMap!, compact ? 21 : 28, UiLight.Text, UiLight.Bold);
        UiLight.Style(_detailsName!, compact ? 15 : 17, UiLight.Dim);
        UiLight.Style(_detailsFacts!, compact ? 15 : 18, UiLight.Note);
        UiLight.Style(_detailsWatching!, compact ? 14 : 16, UiLight.Dim);
        UiLight.Style(_detailsReason!, compact ? 15 : 17, UiLight.Text);
        _password!.CustomMinimumSize = new Vector2(0f, compact ? 38f : 46f);
        _password.AddThemeFontSizeOverride("font_size", compact ? 16 : 18);
        Size(_joinLight!, compact ? 48f : 64f, 8f, compact ? 18 : 22);
        Size(_watchLight!, compact ? 38f : 48f, 8f, compact ? 15 : 18);
        _detailsShown = string.Empty;
        ShowLightList();
        FitPicture();

        static void Size(LightButton button, float height, float padding, int font)
        {
            button.CustomMinimumSize = new Vector2(0f, height);
            button.Padding = padding;
            button.AddThemeFontSizeOverride("font_size", font);
            button.Relight();
        }
    }

    /// <summary>The picture takes what the facts and the buttons leave, and goes when that is too little.</summary>
    private void FitPicture()
    {
        if (_detailsPicture is null || _main is null) return;
        float room = LayoutSize.Y - _main.OffsetTop + _main.OffsetBottom - _detailsMargin!.GetCombinedMinimumSize().Y;
        float tall = Math.Min(room, _lightSize == PlayRowSize.Wide ? 216f : 150f);
        bool fits = _passwordJoinId is null && _detailsImage!.Texture is not null && tall >= 84f;
        if (_detailsPicture.Visible != fits) _detailsPicture.Visible = fits;
        if (fits && !Mathf.IsEqualApprox(_detailsPicture.CustomMinimumSize.Y, tall)) _detailsPicture.CustomMinimumSize = new Vector2(0f, tall);
    }

    // ---- the list ---------------------------------------------------------------------------------------------------

    private void OnLightData()
    {
        if (!IsInsideTree() || _data is null) return;
        TakeOnlineList();
        ShowLightList();
    }

    /// <summary>Takes a new answer of the session server. Its sessions that are gone leave the list.</summary>
    private void TakeOnlineList()
    {
        ServerListResponse? list = _data!.Games.Unavailable ? null : _data.Games.Value;
        if (ReferenceEquals(list, _mergedList)) return;
        _mergedList = list;
        ServerListResponse taken = list is null ? new() : list with { Servers = [.. list.Servers.Where(s => s.Kind == ServerKind.Game)] };
        _rows.RemoveAll(r => r.Entry is { } e && !taken.Servers.Any(s => s.Id == e.Id));
        MergeList(taken);
    }

    private SessionItem Item(Row row) => new()
    {
        Key = row.Key,
        Source = row.Entry is not null ? SessionSource.Internet : row.Source == "LAN" ? SessionSource.Local : SessionSource.Saved,
        Id = row.Entry?.Id ?? row.MasterId,
        Address = AddressOf(row),
        Name = row.Name,
        Map = row.Map,
        Mode = row.Mode,
        Phase = row.Phase,
        Players = row.Players,
        MaxPlayers = row.MaxPlayers,
        PingMs = row.PingMs,
        Password = row.Password,
        Dedicated = row.Dedicated,
        Practice = row.Practice,
        Block = BlockOf(_service!, row.Protocol, row.Map, row.Content, row.RequireAccounts, row.Players, row.MaxPlayers),
        People = row.PlayerList,
    };

    private static string AddressOf(Row row) => row.Endpoint is { } endpoint ? LiteNetLibTransport.FormatEndPoint(endpoint)
        : row.Entry is { Reachability: Reachability.Direct, Port: > 0 } e && IPAddress.TryParse(e.Address, out IPAddress? ip)
        ? LiteNetLibTransport.FormatEndPoint(new IPEndPoint(ip, e.Port)) : string.Empty;

    private void ShowLightList()
    {
        if (_rowsBox is null || _data is null || !IsInsideTree()) return;
        SessionItem[] all = [.. _rows.Select(Item)];
        _shownItems = SessionBoard.Shown(all, _filter);
        SessionItem? before = _chosen;
        _chosen = _shownItems.FirstOrDefault(s => s.Key == _chosenKey) ??
            (before is null ? null : _shownItems.FirstOrDefault(s => SessionBoard.Same(s, before))) ??
            (_shownItems.Count > 0 ? _shownItems[0] : null);
        // A session that was asked for by its id may still be on its way into the list.
        if (_chosen is not null && (_chosen.Key == _chosenKey || DiscordJoinId is null || before is not null)) Choose(_chosen.Key);

        bool rowHadFocus = _playRows.Values.Any(r => r.HasFocus());
        foreach (string gone in _playRows.Keys.Where(k => !_shownItems.Any(s => s.Key == k)).ToArray())
        {
            _playRows[gone].QueueFree();
            _rowsBox.RemoveChild(_playRows[gone]);
            _playRows.Remove(gone);
        }

        MapCatalog maps = _service!.Catalog.Maps;
        for (int i = 0; i < _shownItems.Count; i++)
        {
            SessionItem item = _shownItems[i];
            if (!_playRows.TryGetValue(item.Key, out LightPlayRow? row))
            {
                row = new LightPlayRow(r => ChooseRow(r.Key), r => PressRow(r.Key));
                row.Fit(_lightSize ?? PlayRowSize.Wide);
                _playRows[item.Key] = row;
                _rowsBox.AddChild(row);
            }

            row.Show(item, maps);
            if (row.GetIndex() != i) _rowsBox.MoveChild(row, i);
        }

        ShowMarks();
        ShowMessage(all);
        _saveKey!.Visible = _chosen is { Address.Length: > 0 };
        ShowDetails();
        _topBar!.Show(_data);
        LinkRows();
        if (_shownItems.Count == 0)
        {
            if (rowHadFocus) _filterButtons["All"].GrabFocus();
        }
        else if (rowHadFocus && !_playRows.Values.Any(r => r.HasFocus())) FocusList();
        else if (_firstRows)
        {
            // The page opens on the first session, unless the player went somewhere else while it was looking.
            _firstRows = false;
            if (_filterButtons["All"].HasFocus()) FocusList();
        }
    }

    private void ShowMarks()
    {
        foreach ((string key, LightPlayRow row) in _playRows) row.Mark(key == _chosen?.Key ? LightEdge.Left : LightEdge.None);
        foreach ((string name, LightButton button) in _filterButtons)
        {
            button.Mark(name switch
            {
                "All" => _filter.Source is null,
                "Internet" => _filter.Source == SessionSource.Internet,
                "Local" => _filter.Source == SessionSource.Local,
                "Saved" => _filter.Source == SessionSource.Saved,
                "SpyPlace" => _filter.SpyPlace,
                "MercPlace" => _filter.MercPlace,
                "HideFull" => _filter.HideFull,
                _ => _filter.NoPassword,
            } ? LightEdge.Bottom : LightEdge.None);
        }
    }

    /// <summary>Right goes from a session to its large button and Left goes back to the session.</summary>
    private void LinkRows()
    {
        LightPlayRow? chosen = _chosen is null ? null : _playRows.GetValueOrDefault(_chosen.Key);
        Control right = _password!.Visible ? _password : _joinLight!.Visible ? _joinLight : _watchLight!;
        foreach (LightPlayRow row in _playRows.Values) row.FocusNeighborRight = right.IsVisibleInTree() ? row.GetPathTo(right) : row.GetPathTo(row);
        foreach (Control control in new Control[] { _password, _joinLight!, _watchLight! })
            control.FocusNeighborLeft = chosen is null ? new NodePath() : control.GetPathTo(chosen);
    }

    private void FocusList()
    {
        if (_chosen is not null && _playRows.TryGetValue(_chosen.Key, out LightPlayRow? row)) row.GrabFocus();
        else _filterButtons["All"].GrabFocus();
    }

    private enum MessageAction { None, Retry, Create, ClearFilters }

    private MessageAction _messageAction;

    private void ShowMessage(SessionItem[] all)
    {
        bool unavailable = _data!.Games.Unavailable, looking = !unavailable && _data.Games.Value is null;
        bool noServer = OnlineSettings.Current.MasterUrl.Length == 0;
        bool empty = _shownItems.Count == 0;
        _scroll!.Visible = _header!.Visible = _details!.Visible = !empty;
        if (_passwordJoinId is not null) _details.Visible = true;
        _message!.Visible = empty;
        string offline = noServer ? "No session server is set" : "Can’t reach the session server";
        (string title, string text, MessageAction action) = (_filter, all.Length) switch
        {
            ({ Any: true } f, > 0) when f.Source is not SessionSource.Saved || all.Any(s => s.Source == SessionSource.Saved) =>
                ("No session fits these filters", MenuSessions.Count(SessionBoard.Shown(all, default).Count, "session is", "sessions are") + " open without them.", MessageAction.ClearFilters),
            ({ Source: SessionSource.Saved }, _) => OnlineSettings.Current.ServerList.Count == 0
                ? ("Nothing saved yet", "Choose a session and press F to keep it here.", MessageAction.None)
                : ("None of your saved sessions is open", "They appear here when they answer.", MessageAction.None),
            _ when unavailable && _filter.Source != SessionSource.Local => (offline, noServer
                ? "Only your local network and saved sessions are searched. Set a server’s address when you create a session."
                : "Check your internet connection. If that works, the server may be down. Your local network and saved sessions are still searched.",
                noServer ? MessageAction.None : MessageAction.Retry),
            _ when looking && _filter.Source != SessionSource.Local => ("Looking for sessions…", "They appear here as they answer.", MessageAction.None),
            ({ Source: SessionSource.Local }, _) => ("No session on your local network", "Create one and other PCs on this network can see it here.", MessageAction.Create),
            _ => ("No sessions are open", "Create one and it appears here for everyone online. Add bots to play while you wait.", MessageAction.Create),
        };
        _messageTitle!.Text = title;
        _messageText!.Text = text;
        _messageAction = action;
        bool button = action != MessageAction.None;
        if (!button && _messageButton!.HasFocus()) _filterButtons["All"].GrabFocus();
        _messageButton!.Visible = button;
        _messageButton.Text = action switch
        {
            MessageAction.Retry => _data.Games.Loading ? "Trying…" : "Try again",
            MessageAction.Create => "Create a session",
            _ => "Show all sessions",
        };
        string update = _data.Games.Value?.LatestVersion is { Length: > 0 } latest && BuildInfo.CompareVersions(BuildInfo.Version, latest) < 0
            ? $"Version {latest} is out. You have {BuildInfo.Version}. " : string.Empty;
        int players = _shownItems.Sum(s => s.Players);
        _count!.Text = update + (empty ? string.Empty
            : MenuSessions.Count(_shownItems.Count, "session", "sessions") + ", " + MenuSessions.Count(players, "player", "players") + ". " +
              (unavailable ? offline + "." : _lightSize == PlayRowSize.Compact ? string.Empty : "The list updates by itself."));
        if (_count.Text.Length > 0) _count.Text = char.ToUpper(_count.Text[0], CultureInfo.InvariantCulture) + _count.Text[1..];
        _count.TooltipText = _count.Text;
    }

    private void PressMessage()
    {
        switch (_messageAction)
        {
            case MessageAction.Retry:
                _data!.Retry();
                break;
            case MessageAction.Create:
                FrontEnd.ShowHost(GetTree());
                break;
            case MessageAction.ClearFilters:
                _filter = default;
                ShowLightList();
                FocusList();
                break;
        }
    }

    // ---- the selected session ---------------------------------------------------------------------------------------

    private void Choose(string key)
    {
        if (_chosenKey == key) return;
        _chosenKey = key;
        // A password belongs to the session it was typed for.
        if (_passwordJoinId is null) _password!.Text = string.Empty;
    }

    private void ChooseRow(string key)
    {
        if (_chosen?.Key == key && _passwordJoinId is null) return;
        _passwordJoinId = null;
        Choose(key);
        _chosen = _shownItems.FirstOrDefault(s => s.Key == key);
        ShowStatus(string.Empty);
        ShowMarks();
        ShowDetails();
        LinkRows();
    }

    private void PressRow(string key)
    {
        if (_chosen?.Key == key) PressJoin();
    }

    private void ShowDetails()
    {
        if (_details is null) return;
        if (_passwordJoinId is { } waiting)
        {
            _details.Visible = true;
            _detailsImage!.Texture = null;
            _detailsMap!.Text = "Password needed";
            _detailsName!.Text = JoinIdName;
            Set(_detailsFacts!, "Type the password to join.");
            _teams!.Visible = _detailsWatching!.Visible = _detailsReason!.Visible = _watchLight!.Visible = _saveKey!.Visible = false;
            _password!.Visible = _joinLight!.Visible = true;
            _joinLight.Text = "Join";
            _joinLight.Target("password:" + waiting);
            _detailsShown = string.Empty;
            return;
        }

        if (_chosen is not { } s) return;
        MapCatalog maps = _service!.Catalog.Maps;
        SessionAction action = SessionBoard.Action(s);
        string map = MapTitles.Of(maps, s.Map);
        _detailsMap!.Text = map.Length > 0 ? MenuSessions.Spoken(map) : s.Name;
        _detailsName!.Text = s.Name.Length > 0 ? s.Name : s.Address;
        _detailsName.TooltipText = _detailsName.Text;
        _detailsImage!.Texture = MapImages.Wide(maps, s.Map);
        var facts = new List<string> { LobbySetup.ModeName((EGameMode)(byte)s.Mode) + (s.Practice ? " practice" : string.Empty) + (s.Phase is SessionPhase.Lobby ? ", in the lobby." : ", in a round.") };
        if (_lightSize != PlayRowSize.Compact && s.Dedicated) facts.Add("Dedicated server.");
        Set(_detailsFacts!, string.Join(' ', facts));
        ShowTeams(s);
        Set(_detailsReason!, s.Block switch
        {
            JoinBlock.OtherBuild => "This session runs another version of the game.",
            JoinBlock.MissingMap => $"You do not have the map {s.Map} yet.",
            JoinBlock.OtherMapVersion => "This session uses another version of this map.",
            JoinBlock.SignIn => "Only signed-in players can join.",
            JoinBlock.Full => "Every place is taken.",
            _ when s.Phase is not SessionPhase.Lobby => "You watch until the next round starts.",
            _ => string.Empty,
        });
        bool enter = action is SessionAction.Join or SessionAction.JoinSpies or SessionAction.JoinMercs or SessionAction.Watch;
        Hide(_password!, s.Password && enter);
        Hide(_joinLight!, action != SessionAction.None);
        Hide(_watchLight!, action is SessionAction.Join or SessionAction.JoinSpies or SessionAction.JoinMercs && s.Phase is SessionPhase.Lobby);
        _joinLight!.Text = action switch
        {
            SessionAction.JoinSpies => "Join as a spy",
            SessionAction.JoinMercs => "Join as a mercenary",
            SessionAction.Watch => "Watch",
            SessionAction.SignIn => "Sign in",
            SessionAction.GetMaps => "Maps and content",
            _ => "Join",
        };
        _joinLight.Target(s.Key + ":" + action);
        _watchLight!.Target(s.Key);
        _saveKey!.Visible = s.Address.Length > 0;
        ((Control)_saveKey.GetParent().GetNode("SaveAddressKey")).Visible = _saveKey.Visible;
        _saveKey.Text = Saved(s) ? "Forget session" : "Save session";

        static void Set(Label label, string text)
        {
            label.Text = text;
            label.Visible = text.Length > 0;
        }

        void Hide(Control control, bool shown)
        {
            if (!shown && control.HasFocus()) FocusList();
            control.Visible = shown;
        }
    }

    /// <summary>Who is on each side, and the free places while the sides are known.</summary>
    private void ShowTeams(SessionItem s)
    {
        string signature = string.Join('|', s.People.Select(p => p.Name + "/" + p.Team)) + $"|{s.Key}|{s.Players}|{s.MaxPlayers}";
        if (signature == _detailsShown) return;
        _detailsShown = signature;
        foreach (Node old in _teams!.GetChildren())
        {
            _teams.RemoveChild(old);
            old.QueueFree();
        }

        bool compact = _lightSize == PlayRowSize.Compact;
        string[] spies = [.. s.People.Where(p => p.Team == 0).Select(p => p.Name)], mercs = [.. s.People.Where(p => p.Team == 1).Select(p => p.Name)];
        if (s.Sides is { } sides)
        {
            Team("Spies", UiLight.Spy, spies, sides.Spies.Open);
            Team("Mercenaries", UiLight.Merc, mercs, sides.Mercs.Open);
        }
        else if (spies.Length + mercs.Length > 0)
        {
            // Bots are listed on a side but not counted, so the free places are not known.
            Team("Spies", UiLight.Spy, spies, 0);
            Team("Mercenaries", UiLight.Merc, mercs, 0);
        }
        else
        {
            string[] names = [.. s.People.Where(p => p.Team is not SessionProtocol.SpectatorTeam).Select(p => p.Name)];
            Team("Players", UiLight.Text, names, 0);
            if (names.Length == 0) ((Label)_teams.GetChild(0).GetChild(0)).Text = string.Create(CultureInfo.InvariantCulture, $"{s.Players} of {s.MaxPlayers} players");
        }

        _teams.Visible = true;
        string[] watching = [.. s.People.Where(p => p.Team == SessionProtocol.SpectatorTeam).Select(p => p.Name)];
        _detailsWatching!.Text = watching.Length == 0 ? string.Empty : "Watching: " + string.Join(", ", watching);
        _detailsWatching.Visible = watching.Length > 0;

        void Team(string title, Color colour, string[] names, int open)
        {
            var column = new VBoxContainer { Name = title, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1f };
            column.AddThemeConstantOverride("separation", compact ? 1 : 4);
            column.AddChild(UiLight.Label("TeamTitle", title, compact ? 15 : 18, colour, UiLight.Semi));
            int most = _lightSize == PlayRowSize.Wide ? 6 : 4, places = names.Length + open;
            int shown = places > most ? most - 1 : places;
            for (int i = 0; i < shown; i++)
            {
                bool taken = i < names.Length;
                Label line = UiLight.Trimmed(UiLight.Label("Place", taken ? names[i] : "Open", compact ? 15 : 18, taken ? UiLight.Text : UiLight.Dim));
                column.AddChild(line);
            }

            if (places > shown) column.AddChild(UiLight.Label("More", string.Create(CultureInfo.InvariantCulture, $"and {places - shown} more"), compact ? 15 : 18, UiLight.Dim));
            _teams!.AddChild(column);
        }
    }

    private void PressJoin()
    {
        if (_passwordJoinId is not null)
        {
            Join();
            return;
        }

        if (_chosen is not { } s) return;
        switch (SessionBoard.Action(s))
        {
            case SessionAction.SignIn:
                FrontEnd.ShowAccount(GetTree());
                break;
            case SessionAction.GetMaps:
                FrontEnd.ShowContent(GetTree());
                break;
            case SessionAction.JoinSpies:
                JoinChosen(0);
                break;
            case SessionAction.JoinMercs:
                JoinChosen(1);
                break;
            case SessionAction.Watch:
                JoinChosen(SessionProtocol.SpectatorTeam);
                break;
            case SessionAction.Join:
                JoinChosen(-1);
                break;
        }
    }

    private void JoinChosen(int team)
    {
        if (_chosen is not { } s || _join is not null) return;
        if (s.Password && _password!.Text.Length == 0)
        {
            ShowStatus("This session has a password. Type it, then press Enter.");
            _password.Edit();
            return;
        }

        _joinTeam = team;
        Join();
    }

    // ---- saved sessions and settings --------------------------------------------------------------------------------

    private static bool Saved(SessionItem s) => s.Address.Length > 0 && (s.Source == SessionSource.Saved || OnlineSettings.Current.ServerList.Contains(s.Address));

    private void ToggleSaved()
    {
        if (_chosen is not { Address.Length: > 0 } s) return;
        List<string> list = OnlineSettings.Current.ServerList;
        const string prefix = "saved:";
        // A saved name ("host.example:28888") answers from an address: its row's key keeps the name.
        string text = s.Key.StartsWith(prefix, StringComparison.Ordinal) ? s.Key[prefix.Length..] : s.Address;
        if (list.Remove(text))
        {
            _rows.RemoveAll(r => r.Key == prefix + text);
            ShowStatus(string.Empty);
        }
        else
        {
            list.Add(text);
            ShowStatus($"Saved. {_detailsName!.Text} is under Saved while it is open.");
        }

        OnlineSettings.Current.Save();
        ShowLightList();
    }

    private void NextConnectMode()
    {
        int at = Array.FindIndex(ConnectModes, m => m.Mode == OnlineSettings.Current.ConnectMode.ToLowerInvariant());
        OnlineSettings.Current.ConnectMode = ConnectModes[(Math.Max(at, 0) + 1) % ConnectModes.Length].Mode;
        OnlineSettings.Current.Save();
        ShowConnectMode();
    }

    private void ShowConnectMode()
    {
        string mode = OnlineSettings.Current.ConnectMode.ToLowerInvariant();
        _connect!.Text = "Connection: " + (ConnectModes.FirstOrDefault(m => m.Mode == mode).Label ?? ConnectModes[0].Label);
    }

    // ---- running ----------------------------------------------------------------------------------------------------

    private void ProcessLight(double delta)
    {
        FitLight();
        bool hint = _lightSize != PlayRowSize.Compact && _chosen is { Block: JoinBlock.None };
        if (_joinHint!.Visible != hint) _joinHint.Visible = hint;
        float end = Math.Max(0f, _scroll!.Size.X - _rowsBox!.Size.X) + (_lightSize == PlayRowSize.Compact ? 10f : 14f);
        if (!Mathf.IsEqualApprox(_headerEnd!.CustomMinimumSize.X, end)) _headerEnd.CustomMinimumSize = new Vector2(end, 0f);
        foreach ((Label cap, string keyboard, string pad) in _keyCaps)
        {
            // Save and Refresh have no controller button of their own: their captions stay reachable with the stick.
            string text = _topBar!.KeyName(keyboard, pad);
            bool shown = text.Length > 0 && (cap.Name != "SaveAddressKey" || _saveKey!.Visible);
            if (cap.Visible != shown) cap.Visible = shown;
            if (shown && cap.Text != text) cap.Text = text;
        }

        _expire -= delta;
        if (_expire > 0) return;
        _expire = 1;
        ulong now = Time.GetTicksMsec();
        if (_rows.RemoveAll(r => r.Entry is null && r.SeenAt > 0 && now - r.SeenAt > SilentMs) > 0) ShowLightList();
    }

    private bool LightKey(InputEvent @event)
    {
        if (!IsVisibleInTree() || IsQueuedForDeletion() || @event is not InputEventKey { Pressed: true, Echo: false } key ||
            key.IsCommandOrControlPressed() || key.AltPressed) return false;
        // Letters belong to a text field while it has the focus.
        if (key.Keycode != Key.Escape && GetViewport().GuiGetFocusOwner() is LineEdit) return false;
        switch (key.Keycode)
        {
            case Key.Escape:
                GetViewport().SetInputAsHandled();
                FrontEnd.ShowMainMenu(GetTree());
                return true;
            case Key.R:
                Refresh();
                break;
            case Key.F when _saveKey!.Visible:
                ToggleSaved();
                break;
            default:
                return false;
        }

        GetViewport().SetInputAsHandled();
        return true;
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!_light) base._UnhandledKeyInput(@event);
        else LightKey(@event);
    }
}
