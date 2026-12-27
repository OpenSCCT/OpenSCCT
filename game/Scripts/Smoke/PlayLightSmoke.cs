using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Hud;
using OpenScctGame.Online;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=play-light</c>: the Play page in the "In the light" look (docs/MENUS.md) with a full list, an empty one,
/// while it loads, without the session server and with very long names, from 800 x 600 to 4K. It checks what fits, what the
/// large button offers for each kind of session, the filters, the keys, Q and E between Home and Play and what the mouse
/// does. Then it finds a real session with a password on this PC and joins it as a mercenary. With SVM_PLAY_SHOTS and a
/// window it saves every page.
/// </summary>
public sealed class PlayLightSmoke : SmokeTest
{
    public const string TestName = "play-light";

    private const int SettleFrames = 8, LanPort = 28977;
    private const string Password = "lantern";

    private static readonly Vector2I[] Sizes =
    [
        new(800, 600), new(1024, 768), new(1280, 720), new(1280, 800), new(1600, 900), new(1920, 1080),
        new(2560, 1440), new(3440, 1440), new(3840, 1080), new(3840, 2160),
    ];

    private static readonly string[] States = ["busy", "quiet", "loading", "offline", "no-server", "long"];

    /// <summary>The busy list in order: the large button, what explains it, a password field and Watch instead.</summary>
    private static readonly (string Id, string Button, string Reason, bool Password, bool Watch)[] Kinds =
    [
        ("a", "Join as a mercenary", "", false, true), ("d", "Join as a spy", "", true, true), ("c", "Join", "", false, true),
        ("h", "Join", "", false, true), ("b", "Join", "You watch until the next round starts.", false, false),
        ("e", "Watch", "Every place is taken.", false, false), ("g", "", "This session runs another version of the game.", false, false),
        ("f", "Maps and content", "You do not have the map", false, false),
    ];

    private readonly List<string> _problems = [];
    private UiLook _before;
    private string _masterBefore = string.Empty;
    private int _lanBefore, _state, _size, _frames, _stage;
    private ListenHost? _host;
    private ulong _since;
    private bool _joined;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SceneTree tree = context.Tree;
        _frames++;
        switch (_stage)
        {
            case 0:
                if (!AccountSettings.Isolated) return SmokeResult.Fail("this check needs isolated settings");
                _before = UiStyle.Look;
                _masterBefore = OnlineSettings.Current.MasterUrl;
                _lanBefore = OnlineSettings.Current.LanPort;
                // Never the port of a game somebody hosts on this PC.
                OnlineSettings.Current.LanPort = LanPort;
                UiStyle.Look = UiLook.Light;
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                if (_frames < SettleFrames) return SmokeResult.Running;
                if (tree.CurrentScene is not ServerBrowserScreen { JoinLight: not null } page) return Finish(tree, "the light Play page did not open");
                CheckPage(tree, page, States[_state], Sizes[_size]);
                MenuPage.Shot(tree.Root, $"play-light-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                return Choices(tree);
            case 3:
                return Tabs(tree);
            case 4:
                return LastTab(tree);
            default:
                return RealJoin(tree);
        }
    }

