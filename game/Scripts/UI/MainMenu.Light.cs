using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using Godot;
using OpenScct.Game.GameFlow;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Match;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>
/// The main menu in the "In the light" look (docs/MENUS.md "In the light"): a bar of places along the top, one large
/// action with the other ways to play under it, and the sessions that wait for players. The large action follows the
/// session list: rejoin a round, join the best waiting session, else a match against bots.
/// </summary>
public partial class MainMenu
{
    /// <summary>What the large action does now.</summary>
    private enum LightAction { Rejoin, QuickJoin, Bots }

    /// <summary>The maps whose loading pictures suit the page, best first: dark rooms with a clear pool of light.</summary>
    private static readonly string[] BackdropMaps = ["StroD", "TermD", "ClubS"];

    private const int ShownSessions = 3;

    private bool _light;
    private bool? _lightCompact, _lightTight;
    private LightBackdrop? _backdrop;
    private PanelContainer? _topBar, _footer;
    private VBoxContainer? _left, _right, _messagePanel;
    private Label? _heading, _online, _brand, _accountName, _accountLevel, _messageTitle, _messageText, _sessionsTitle, _version, _selectKey, _quitKey;
    private Control? _sessionsHeader, _selectHint;
    private LightRow? _primary, _bots, _find, _host, _hub, _address, _training, _notNow;
    private LightButton? _retry, _notice;
    private readonly List<LightSessionRow> _sessionRows = [];
    private readonly List<LightButton> _barButtons = [];
    private readonly List<LightButton> _footerLinks = [];
    private readonly Dictionary<string, int> _pings = new(StringComparer.Ordinal);
    private LightAction _action;
    private ServerEntry? _quickJoin;
    private ServerQuery? _query;
    private double _requery;
    private int _installedMaps;
    private string _botMap = string.Empty;
    private bool _startingBots, _padInUse;

    /// <summary>The large action (tests).</summary>
    internal LightRow? PrimaryRow => _primary;

    /// <summary>The rows and the sessions as they are shown, in order (tests).</summary>
    internal IEnumerable<LightRow> ShownRows => _left?.GetChildren().OfType<LightRow>().Where(r => r.Visible) ?? [];
    internal IEnumerable<LightSessionRow> ShownSessionRows => _sessionRows.Where(r => r.Visible);

    private void BuildLightMenu()
    {
        _light = true;
        BuildCanvas(responsive: true);
        OnlineService service = OnlineService.Get(GetTree());
        MapCatalog maps = service.Catalog.Maps;
        _installedMaps = maps.ListMaps().Count(m => maps.GetCatalogEntry(m.Id)?.Kind is not (MapKind.Menu or MapKind.Training));
        _botMap = BotSetup(maps).Map;
        _backdrop = new LightBackdrop(BackdropMaps.Select(m => MapImages.Loading(maps, m, merc: false, seed: 0)).FirstOrDefault(p => p is not null));
        PageCanvas.AddChild(_backdrop);
        BuildLightBar();
        BuildLightRows();
        BuildLightSessions();
        BuildLightFooter();
        FitLight();

        ClientPresenceService.Get(GetTree());
        _data = MenuDashboardService.Get(GetTree());
        _data.Changed += ShowLight;
        _watch = _data.Watch();
        _rejoin = RejoinService.Get(GetTree());
        _rejoin.Changed += ShowLight;
        _rejoin.Check();
        if (service.LastError is { } error) ShowStatus(error);
        ShowLight();
        Button? restore = _rejoin.Offer is null && InitialFocus is { } focus ? FindChild(focus, true, false) as Button : null;
        (restore is { Disabled: false } && restore.IsVisibleInTree() ? restore : _primary)?.GrabFocus();
    }

    private void LeaveLight()
    {
        if (!_light) return;
        if (_data is not null) _data.Changed -= ShowLight;
        if (_rejoin is not null) _rejoin.Changed -= ShowLight;
        _query?.Dispose();
        _query = null;
    }

    // ---- building ---------------------------------------------------------------------------------------------------

