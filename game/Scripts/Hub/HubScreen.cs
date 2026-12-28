using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Threading.Tasks;
using Godot;
using OpenScct.Project;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScctGame.Match;
using OpenScctGame.Online;
using OpenScctGame.UI;

namespace OpenScctGame.Hub;

/// <summary>
/// The hub's page (an OpenSCCT addition; docs/MENUS.md "In the light"): the hubs open now, the official ones first and then
/// the nearest, each joined with one press. Beside them the visit (name and the side to arrive as), a hub's address to join,
/// and hosting a hub on this PC. The hub service moves on to the play scene once the hub map is in; a hub that does not
/// answer brings the player back here with the reason.
/// </summary>
public partial class HubScreen : MenuPage
{
    private sealed class Row
    {
        public required ServerEntry Entry { get; init; }

        public int PingMs { get; set; } = -1;

        public LightLobbyRow? Line { get; set; }
    }

    private readonly List<Row> _rows = new();
    private LineEdit? _address;
    private LineEdit? _name;
    private LightChoices? _side;
    private LightValueRow? _listed;
    private LightPageFrame? _frame;
    private VBoxContainer? _hubs;
    private Label? _empty;
    private int _team;
    private Task<ServerListResponse>? _list;
    private ServerQuery? _query;
    private double _requery;

    /// <summary>The address typed last time (this process).</summary>
    public static string LastAddress { get; set; } = "127.0.0.1:" + HubService.DefaultPort.ToString(CultureInfo.InvariantCulture);

    public Button? JoinButton { get; private set; }

    public Button? HostButton { get; private set; }

    public Button? RefreshButton { get; private set; }
    public Button? HelpButton { get; private set; }
    internal ProjectLinkActions? HelpActions { get; init; }

    /// <summary>Hubs to show instead of asking the master server (tests).</summary>
    internal IReadOnlyList<ServerEntry>? Preview { get; init; }

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    /// <summary>Shows the page as the current scene.</summary>
    public static HubScreen Show(SceneTree tree) => FrontEnd.Show(tree, new HubScreen());