    private SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        _since = Time.GetTicksMsec();
        return SmokeResult.Running;
    }

    private SmokeResult Finish(SceneTree tree, string? failure = null)
    {
        UiStyle.Look = _before;
        OnlineSettings.Current.MasterUrl = _masterBefore;
        OnlineSettings.Current.LanPort = _lanBefore;
        MenuDashboardService.Get(tree).SetPreview(null);
        _host?.Dispose();
        _host = null;
        if (failure is not null) _problems.Add(failure);
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {Sizes.Length} window sizes, every kind of session, filters, keys, tabs and a real join with a password")
            : SmokeResult.Fail(string.Join("; ", _problems.Take(12)));
    }

    private static void Open(SceneTree tree, string state, Vector2I size)
    {
        if (DisplayServer.GetName() != "headless")
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            DisplayServer.WindowSetSize(size);
        }

        tree.Root.Size = size;
        OnlineSettings.Current.MasterUrl = state == "no-server" ? string.Empty : "http://127.0.0.1:9";
        MenuDashboardService.Get(tree).SetPreview(Preview(state));
        ServerBrowserScreen page = FrontEnd.ShowServerBrowser(tree);
        foreach ((string id, int ping) in new[] { ("a", 24), ("b", 31), ("c", 46), ("d", 58), ("e", 39) }) page.SetPing(id, ping);
    }

    private void CheckPage(SceneTree tree, ServerBrowserScreen page, string state, Vector2I size)
    {
        string where = $"{size.X}x{size.Y} {state}: ";
        bool list = state is "busy" or "long";
        string title = state switch
        {
            "quiet" => "No sessions are open",
            "loading" => "Looking for sessions…",
            "offline" => "Can’t reach the session server",
            "no-server" => "No session server is set",
            _ => string.Empty,
        };
        Expect(Shown(page, "ListMessage") != list, where + "the message shows at the wrong time");
        Expect(Shown(page, "Details") == list, where + "the details show at the wrong time");
        if (!list) Expect(((Label)page.FindChild("MessageTitle", true, false)).Text == title, where + "the message says " + ((Label)page.FindChild("MessageTitle", true, false)).Text);
        if (state == "busy")
        {
            string order = string.Join(',', page.ShownPlayRows.Select(r => r.Key["master:".Length..]));
            Expect(order == "a,d,c,h,b,e,g,f", where + "the order is " + order);
            Expect(page.Chosen?.Key == "master:a" && tree.Root.GuiGetFocusOwner() == page.ShownPlayRows[0], where + "the first session is not the one in use");
            Expect(page.JoinLight!.Text == "Join as a mercenary", where + "the large button says " + page.JoinLight.Text);
        }
        else if (!list) Expect(tree.Root.GuiGetFocusOwner() is LightButton, where + "nothing has the focus");

        Expect(Lit(page) == 1, where + $"{Lit(page)} items are lit");
        foreach (string name in new[] { "TabHome", "TabPlay", "Options", "Account", "JoinAddress", "CreateSession", "FilterAll", "FilterNoPassword", "Refresh", "Back", "ConnectMode" })
            Expect(Shown(page, name), where + "missing " + name);
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Select(p => where + p));
        // The long names are cut on purpose. Everything else must be readable in full.
        if (state != "long") _problems.AddRange(LayoutCheck.Problems(page, size.X).Where(p => !p.StartsWith("'A place for", StringComparison.Ordinal)).Select(p => where + p));
        var main = (Control)page.FindChild("Main", true, false);
        Expect(main.GetCombinedMinimumSize().X <= main.Size.X + 1f && main.GetCombinedMinimumSize().Y <= main.Size.Y + 1f,
            where + $"the page needs {main.GetCombinedMinimumSize()} and has {main.Size}");
        foreach (string strip in new[] { "TopBar", "Footer" })
        {
            var bar = (Control)page.FindChild(strip, true, false);
            Expect(bar.GetCombinedMinimumSize().X <= bar.Size.X + 1f, where + strip + " does not fit");
        }

        if (list) Expect(((Control)page.FindChild("SessionScroll", true, false)).Size.Y >= 160f, where + "the list has no room");
    }

    /// <summary>Each kind of session with its button, then the filters, the way to the button and back, and the mouse.</summary>
    private SmokeResult Choices(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "busy", new Vector2I(1600, 900));
        if (_frames < SettleFrames) return SmokeResult.Running;
        var page = (ServerBrowserScreen)tree.CurrentScene!;
        // Every few frames the next one, so that a saved picture shows it.
        if (_frames < SettleFrames + (Kinds.Length * 3))
        {
            if ((_frames - SettleFrames) % 3 != 2) return SmokeResult.Running;
            (string id, string button, string reason, bool password, bool watch) = Kinds[(_frames - SettleFrames) / 3];
            Expect(page.Chosen?.Key == "master:" + id, $"Down reached {page.Chosen?.Key} instead of {id}");
            Expect(Lit(page) == 1, $"{Lit(page)} items are lit on {id}");
            Expect(button.Length == 0 ? !page.JoinLight!.Visible : page.JoinLight!.Visible && page.JoinLight.Text == button, $"{id} offers {page.JoinLight!.Text}");
            string said = Shown(page, "DetailsReason") ? ((Label)page.FindChild("DetailsReason", true, false)).Text : string.Empty;
            Expect(said.StartsWith(reason, StringComparison.Ordinal) && (said.Length > 0) == (reason.Length > 0), $"{id} explains '{said}'");
            Expect(Shown(page, "Password") == password, $"{id} asks for a password at the wrong time");
            Expect(Shown(page, "Watch") == watch, $"{id} offers to watch at the wrong time");
            MenuPage.Shot(tree.Root, "play-light-chosen-" + id);
            Press(tree, Key.Down);
            return SmokeResult.Running;
        }

        LightPlayRow first = page.ShownPlayRows[0], third = page.ShownPlayRows[2];
        first.GrabFocus();
        Press(tree, Key.Right);
        Expect(tree.Root.GuiGetFocusOwner() == page.JoinLight, "Right did not reach the large button");
        Press(tree, Key.Left);
        Expect(tree.Root.GuiGetFocusOwner() == first, "Left did not go back to the session");

        // The mouse: moving over a row lights it only, a click shows it.
        Mouse(tree, third, move: true);
        Expect(third.HasFocus() && page.Chosen?.Key == first.Key, "moving the mouse over a session changed the details");
        Mouse(tree, third, move: false);
        Expect(page.Chosen?.Key == third.Key && tree.CurrentScene == page && OnlineService.Get(tree).Client is null, "a click did not just show the session");

        void Filter(string name, string expected)
        {
            var chip = (Button)page.FindChild("Filter" + name, true, false);
            chip.EmitSignal(BaseButton.SignalName.Pressed);
            string shown = string.Join(',', page.ShownPlayRows.Select(r => r.Key["master:".Length..]));
            Expect(shown == expected, $"{name} shows {shown}");
        }

        Filter("SpyPlace", "d,c,b,g,f");
        Filter("SpyPlace", "a,d,c,h,b,e,g,f");
        Filter("MercPlace", "a,c,g,f");
        Filter("NoPassword", "a,c,g,f");
        Filter("HideFull", "a,c,g,f");
        Filter("Saved", "");
        Expect(((Label)page.FindChild("MessageTitle", true, false)).Text == "Nothing saved yet", "the empty Saved list does not say so");
        Filter("Local", "");
        Expect(((Button)page.FindChild("MessageButton", true, false)).Text == "Show all sessions", "there is no way back from the filters");
        ((Button)page.FindChild("MessageButton", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
        Expect(page.ShownPlayRows.Count == 8, "Show all sessions did not");

        // A session that goes gives its focus and its place to another.
        page.ShownPlayRows[0].GrabFocus();
        MenuDashboardSnapshot less = Preview("busy");
        MenuDashboardService.Get(tree).SetPreview(less with { Games = new(new ServerListResponse { Servers = [.. less.Games.Value!.Servers.Skip(1)] }) });
        Expect(page.ShownPlayRows.Count == 7 && tree.Root.GuiGetFocusOwner() == page.ShownPlayRows[0], "a session that went left nothing in use");
        page.JoinLight!.EmitSignal(BaseButton.SignalName.Pressed);
        Expect(OnlineService.Get(tree).Client is null && !Shown(page, "Status"), "a press meant for a session that went joined another");
        return Go(3);
    }

    /// <summary>E and Q step between Home, Play and the Armoury, but not while a question is open or a field takes the letters.</summary>
    private SmokeResult Tabs(SceneTree tree)
    {
        if (_frames == 1)
        {
            MenuDashboardService.Get(tree).SetPreview(Preview("busy"));
            FrontEnd.ShowMainMenu(tree);
        }

        if (_frames < SettleFrames) return SmokeResult.Running;
        if (_frames == SettleFrames)
        {
            Press(tree, Key.Q);
            Expect(tree.CurrentScene is MainMenu, "Q left the first page");
            Press(tree, Key.Escape);
            Press(tree, Key.E);
            Expect(tree.CurrentScene is MainMenu, "E changed the page behind a question");
            Press(tree, Key.Escape);
            (tree.CurrentScene as MainMenu)?.PrimaryRow?.GrabFocus();
            Press(tree, Key.E);
            Expect(tree.CurrentScene is ServerBrowserScreen, "E did not go to Play");
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 2) return SmokeResult.Running;
        if (tree.CurrentScene is not ServerBrowserScreen page) return Finish(tree, "the Play page left on its own");
        page.ShownPlayRows.First(r => r.Key == "master:d").GrabFocus();
        var field = (LineEdit)page.FindChild("Password", true, false);
        field.GrabFocus();
        field.Edit();
        Press(tree, Key.Q);
        Expect(tree.CurrentScene == page, "Q left the page while a password was typed");
        page.ShownPlayRows[0].GrabFocus();
        Expect(field.Text.Length == 0, "a typed password stayed for another session");
        Press(tree, Key.E);
        Expect(tree.CurrentScene is ArmouryScreen, "E did not go to the Armoury");
        return Go(4);
    }

    /// <summary>The last page with the bar: E stays there, Q goes back page by page.</summary>
    private SmokeResult LastTab(SceneTree tree)
    {
        if (_frames < SettleFrames) return SmokeResult.Running;
        if (_frames == SettleFrames)
        {
            Press(tree, Key.E);
            Expect(tree.CurrentScene is StatsScreen, "E did not go on to Career");
            Press(tree, Key.E);
            Expect(tree.CurrentScene is TutorialsScreen, "E did not go on to Learn");
            Press(tree, Key.E);
            Expect(tree.CurrentScene is TutorialsScreen, "E left the last page");
            Press(tree, Key.Q);
            Expect(tree.CurrentScene is StatsScreen, "Q did not go back to Career");
            Press(tree, Key.Q);
            Expect(tree.CurrentScene is ArmouryScreen, "Q did not go back to the Armoury");
            Press(tree, Key.Q);
            Expect(tree.CurrentScene is ServerBrowserScreen, "Q did not go back to Play");
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 2) return SmokeResult.Running;
        Press(tree, Key.Q);
        Expect(tree.CurrentScene is MainMenu, "Q did not go back to Home");
        return Go(5);
    }

    /// <summary>A hosted session with a password, found by the search of this PC and joined on the side that is asked for.</summary>
    private SmokeResult RealJoin(SceneTree tree)
    {
        OnlineService service = OnlineService.Get(tree);
        if (Time.GetTicksMsec() - _since > 40_000)
        {
            string state = "the real join got as far as " + tree.CurrentScene?.Name + " " + service.Client?.State + " " + service.LastError;
            service.Leave();
            return Finish(tree, state);
        }

        if (_frames == 1)
        {
            MenuDashboardService.Get(tree).SetPreview(Preview("quiet"));
            _host = ListenHost.Start(new HostRequest
            {
                Name = "Lantern room",
                Password = Password,
                Port = 0,
                LanPort = LanPort,
                LoopbackOnly = true,
                Upnp = false,
                Listed = false,
                MaxPlayers = 4,
                Setup = LobbySetup.ForMap(MapCatalog.TestBox, EGameMode.GM_Multi, service.Catalog.Maps.GetMapSettings(MapCatalog.TestBox), 4),
            }, service.Catalog.Maps, service.Classes);
            FrontEnd.ShowServerBrowser(tree);
            return SmokeResult.Running;
        }

        if (!_joined)
        {
            if (tree.CurrentScene is not ServerBrowserScreen page || page.ShownPlayRows.FirstOrDefault(r => r.Session?.Name.StartsWith("Lantern room", StringComparison.Ordinal) == true) is not { } row)
                return SmokeResult.Running;
            Expect(row.Session is { Source: SessionSource.Local, Password: true }, "the session on this PC is listed wrong");
            row.GrabFocus();
            Press(tree, Key.Enter);
            var field = (LineEdit)page.FindChild("Password", true, false);
            Expect(field.HasFocus() && service.Client is null, "Enter on a locked session did not ask for the password");
            MenuPage.Shot(tree.Root, "play-light-password");
            field.Text = Password;

            // An empty 4-place lobby has both sides open: ask for one here, as the button does when only one is left.
            page.JoinSide(1);
            _joined = true;
            return SmokeResult.Running;
        }

        if (tree.CurrentScene is not LobbyRoomScreen { Session: { } lobby } || lobby.Members.FirstOrDefault(m => m.IsLocal) is not { } me) return SmokeResult.Running;
        Expect(!lobby.IsHost, "the joined session is this player's own");
        Expect(me.Side == HudSide.Merc, "asked for the mercenaries, got " + me.Side);
        service.Leave();
        return Finish(tree);
    }

    private static bool Shown(Node page, string name) => page.FindChild(name, true, false) is Control c && c.IsVisibleInTree();

    private static int Lit(Node page)
    {
        int buttons = page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>()
            .Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper);
        return buttons + (page.FindChild("Password", true, false) is LineEdit field && field.HasFocus() ? 1 : 0);
    }

    private static void Press(SceneTree tree, Key key)
    {
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down };
            tree.Root.PushInput(e);
        }
    }

    private static void Mouse(SceneTree tree, Control target, bool move)
    {
        Vector2 at = target.GetGlobalRect().GetCenter();
        if (move)
        {
            using var motion = new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = new Vector2(3f, 0f) };
            tree.Root.PushInput(motion, true);
            return;
        }

        foreach (bool down in new[] { true, false })
        {
            using var click = new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down };
            tree.Root.PushInput(click, true);
        }
    }

    private void Expect(bool holds, string problem)
    {
        if (!holds) _problems.Add(problem);
    }

    private static MenuDashboardSnapshot Preview(string state)
    {
        MenuDashboardSnapshot online = MenuLightSmoke.Preview("waiting");
        string[] maps = [.. new[] { "AquaE", "ClubD", "SteeE", "MuseE" }.Select(m => MapImages.Default.FindMap(m) is null ? MapCatalog.TestBox : m)];
        ServerListResponse Sessions(params ServerEntry[] entries) => new() { Servers = entries };
        return state switch
        {
            "busy" => online with
            {
                Games = new(Sessions(
                    Session("a", "Marlow’s game", maps[0], 4, "Marlow", "Tern", "/Oxbow"),
                    Session("b", "Friday regulars", maps[1], 8, "Wren", "Pike", "Ada", "/Holt", "/Brook", "/Moss", "/Fen") with { Phase = SessionPhase.Match, Dedicated = true },
                    Session("c", "Night shift", maps[2], 4, "Heron", "/Vale"),
                    Session("d", "Beginners welcome", maps[3], 4, "/Reed", "/Lark") with { Password = true },
                    Session("e", "Best of three", maps[0], 4, "Ash", "Birch", "/Cedar", "/Elm"),
                    Session("f", "A map of our own", "NotInstalledMap", 4, "Rook"),
                    Session("g", "Last month’s build", maps[1], 4, "Finch", "/Crane") with { Protocol = "00000000deadbeef" },
                    // Two of these four are bots, which are listed but not counted.
                    Session("h", "Bots until you come", maps[2], 4, "Teal", "Bot Kay", "/Bot Lee", "/Bot Moe") with { Players = 1 })),
            },
            "long" => online with
            {
                Games = new(Sessions(Session("a", "A deliberately long session name that has to be cut before the edge of the row", maps[2], 24,
                    [.. Enumerable.Range(0, 23).Select(i => (i % 2 == 0 ? "" : "/") + "WWWWWWWWWWWWWWWWWWWW" + i)]) with
                { Password = true, Dedicated = true })),
                Status = MenuLightSmoke.Preview("long").Status,
                Account = MenuLightSmoke.Preview("long").Account,
            },
            _ => MenuLightSmoke.Preview(state),
        };
    }

    /// <summary>A listed session. A slash in front of a name puts that player on the mercenaries' side.</summary>
    private static ServerEntry Session(string id, string name, string map, int max, params string[] people) => new()
    {
        Id = id,
        Name = name,
        Map = map,
        Mode = (int)EGameMode.GM_Multi,
        Players = people.Length,
        MaxPlayers = max,
        Kind = ServerKind.Game,
        Phase = SessionPhase.Lobby,
        PlayerNames = [.. people.Select(p => p.TrimStart('/'))],
        PlayerTeams = [.. people.Select(p => (byte)(p[0] == '/' ? 1 : 0))],
    };
}