    private void BuildLightBar()
    {
        _topBar = new PanelContainer { Name = "TopBar", AnchorRight = 1f };
        PageCanvas.AddChild(_topBar);
        var line = new HBoxContainer { Name = "Line" };
        line.AddThemeConstantOverride("separation", 0);
        _topBar.AddChild(line);
        line.AddChild(new LightMark());
        _brand = UiLight.Label("Brand", " OpenSCCT", 23, UiLight.Text, UiLight.Wide);
        line.AddChild(_brand);
        line.AddChild(new Control { Name = "BrandGap", CustomMinimumSize = new Vector2(16f, 0f), MouseFilter = MouseFilterEnum.Ignore });
        // This page's own tab: it only marks where the player is.
        BarButton(line, "TabHome", "Home", () => _primary?.GrabFocus(), current: true);
        BarButton(line, "TabPlay", "Play", () => FrontEnd.ShowServerBrowser(GetTree()));
        BarButton(line, "Armoury", "Armoury", () => FrontEnd.ShowArmoury(GetTree()));
        BarButton(line, "StatsPage", "Career", () => FrontEnd.ShowStats(GetTree()));
        BarButton(line, "Tutorials", "Learn", () => TutorialsScreen.Show(GetTree()));
        line.AddChild(new Control { Name = "Gap", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _online = UiLight.Label("PlayersOnline", string.Empty, 18, UiLight.Dim);
        _online.VerticalAlignment = VerticalAlignment.Center;
        line.AddChild(_online);
        AccountButton = BuildLightAccount(line);
        OptionsButton = BarButton(line, "Options", "Options", () => FrontEnd.ShowOptions(GetTree()));
    }

    private LightButton BarButton(Container parent, string name, string text, Action pressed, bool current = false)
    {
        var button = new LightButton(name, pressed, underlined: current) { Text = text };
        _barButtons.Add(button);
        parent.AddChild(button);
        return button;
    }

    /// <summary>The player's name with the level beside it.</summary>
    private LightButton BuildLightAccount(Container parent)
    {
        LightButton button = BarButton(parent, "Account", string.Empty, () => FrontEnd.ShowAccount(GetTree()));
        var line = new HBoxContainer { Name = "AccountLine", MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        line.AddThemeConstantOverride("separation", 10);
        line.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _accountName = UiLight.Label("AccountName", string.Empty, 18, UiLight.Text, UiLight.Semi);
        _accountName.ClipText = true;
        _accountName.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _accountLevel = UiLight.Label("AccountLevel", string.Empty, 16, UiLight.Text, UiLight.Semi);
        _accountLevel.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _accountLevel.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Line, 9f, 1f));
        line.AddChild(_accountName);
        line.AddChild(_accountLevel);
        button.AddChild(line);
        button.Relit = lit => _accountName.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
        return button;
    }

    private void BuildLightRows()
    {
        _left = new VBoxContainer { Name = "LeftColumn", AnchorTop = 1f, AnchorBottom = 1f, GrowVertical = GrowDirection.Begin };
        _left.AddThemeConstantOverride("separation", 0);
        PageCanvas.AddChild(_left);
        _status = UiLight.Label("Status", string.Empty, 17, UiLight.Text);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Line with { A = 0.92f }, 26f, 10f));
        _status.Visible = false;
        _left.AddChild(_status);
        _heading = UiLight.Label("Heading", "Spies vs.\nMercenaries", 60, UiLight.Text, UiLight.Wide);
        _left.AddChild(_heading);
        _primary = Row("Primary", PressPrimary, large: true);
        _notNow = Row("RejoinDecline", () => _rejoin?.Decline());
        _notNow.Set("Not now", "Give up that round");
        _bots = Row("PlayBots", PlayAgainstBots);
        _find = Row("FindGame", () => FrontEnd.ShowServerBrowser(GetTree()));
        _host = Row("Host", () => FrontEnd.ShowHost(GetTree()));
        _hub = Row("Hub", () => OpenScctGame.Hub.HubScreen.Show(GetTree()));
        _address = Row("JoinAddress", () => FrontEnd.ShowJoinWithIp(GetTree()));
        _address.Set("Join by address", "For a server you know");
        _training = Row("Training", () => TutorialsScreen.Show(GetTree()));
        FindButton = _find;
        HostButton = _host;