    public override void _Ready()
    {
        Name = "HubScreen";
        BuildCanvas(responsive: true);
        LightPageFrame frame = _frame = new LightPageFrame(this, PageCanvas, "The hub", new LightTopBar(LightTab.Play, () => FrontEnd.ShowServerBrowser(GetTree())), Back,
            ("Enter", "A", "Select"), ("Tab", string.Empty, "Next group"));
        var body = new HBoxContainer { Name = "HubBody" };
        frame.Gap(body, 12, 28, 32);
        frame.Add(body);

        var left = new VBoxContainer { Name = "Hubs", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        frame.Gap(left, 6, 8, 10);
        body.AddChild(left);
        frame.Caption(left, "Open now");
        _empty = frame.Note(left, "NoHubs", string.Empty);
        _hubs = new VBoxContainer { Name = "HubList", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        frame.Gap(_hubs, 4, 5, 6);
        left.AddChild(new LightScroll("HubScroll", _hubs) { SizeFlagsVertical = SizeFlags.ExpandFill });
        frame.Fit(_ => FitRows());
        var under = new HBoxContainer { Name = "UnderHubs" };
        frame.Gap(under, 4, 6, 8);
        left.AddChild(under);
        LightButton refresh = frame.Button(under, "RefreshHubs", "Refresh", Refresh, UiLight.Line);
        RefreshButton = refresh;
        LightButton help = frame.Button(under, "HelpFeedbackButton", "Help and feedback", () => HelpFeedbackScreen.Open(this, HelpButton, actions: HelpActions), UiLight.Line);
        HelpButton = help;

        VBoxContainer side = frame.Panel(body, "HubSide");
        var panel = (Control)side.GetParent();
        frame.Fit(s => panel.CustomMinimumSize = new Vector2(LightPageFrame.Pick(s, 350f, 460f, 600f), 0f));
        var parts = new VBoxContainer { Name = "Parts", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        frame.Gap(parts, 4, 6, 8);
        side.AddChild(new LightScroll("SideScroll", parts) { SizeFlagsVertical = SizeFlags.ExpandFill });
        frame.Caption(parts, "Your visit");
        _name = Field("PlayerName", "Your name", UiSettings.Current.PlayerName, "Your name");
        _name.MaxLength = 20;
        _side = new LightChoices("Side", ChooseSide);
        parts.AddChild(_side);
        ChooseSide(0);
        frame.Fit(s => _side.Fit(s == PlayRowSize.Compact));

        Space();
        frame.Caption(parts, "Join by address");
        _address = Field("Address", "Hub address", LastAddress, "Address or address:port");
        _address.TextSubmitted += _ => JoinAddress();
        LightButton join = frame.Button(parts, "JoinHub", "Join this address", JoinAddress, UiLight.Line);
        JoinButton = join;

        Space();
        frame.Caption(parts, "Host a hub");
        frame.Note(parts, "HostNote", "It opens on this PC and takes you in. It closes when you leave. Others need UDP port " +
            HubService.DefaultPort.ToString(CultureInfo.InvariantCulture) + " to reach it.");
        _listed = new LightValueRow("Listed", ToggleListed);
        parts.AddChild(_listed);
        frame.Fit(s => _listed.Fit(s == PlayRowSize.Compact));
        ShowListed();
        LightButton host = frame.Button(parts, "HostHub", "Host a hub", Host, UiLight.Line);
        HostButton = host;

        frame.Groups = () => [((Control?)First ?? refresh, [left]), (_side.Current ?? (Control)_name, [_name, _side]), (join, [_address, join]), (host, [_listed, host])];
        frame.Enter = () => ((Control?)First ?? refresh).GrabFocus();
        AddChild(frame);
        frame.FitPage();
        refresh.GrabFocus();
        Refresh();
        if (HubService.Get(GetTree()).LastError is { } error) Say(error);

        LineEdit Field(string name, string caption, string text, string hint)
        {
            var field = new LineEdit { Name = name, Text = text, PlaceholderText = hint, AccessibilityName = caption, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            UiLight.StyleField(field);
            parts.AddChild(field);
            frame.Fit(s =>
            {
                field.CustomMinimumSize = new Vector2(0f, LightPageFrame.Pick(s, 38f, 44f, 50f));
                field.AddThemeFontSizeOverride("font_size", LightPageFrame.Pick(s, 16, 18, 20));
            });
            return field;
        }

        void Space()
        {
            var space = new Control { MouseFilter = MouseFilterEnum.Ignore };
            parts.AddChild(space);
            frame.Fit(s => space.CustomMinimumSize = new Vector2(0f, LightPageFrame.Pick(s, 2f, 8f, 16f)));
        }
    }

    private LightLobbyRow? First => _rows.Count > 0 ? _rows[0].Line : null;

    private void Say(string? text) => _frame!.Beside.Text = text ?? string.Empty;

    private void ChooseSide(int team)
    {
        _team = team;
        _side!.Set(["Arrive as a spy", "Arrive as a mercenary"], team);
    }

    private void ToggleListed()
    {
        OnlineSettings.Current.HubListed = !OnlineSettings.Current.HubListed;
        OnlineSettings.Current.Save();
        ShowListed();
    }

    private void ShowListed() => _listed!.Set("Show it in the hub list", LightRules.OnOff(OnlineSettings.Current.HubListed));

    private void FitRows()
    {
        foreach (Row row in _rows) row.Line?.Fit(_frame!.Size, dense: true);
    }

    /// <summary>A field keeps Up, Down and Escape for itself, so they are taken here.</summary>
    public override void _Input(InputEvent @event)
    {
        if (!IsVisibleInTree() || IsQueuedForDeletion() || GetViewport().GuiGetFocusOwner() is not LineEdit field || !PageCanvas.IsAncestorOf(field)) return;
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            GetViewport().SetInputAsHandled();
            Back();
            return;
        }

        bool down = @event.IsActionPressed("ui_down");
        if (!down && !@event.IsActionPressed("ui_up")) return;
        GetViewport().SetInputAsHandled();
        field.FindValidFocusNeighbor(down ? Side.Bottom : Side.Top)?.GrabFocus();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        HubService service = HubService.Get(GetTree());
        if (service.Busy) Say(service.Status);

        if (_list is { IsCompleted: true } list)
        {
            _list = null;
            if (list.IsCompletedSuccessfully)
            {
                Listed(list.Result);
            }
            else
            {
                _empty!.Text = "The hub list did not come. Try again or join a hub by its address.";
                if (!service.Busy) Say(list.Exception?.InnerException?.Message);
            }
        }

        if (_query is { } query)
        {
            // The pings stay current while the page is open (a first answer is often slow).
            _requery += delta;
            if (_requery >= ServerQuery.RequerySeconds)
            {
                _requery = 0;
                QueryAll(query);
            }

            query.Poll();
            if (TakePings(query))
            {
                Redraw();
            }
        }
    }

    public override void _ExitTree()
    {
        _query?.Dispose();
        _query = null;
    }

    private void Refresh()
    {
        Clear();
        _query?.Dispose();
        _query = null;
        if (!HubService.Get(GetTree()).Busy) Say(null);
        if (Preview is { } preview)
        {
            Listed(new ServerListResponse { Servers = [.. preview] });
            return;
        }

        _list = HubService.Get(GetTree()).ListHubs();
        _empty!.Text = _list is null ? "No master server is set in Options. Join a hub by its address." : "Looking for hubs…";
    }

    private void Clear()
    {
        // The focus must not go down with a row.
        if (_rows.Exists(r => r.Line is { } line && line.HasFocus())) RefreshButton!.GrabFocus();
        foreach (Row row in _rows) row.Line?.QueueFree();
        _rows.Clear();
    }

    private void Listed(ServerListResponse list)
    {
        Clear();
        foreach (ServerEntry e in list.Servers)
        {
            _rows.Add(new Row { Entry = e });
        }

        Sort();
        try
        {
            _query = new ServerQuery(new StopwatchClock());
            _requery = 0;
            QueryAll(_query);
        }
        catch (InvalidOperationException)
        {
            // No pings without a query socket; the list still joins.
            _query = null;
        }

        Redraw();
        _empty!.Text = _rows.Count == 0 ? "No hub is open right now. Host one or join one by its address." : "The official hubs come first and then the nearest.";
        if (RefreshButton!.HasFocus()) First?.GrabFocus();
    }

    /// <summary>Asks every listed hub for its info (the ping column).</summary>
    private void QueryAll(ServerQuery query)
    {
        foreach (Row r in _rows)
        {
            if (IPAddress.TryParse(r.Entry.Address, out IPAddress? ip) && r.Entry.Port > 0)
            {
                query.QueryServer(new IPEndPoint(ip, r.Entry.Port), r.Entry.Id);
            }
        }
    }

    private bool TakePings(ServerQuery query)
    {
        bool changed = false;
        foreach (ServerQueryResult r in query.Results)
        {
            foreach (Row row in _rows)
            {
                if (row.Entry.Id == r.Tag && row.PingMs != r.PingMs)
                {
                    row.PingMs = r.PingMs;
                    changed = true;
                }
            }
        }

        if (changed)
        {
            Sort();
        }

        return changed;
    }

    /// <summary>Official hubs first, then the nearest (lowest ping, unknown last), then the fullest.</summary>
    private void Sort() => _rows.Sort((a, b) =>
    {
        if (a.Entry.Trusted != b.Entry.Trusted)
        {
            return b.Entry.Trusted.CompareTo(a.Entry.Trusted);
        }

        int pa = a.PingMs < 0 ? int.MaxValue : a.PingMs;
        int pb = b.PingMs < 0 ? int.MaxValue : b.PingMs;
        return pa != pb ? pa.CompareTo(pb) : b.Entry.Players.CompareTo(a.Entry.Players);
    });

    private string? Problem(ServerEntry e)
    {
        HubService service = HubService.Get(GetTree());
        if (MasterApi.TryParseHex(e.Protocol, out ulong protocol) && protocol != 0 &&
            protocol != service.Classes.ComputeProtocolHash())
        {
            return "it runs another version of the game";
        }

        if (MasterApi.TryParseHex(e.Content, out ulong content) && content != 0 &&
            service.Catalog.Maps.FindMap(e.Map) is { } map && map.ContentHash != content)
        {
            return "it has another hub map";
        }

        return e.MaxPlayers > 0 && e.Players >= e.MaxPlayers ? "it is full" : null;
    }

    private void Redraw()
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            Row row = _rows[i];
            ServerEntry e = row.Entry;
            if (row.Line is null)
            {
                row.Line = new LightLobbyRow("Hub_" + e.Id, () => Join(e), own: false);
                row.Line.Target(e.Id);
                row.Line.HideRank();
                _hubs!.AddChild(row.Line);
            }

            _hubs!.MoveChild(row.Line, i);
            var facts = new List<string>();
            if (Problem(e) is { } problem) facts.Add(problem);
            facts.Add(e.Trusted ? "official" : e.Dedicated ? "dedicated server" : "hosted by a player");
            if (row.PingMs >= 0) facts.Add(row.PingMs.ToString(CultureInfo.InvariantCulture) + " ms");
            if (e.Region.Length > 0) facts.Add(e.Region);
            string about = string.Join(", ", facts);
            string players = string.Create(CultureInfo.InvariantCulture, $"{e.Players} of {e.MaxPlayers} here");
            row.Line.Set(new LobbyRowText(string.Empty, e.Name, char.ToUpperInvariant(about[0]) + about[1..], players, e.Players > 0, Talking: false));
        }

        FitRows();
    }

    private void Join(ServerEntry hub)
    {
        if (Problem(hub) is { } problem) Say($"You cannot join {hub.Name}: {problem}.");
        else HubService.Get(GetTree()).JoinListed(hub.Id, hub.Name, PlayerName, Team);
    }

    private void JoinAddress()
    {
        string address = _address?.Text ?? string.Empty;
        try
        {
            string target = HubService.Normalise(address);
            LastAddress = target;
            HubService.Get(GetTree()).Join(target, PlayerName, Team);
        }
        catch (ArgumentException e)
        {
            Say(e.Message);
        }
    }

    private string PlayerName => _name?.Text ?? "Player";

    private int Team => _team;

    private void Back()
    {
        // A visit still connecting (or a hub this PC opened) stops with the page.
        HubService.Get(GetTree()).Leave(showMenu: false);
        FrontEnd.ShowMainMenu(GetTree());
    }

    private void Host()
    {
        HubService service = HubService.Get(GetTree());
        string name = PlayerName;
        int team = Team;
        AccountService.Get(GetTree()).PrepareAppearance(() =>
        {
            if (service.HostAndJoin(HubService.DefaultPort, name, team))
            {
                LastAddress = service.Host!.LocalAddress;
            }
            else Say(service.LastError);
        });
    }
}