        LightRow Row(string name, Action pressed, bool large = false)
        {
            var row = new LightRow(name, pressed, large);
            _left.AddChild(row);
            return row;
        }
    }

    private void BuildLightSessions()
    {
        _right = new VBoxContainer
        {
            Name = "RightColumn",
            AnchorLeft = 1f,
            AnchorRight = 1f,
            AnchorTop = 1f,
            AnchorBottom = 1f,
            GrowVertical = GrowDirection.Begin,
            GrowHorizontal = GrowDirection.Begin,
        };
        PageCanvas.AddChild(_right);
        var header = new PanelContainer { Name = "SessionsHeader" };
        header.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Panel, 18f, 0f));
        var line = new HBoxContainer { Name = "Line" };
        header.AddChild(line);
        _sessionsTitle = UiLight.Label("SessionsTitle", "Waiting for players", 21, UiLight.Text, UiLight.Semi);
        _sessionsTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        line.AddChild(_sessionsTitle);
        var all = new LightButton("SeeAll", () => FrontEnd.ShowServerBrowser(GetTree())) { Text = "See all", Padding = 10f };
        all.AddThemeFontSizeOverride("font_size", 17);
        all.Relight();
        line.AddChild(all);
        _sessionsHeader = header;
        _right.AddChild(header);
        for (int i = 0; i < ShownSessions; i++)
        {
            var row = new LightSessionRow("Session" + (i + 1).ToString(CultureInfo.InvariantCulture), JoinListed);
            _sessionRows.Add(row);
            _right.AddChild(row);
        }

        var message = new PanelContainer { Name = "SessionsMessage" };
        message.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Panel, 26f, 22f));
        _messagePanel = new VBoxContainer { Name = "Column" };
        _messagePanel.AddThemeConstantOverride("separation", 8);
        message.AddChild(_messagePanel);
        _messageTitle = UiLight.Label("MessageTitle", string.Empty, 26, UiLight.Text, UiLight.Bold);
        _messageText = UiLight.Label("MessageText", string.Empty, 19, UiLight.Text);
        _messageTitle.AutowrapMode = _messageText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _messagePanel.AddChild(_messageTitle);
        _messageText.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginBottom = 6f });
        _messagePanel.AddChild(_messageText);
        _retry = new LightButton("Retry", () => _data?.Retry(), UiLight.Line) { Text = "Try again", CustomMinimumSize = new Vector2(0f, 48f) };
        _retry.AddThemeFontSizeOverride("font_size", 19);
        _messagePanel.AddChild(_retry);
        _right.AddChild(message);

        _notice = new LightButton("ReadAnnouncement", () => DashboardDetailsScreen.ShowAnnouncement(GetTree()), UiLight.Panel)
        {
            Alignment = HorizontalAlignment.Left,
            Padding = 18f,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new Vector2(0f, 48f),
            Visible = false,
        };
        _notice.AddThemeFontSizeOverride("font_size", 17);
        _notice.Relight();
        _right.AddChild(_notice);
    }

    private void BuildLightFooter()
    {
        _footer = new PanelContainer { Name = "Footer", AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f, GrowVertical = GrowDirection.Begin };
        PageCanvas.AddChild(_footer);
        var line = new HBoxContainer { Name = "Line" };
        line.AddThemeConstantOverride("separation", 4);
        _footer.AddChild(line);
        _version = UiLight.Label("BuildInfo", "Version " + BuildInfo.Version, 16, UiLight.Dim);
        _version.TooltipText = BuildInfo.Text + "\n" + MasterVersionCheck.Line();
        _version.MouseFilter = MouseFilterEnum.Pass;
        line.AddChild(_version);
        WhatsNewButton = Link("WhatsNew", "What’s new", () => DashboardDetailsScreen.ShowChangelog(GetTree()));
        Link("AchievementsPage", "Achievements", () => FrontEnd.ShowAchievements(GetTree()));
        Link("Demos", "Demos", () => FrontEnd.ShowDemos(GetTree()));
        if (!OperatingSystem.IsBrowser()) Link("BotProfiles", "Bot profiles", () => BotLibraryPanel.Open(this));
        Link("Content", "Maps and content", () => FrontEnd.ShowContent(GetTree()));
        HelpButton = Link("HelpFeedbackButton", "Help and feedback", () => HelpFeedbackScreen.Open(this, HelpButton, actions: HelpActions));
        line.AddChild(new Control { Name = "Gap", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        var hint = new HBoxContainer { Name = "SelectHint", MouseFilter = MouseFilterEnum.Ignore };
        hint.AddThemeConstantOverride("separation", 9);
        _selectKey = KeyCap("Enter");
        hint.AddChild(_selectKey);
        hint.AddChild(UiLight.Label("SelectText", "Select", 16, UiLight.Note));
        _selectHint = hint;
        line.AddChild(hint);
        _quitKey = KeyCap("Esc");
        line.AddChild(new Control { Name = "KeyGap", CustomMinimumSize = new Vector2(16f, 0f), MouseFilter = MouseFilterEnum.Ignore });
        line.AddChild(_quitKey);
        QuitButton = Link("Quit", "Quit", AskQuit);

        LightButton Link(string name, string text, Action pressed)
        {
            var button = new LightButton(name, pressed) { Text = text, Padding = 10f };
            button.AddThemeFontSizeOverride("font_size", 16);
            button.Relight();
            _footerLinks.Add(button);
            line.AddChild(button);
            return button;
        }
    }

    private static Label KeyCap(string key)
    {
        Label cap = UiLight.Label("Key", key, 15, UiLight.Text, UiLight.Semi);
        StyleBoxFlat box = UiLight.Fill(Colors.Transparent, 8f, 2f);
        box.BorderColor = new Color("7d9297");
        box.SetBorderWidthAll(1);
        cap.AddThemeStyleboxOverride("normal", box);
        cap.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        return cap;
    }

    // ---- layout -----------------------------------------------------------------------------------------------------

    /// <summary>Two sets of sizes: the full one, and one for small windows with smaller type and no map pictures.</summary>
    private void FitLight()
    {
        bool compact = LayoutSize.X < 1240f || LayoutSize.Y < 700f, tight = LayoutSize.Y < 840f;
        if (_lightCompact != compact || _lightTight != tight)
        {
            _lightCompact = compact;
            _lightTight = tight;
            float edge = compact ? 20f : 48f, bar = compact ? 56f : 72f, foot = compact ? 44f : 56f, bottom = foot + (compact ? 22f : tight ? 28f : 44f);
            _backdrop!.Compact = compact;
            _topBar!.OffsetBottom = bar;
            _topBar.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, edge));
            _footer!.OffsetTop = -foot;
            _footer.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, edge));
            _brand!.Visible = !compact;
            foreach (LightButton button in _barButtons)
            {
                button.Padding = compact ? 12f : 20f;
                button.AddThemeFontSizeOverride("font_size", compact ? 17 : 20);
                button.Relight();
            }

            _left!.OffsetLeft = edge;
            _left.OffsetRight = edge + (compact ? 400f : 600f);
            _left.OffsetTop = _left.OffsetBottom = -bottom;
            _right!.OffsetRight = -edge;
            _right.OffsetLeft = -edge - (compact ? 316f : 500f);
            _right.OffsetTop = _right.OffsetBottom = -bottom;
            _right.AddThemeConstantOverride("separation", compact ? 4 : 6);
            UiLight.Style(_heading!, compact ? 38 : tight ? 48 : 60, UiLight.Text, UiLight.Wide);
            // The two lines stand close, whatever line height the font asks for.
            int size = _heading!.GetThemeFontSize("font_size");
            _heading.AddThemeConstantOverride("line_spacing", Mathf.RoundToInt(size * 1.08f - _heading.GetThemeFont("font").GetHeight(size)));
            _heading.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginLeft = compact ? 18f : 26f, ContentMarginBottom = compact ? 10f : 16f });
            foreach (LightRow row in _left.GetChildren().OfType<LightRow>()) row.Fit(compact, tight);
            foreach (LightSessionRow row in _sessionRows) row.Fit(compact);
            UiLight.Style(_sessionsTitle!, compact ? 17 : 21, UiLight.Text, UiLight.Semi);
            _sessionsHeader!.CustomMinimumSize = new Vector2(0f, compact ? 40f : 52f);
            UiLight.Style(_messageTitle!, compact ? 21 : 26, UiLight.Text, UiLight.Bold);
            UiLight.Style(_messageText!, compact ? 16 : 19, UiLight.Text);
            _version!.Visible = !compact;
            _selectHint!.Visible = !compact;
            if (_footerLinks.Find(l => l.Name == "BotProfiles") is { } bots) bots.Text = compact ? "Bots" : "Bot profiles";
            foreach (LightButton link in _footerLinks)
            {
                link.Padding = compact ? 7f : 10f;
                link.AddThemeFontSizeOverride("font_size", compact ? 15 : 16);
                link.Relight();
            }
        }

        // The narrowest bar leaves the count out: names and places come first.
        _online!.Visible = LayoutSize.X >= 900f;
        FitAccount();
        // The heading gives way when a notice or an extra row needs its room.
        float room = LayoutSize.Y + _left!.OffsetBottom - _topBar!.OffsetBottom - 8f;
        float rows = _left.GetChildren().OfType<Control>().Where(c => c.Visible && c != _heading).Sum(c => c.GetCombinedMinimumSize().Y);
        bool fits = rows + _heading!.GetCombinedMinimumSize().Y <= room;
        if (_heading.Visible != fits) _heading.Visible = fits;
    }

    /// <summary>The account button takes its size from the name and level it holds, up to a limit.</summary>
    private void FitAccount()
    {
        if (_accountName is null || AccountButton is null) return;
        bool compact = _lightCompact == true;
        int size = compact ? 16 : 18;
        _accountName.AddThemeFontSizeOverride("font_size", size);
        float name = _accountName.GetThemeFont("font").GetStringSize(_accountName.Text, HorizontalAlignment.Left, -1f, size).X + 2f;
        _accountName.CustomMinimumSize = new Vector2(Math.Min(name, compact ? 130f : LayoutSize.X < 1500f ? 160f : 260f), 0f);
        float level = _accountLevel!.Visible ? _accountLevel.GetCombinedMinimumSize().X + 10f : 0f;
        AccountButton.CustomMinimumSize = new Vector2(_accountName.CustomMinimumSize.X + level + (compact ? 24f : 40f), 0f);
    }

    // ---- content ----------------------------------------------------------------------------------------------------

    private void ShowLight()
    {
        if (_data is null || _primary is null || !IsInsideTree()) return;
        MapCatalog maps = OnlineService.Get(GetTree()).Catalog.Maps;
        MenuDashboardFeed<ServerListResponse> games = _data.Games;
        bool offline = games.Unavailable;
        bool looking = !offline && games.Value is null;
        ServerListResponse? list = offline ? null : games.Value;
        IReadOnlyList<ServerEntry> waiting = MenuSessions.Waiting(list, LightProblem, PingOf);
        int open = MenuSessions.Open(list, LightProblem).Count();
        RejoinChoice? offer = _rejoin?.Offer;
        _quickJoin = waiting.Count > 0 ? waiting[0] : null;
        _action = offer is not null ? LightAction.Rejoin : _quickJoin is not null ? LightAction.QuickJoin : LightAction.Bots;
        string botNote = _startingBots ? "Setting up your match…" : $"On {MapName(maps, _botMap)}. Pick your side, then start.";
        switch (_action)
        {
            case LightAction.Rejoin:
                _primary.Target("rejoin");
                _primary.Set("Rejoin your round", (offer!.Map.Length > 0 ? MapName(maps, offer.Map) + " on " : string.Empty) + offer.ServerName);
                break;
            case LightAction.QuickJoin:
                _primary.Target("join:" + _quickJoin!.Id);
                _primary.Set("Quick join", Describe(_quickJoin, maps));
                break;
            default:
                _primary.Target("bots");
                _primary.Set("Play against bots", botNote);
                break;
        }

        RejoinButton = _action == LightAction.Rejoin ? _primary : null;
        _bots!.Set("Play against bots", _startingBots ? "Setting up…" : "No connection needed");
        _find!.Set("Find a session", offline ? "On your local network" : looking ? "Looking…" : waiting.Count > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{open:N0} to join") : open > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{open:N0} open, nobody in yet") : "None open");
        _host!.Set("Create a session", offline ? "For your local network" : waiting.Count > 0 || looking
            ? MenuSessions.Count(_installedMaps, "map", "maps") + " installed" : "Others can join you");
        MenuActivity hubs = _data.Hubs is { Unavailable: false, Value: { } h } ? MenuDashboardModel.Activity(h, ServerKind.Hub) : default;
        _hub!.Set("Visit the hub", hubs.Sessions == 0 ? _data.Hubs.Value is null ? string.Empty : "None open"
            : hubs.Players == 0 ? "Nobody there yet" : MenuSessions.Count(hubs.Players, "player", "players") + " there");
        (int done, int total) = TrainingDone();
        _training!.Set(done == 0 ? "Start training" : done < total ? "Continue training" : "Training",
            string.Create(CultureInfo.InvariantCulture, $"{done} of {total} maps done"));

        LightRow[] rows = offline ? [_find, _host, _address!, _training]
            : waiting.Count > 0 ? [_find, _host, _hub] : [_host, _find, _hub, _training];
        IEnumerable<LightRow> shown = rows;
        if (_action != LightAction.Bots) shown = shown.Prepend(_bots);
        if (_action == LightAction.Rejoin) shown = shown.Where(r => r != _training).Prepend(_notNow!);
        ArrangeRows([.. shown]);
        ShowSessions(waiting, maps, offline, looking);

        _online!.Text = offline ? "Offline " : _data.Status is { Unavailable: false, Value.PlayersOnline: { } count }
            ? string.Create(CultureInfo.InvariantCulture, $"{count:N0} online ") : string.Empty;
        ShowLightAccount();
        string announcement = string.Join(' ', _data.Announcement.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        _notice!.Text = announcement;
        _notice.TooltipText = announcement;
        SetShown(_notice, announcement.Length > 0);
        FitLight();
        LinkColumns();
    }

    /// <summary>Right goes from the rows to the panel beside them and Left goes back to the large action.</summary>
    private void LinkColumns()
    {
        LightButton[] side = [.. _sessionRows, _retry!, _notice!];
        LightButton[] shown = [.. side.Where(b => b.IsVisibleInTree())];
        foreach (LightRow row in _left!.GetChildren().OfType<LightRow>())
            row.FocusNeighborRight = shown.Length > 0 ? row.GetPathTo(shown[0]) : row.GetPathTo(row);
        foreach (LightButton button in side) button.FocusNeighborLeft = button.GetPathTo(_primary!);
    }

    private static string MapName(MapCatalog maps, string map) => MenuSessions.Spoken(MapTitles.Of(maps, map));

    private string Describe(ServerEntry session, MapCatalog maps)
    {
        int pingMs = PingOf(session);
        string map = session.Map.Length > 0 ? MapName(maps, session.Map) : session.Name;
        string text = $"{map} {MenuSessions.Needs(session)}.";
        return pingMs < 0 ? text : string.Create(CultureInfo.InvariantCulture, $"{text} {pingMs} ms.");
    }

    private void ShowSessions(IReadOnlyList<ServerEntry> waiting, MapCatalog maps, bool offline, bool looking)
    {
        SetShown(_sessionsHeader!, waiting.Count > 0);
        for (int i = 0; i < _sessionRows.Count; i++)
        {
            if (i < waiting.Count) _sessionRows[i].Show(waiting[i], maps, PingOf(waiting[i]));
            SetShown(_sessionRows[i], i < waiting.Count);
        }

        var message = (Control)_messagePanel!.GetParent();
        if (offline)
        {
            bool noServer = OnlineSettings.Current.MasterUrl.Length == 0;
            _messageTitle!.Text = noServer ? "No session server is set" : "Can’t reach the session server";
            _messageText!.Text = noServer ? "Online sessions, the hub and your account need one. Set its address when you create a session."
                : "Online sessions, the hub and your account need it. Check your internet connection. If that works, the server may be down.";
            _retry!.Text = _data!.Games.Loading ? "Trying…" : "Try again";
            SetShown(_retry, !noServer);
        }
        else
        {
            _messageTitle!.Text = looking ? "Looking for sessions…" : "Nobody is waiting right now";
            _messageText!.Text = looking ? "Sessions that need players appear here."
                : "Create a session and it appears here for everyone online. Add bots to play while you wait.";
            SetShown(_retry!, false);
        }

        SetShown(message, waiting.Count == 0);
    }

    private void ShowLightAccount()
    {
        AccountInfo? account = _data!.SignedIn ? _data.Account : null;
        PlayerRank rank = RankBadge.OfAccount(account);
        _accountName!.Text = !_data.SignedIn ? "Sign in" : account?.Name is { Length: > 0 } name ? name : "Signed in";
        _accountLevel!.Text = rank.IsNone ? string.Empty : RankBadge.Text(rank);
        _accountLevel.Visible = !rank.IsNone;
        AccountButton!.TooltipText = rank.IsNone ? _accountName.Text : _accountName.Text + "\n" + RankBadge.Describe(rank);
        FitAccount();
    }

    /// <summary>Shows these rows in this order. A row that goes takes the focus back to the large action.</summary>
    private void ArrangeRows(IReadOnlyList<LightRow> rows)
    {
        foreach (LightRow row in _left!.GetChildren().OfType<LightRow>())
            if (row != _primary && !rows.Contains(row)) SetShown(row, false);
        int at = _primary!.GetIndex() + 1;
        foreach (LightRow row in rows)
        {
            if (row.GetIndex() != at) _left.MoveChild(row, at);
            SetShown(row, true);
            at++;
        }
    }

    private void SetShown(Control control, bool shown)
    {
        if (control.Visible == shown) return;
        if (!shown && GetViewport().GuiGetFocusOwner() is { } owner && (owner == control || control.IsAncestorOf(owner))) _primary?.GrabFocus();
        control.Visible = shown;
    }

    private static (int Done, int Total) TrainingDone()
    {
        TutorialProgress progress = TutorialProfile.Current;
        int done = 0, total = 0;
        for (int team = 0; team < 2; team++)
        {
            for (int i = 0; i < TutorialMaps.Of(team).Count; i++, total++)
                if (progress.GetMapTutorialDone(i, team)) done++;
        }

        return (done, total);
    }

    // ---- sessions ---------------------------------------------------------------------------------------------------

    private string? LightProblem(ServerEntry session)
    {
        MasterApi.TryParseHex(session.Protocol, out ulong protocol);
        MasterApi.TryParseHex(session.Content, out ulong content);
        return ServerBrowserScreen.JoinProblem(OnlineService.Get(GetTree()), protocol, session.Map, content, session.RequireAccounts,
            session.Players, session.MaxPlayers);
    }

    private int PingOf(ServerEntry session) => _pings.GetValueOrDefault(session.Id, -1);

    /// <summary>Asks the listed servers that answer directly for their ping. The rest are shown without one.</summary>
    private void PollPings(double delta)
    {
        if (AccountSettings.Isolated || _data?.Games is not { Unavailable: false, Value: { } list }) return;
        _requery -= delta;
        if (_requery <= 0)
        {
            _requery = ServerQuery.RequerySeconds;
            try
            {
                _query ??= new ServerQuery(new StopwatchClock());
            }
            catch (InvalidOperationException)
            {
                // No query socket: the list still joins, without pings.
                _requery = 60;
                return;
            }

            foreach (ServerEntry session in list.Servers)
            {
                if (session.Kind == ServerKind.Game && session.Reachability == Reachability.Direct && session.Port > 0 &&
                    IPAddress.TryParse(session.Address, out IPAddress? address))
                    _query.QueryServer(new IPEndPoint(address, session.Port), session.Id);
            }
        }

        if (_query is null) return;
        _query.Poll();
        bool changed = false;
        foreach (ServerQueryResult answer in _query.Results)
        {
            if (answer.Tag is not { } id || _pings.GetValueOrDefault(id, -1) == answer.PingMs) continue;
            _pings[id] = answer.PingMs;
            changed = true;
        }

        if (changed) ShowLight();
    }

    // ---- actions ----------------------------------------------------------------------------------------------------

    private void PressPrimary()
    {
        switch (_action)
        {
            case LightAction.Rejoin:
                _rejoin?.Rejoin();
                break;
            case LightAction.QuickJoin when _quickJoin is { } session:
                JoinListed(session);
                break;
            default:
                PlayAgainstBots();
                break;
        }
    }

    private void JoinListed(ServerEntry session) => FrontEnd.ShowServerBrowser(GetTree(), session.Id, session.Name, null);

    /// <summary>The rules the player last hosted with (else the default map's), with bots in every empty place.</summary>
    private static LobbySetup BotSetup(MapCatalog maps)
    {
        var list = maps.ListMaps().Where(m => maps.GetCatalogEntry(m.Id)?.Kind is not (MapKind.Menu or MapKind.Training))
            .Select(m => (m.Id, m.Id)).ToList();
        return HostScreen.StartSetup(OnlineSettings.Current, maps, list) with { Bots = BotFill.Fill };
    }

    /// <summary>
    /// A session on this PC only: not listed, no port opened to the network and no account needed. It opens in the Lobby
    /// Room, where the player picks a side and starts. The saved host settings stay as they are.
    /// </summary>
    private async void PlayAgainstBots()
    {
        if (_startingBots) return;
        _startingBots = true;
        ShowStatus(string.Empty);
        ShowLight();
        // Let the notice be drawn before the host setup holds the frame.
        SceneTree tree = GetTree();
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (!IsInstanceValid(this) || !IsInsideTree() || tree.CurrentScene != this) return;
        OnlineService service = OnlineService.Get(tree);
        LobbySetup setup = BotSetup(service.Catalog.Maps);
        bool hosted = service.Host(new HostRequest
        {
            Name = "Match against bots",
            Setup = setup,
            BotLineup = BotLineup.FromText(OnlineSettings.Current.HostBots),
            MaxPlayers = setup.MaxPlayers,
            Port = 0,
            LanPort = 0,
            Listed = false,
            Upnp = false,
            LoopbackOnly = true,
        });
        if (hosted) return;
        _startingBots = false;
        ShowStatus(service.LastError ?? "Could not start the match.");
        ShowLight();
    }

    private void ProcessLight(double delta)
    {
        FitLight();
        PollPings(delta);
        bool pad = SettingsStore.Current.Pad.Enabled && _padInUse;
        string select = pad ? "A" : "Enter", quit = pad ? "B" : "Esc";
        if (_selectKey!.Text != select) _selectKey.Text = select;
        if (_quitKey!.Text != quit) _quitKey.Text = quit;
    }

    /// <summary>The key hints follow the device in use.</summary>
    public override void _Input(InputEvent @event)
    {
        if (!_light) return;
        if (@event is InputEventJoypadButton or InputEventJoypadMotion { AxisValue: > 0.5f or < -0.5f }) _padInUse = true;
        else if (@event is InputEventMouseMotion or InputEventMouseButton || (@event is InputEventKey && !PadMenus.ButtonPressedNear(Time.GetTicksMsec()))) _padInUse = false;
    }

    /// <summary>Escape asks to quit, as the page's Quit does in the other looks.</summary>
    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!_light)
        {
            base._UnhandledKeyInput(@event);
            return;
        }

        if (!IsVisibleInTree() || IsQueuedForDeletion() ||
            @event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        AskQuit();
    }
}
