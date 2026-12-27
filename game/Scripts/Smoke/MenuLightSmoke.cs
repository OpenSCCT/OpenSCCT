using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScctGame.Online;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=menu-light</c>: the main menu in the "In the light" look (docs/MENUS.md) with sessions waiting, with
/// nobody waiting, while the list loads, with the session server out of reach or not set, with a round to rejoin and with
/// very long names, from 800 x 600 to 4K. It checks what
/// the large action offers, that one item is lit, that every destination is there and fits, that keys move through the
/// rows, that a list change cannot redirect a press and that "Play against bots" opens a lobby. With SVM_PLAY_SHOTS and
/// a window it saves every page.
/// </summary>
public sealed class MenuLightSmoke : SmokeTest
{
    public const string TestName = "menu-light";

    private const int SettleFrames = 8;

    private static readonly Vector2I[] Sizes =
    [
        new(800, 600), new(1024, 768), new(1280, 720), new(1280, 800), new(1600, 900), new(1920, 1080),
        new(2560, 1440), new(3440, 1440), new(3840, 1080), new(3840, 2160),
    ];

    private static readonly string[] States = ["waiting", "quiet", "loading", "offline", "no-server", "rejoin", "long"];

    private static readonly string[] Always =
    [
        "Primary", "TabHome", "TabPlay", "Armoury", "StatsPage", "Tutorials", "Account", "Options", "FindGame", "Host",
        "WhatsNew", "AchievementsPage", "Demos", "Content", "HelpFeedbackButton", "Quit",
    ];

    private readonly List<string> _problems = [];
    private UiLook _before;
    private string _masterBefore = string.Empty;
    private int _state, _size, _frames, _stage;
    private ulong _pressAt;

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
                UiStyle.Look = UiLook.Light;
                return Go(1);
            case 1:
                if (_frames == 1)
                {
                    Resize(tree, Sizes[_size]);
                    // Only the page's words depend on the address: isolated runs never connect.
                    OnlineSettings.Current.MasterUrl = States[_state] == "no-server" ? string.Empty : "http://127.0.0.1:9";
                    MenuDashboardService.Get(tree).SetPreview(Preview(States[_state]));
                    RejoinService.Get(tree).SetPreview(States[_state] == "rejoin" ? new RejoinChoice("Session a", WaitingMaps[0], "a", null, null) : null);
                    FrontEnd.ShowMainMenu(tree);
                }

                if (_frames < SettleFrames) return SmokeResult.Running;
                if (tree.CurrentScene is not MainMenu { PrimaryRow: not null } menu) return Finish(tree, "the light main menu did not open");
                CheckPage(tree, menu, States[_state], Sizes[_size]);
                MenuPage.Shot(tree.Root, $"menu-light-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                return Keys(tree);
            case 3:
                return ListChange(tree);
            default:
                return Bots(tree);
        }
    }

    private SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        return SmokeResult.Running;
    }

    private SmokeResult Finish(SceneTree tree, string? failure = null)
    {
        UiStyle.Look = _before;
        OnlineSettings.Current.MasterUrl = _masterBefore;
        RejoinService.Get(tree).SetPreview(null);
        MenuDashboardService.Get(tree).SetPreview(null);
        if (failure is not null) _problems.Add(failure);
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {Sizes.Length} window sizes, keys, a list change and a match against bots")
            : SmokeResult.Fail(string.Join("; ", _problems.Take(12)));
    }

    private void CheckPage(SceneTree tree, MainMenu menu, string state, Vector2I size)
    {
        string where = $"{size.X}x{size.Y} {state}: ";
        LightRow primary = menu.PrimaryRow!;
        string[] rows = menu.ShownRows.Skip(1).Select(r => r.Name.ToString()).ToArray();
        (string title, string note, string order, int sessions) = state switch
        {
            "waiting" => ("Quick join", "needs one mercenary.", "PlayBots,FindGame,Host,Hub", 3),
            "long" => ("Quick join", "has ", "PlayBots,FindGame,Host,Hub", 1),
            "rejoin" => ("Rejoin your round", " on Session a", "RejoinDecline,PlayBots,FindGame,Host,Hub", 3),
            "offline" or "no-server" => ("Play against bots", "Pick your side", "FindGame,Host,JoinAddress,Training", 0),
            _ => ("Play against bots", "Pick your side", "Host,FindGame,Hub,Training", 0),
        };
        Expect(primary.Title == title && primary.Note.Contains(note, StringComparison.Ordinal), where + $"the large action says '{primary.Title}: {primary.Note}'");
        Expect(string.Join(',', rows) == order, where + "rows are " + string.Join(',', rows));
        Expect(menu.ShownSessionRows.Count() == sessions, where + $"{menu.ShownSessionRows.Count()} sessions shown");
        Expect(tree.Root.GuiGetFocusOwner() == primary, where + "the large action has no focus");
        Expect(menu.FindChild("Retry", true, false) is Button retry && retry.IsVisibleInTree() == (state == "offline"),
            where + "Try again shows at the wrong time");
        foreach (string name in Always)
        {
            Expect(menu.FindChild(name, true, false) is Button { Disabled: false } b && b.IsVisibleInTree(), where + "missing " + name);
        }

        _problems.AddRange(LayoutCheck.BoundsProblems(menu, size).Select(p => where + p));
        // The long names are cut on purpose. Everything else must be readable in full.
        if (state != "long") _problems.AddRange(LayoutCheck.Problems(menu, size.X).Select(p => where + p));
        if (menu.FindChild("LeftColumn", true, false) is Control left && menu.FindChild("RightColumn", true, false) is Control right &&
            menu.FindChild("TopBar", true, false) is Control bar && menu.FindChild("Footer", true, false) is Control foot)
        {
            Rect2 l = left.GetGlobalRect(), r = right.GetGlobalRect();
            Expect(!l.Intersects(r), where + "the columns overlap");
            Expect(l.Position.Y >= bar.GetGlobalRect().End.Y && r.Position.Y >= bar.GetGlobalRect().End.Y, where + "a column reaches under the top bar");
            Expect(l.End.Y <= foot.GetGlobalRect().Position.Y && r.End.Y <= foot.GetGlobalRect().Position.Y, where + "a column reaches under the footer");
            foreach (string line in new[] { "TopBar", "Footer" })
            {
                Control strip = (Control)menu.FindChild(line, true, false);
                Expect(strip.GetCombinedMinimumSize().X <= strip.Size.X + 1f, where + line + " does not fit");
            }
        }
        else _problems.Add(where + "a part of the page is missing");
    }

    /// <summary>Down walks the rows in order, right reaches the sessions, and exactly the focused item is lit.</summary>
    private SmokeResult Keys(SceneTree tree)
    {
        if (_frames == 1)
        {
            Resize(tree, new Vector2I(1600, 900));
            MenuDashboardService.Get(tree).SetPreview(Preview("waiting"));
            FrontEnd.ShowMainMenu(tree);
        }

        if (_frames < SettleFrames) return SmokeResult.Running;
        var menu = (MainMenu)tree.CurrentScene!;
        foreach (LightRow row in menu.ShownRows)
        {
            Expect(tree.Root.GuiGetFocusOwner() == row, "Down did not reach " + row.Name);
            Expect(Lit(menu) == 1, $"{Lit(menu)} items are lit on {row.Name}");
            Press(tree, Key.Down);
        }

        menu.PrimaryRow!.GrabFocus();
        Press(tree, Key.Right);
        Expect(tree.Root.GuiGetFocusOwner() is Control side && menu.FindChild("RightColumn", true, false).IsAncestorOf(side), "Right went to " + tree.Root.GuiGetFocusOwner()?.GetPath());
        menu.PrimaryRow.GrabFocus();
        Press(tree, Key.Up);
        Expect(tree.Root.GuiGetFocusOwner() is Control top && menu.FindChild("TopBar", true, false).IsAncestorOf(top), "Up did not reach the top bar");
        Press(tree, Key.Escape);
        Expect(menu.FindChild("ConfirmQuit", true, false) is not null, "Escape did not ask to quit");
        return Go(3);
    }

    /// <summary>The waiting session goes while the player presses: the press must not start what took its place.</summary>
    private SmokeResult ListChange(SceneTree tree)
    {
        if (_frames == 1)
        {
            MenuDashboardService.Get(tree).SetPreview(Preview("waiting"));
            FrontEnd.ShowMainMenu(tree);
        }

        if (_frames < SettleFrames) return SmokeResult.Running;
        if (tree.CurrentScene is not MainMenu { PrimaryRow: { } primary } menu) return Finish(tree, "the menu left on its own");
        if (_frames == SettleFrames)
        {
            LightSessionRow second = menu.ShownSessionRows.ElementAt(2);
            second.GrabFocus();
            MenuDashboardService.Get(tree).SetPreview(Preview("quiet"));
            Expect(tree.Root.GuiGetFocusOwner() == primary, "a session that went did not give the focus back");
            Expect(primary.Title == "Play against bots", "the large action kept a session that went");
            primary.EmitSignal(BaseButton.SignalName.Pressed);
            _pressAt = Time.GetTicksMsec();
            return SmokeResult.Running;
        }

        if (Time.GetTicksMsec() - _pressAt < LightButton.RetargetMs + 100) return SmokeResult.Running;
        Expect(OnlineService.Get(tree).Hosting is null, "a press meant for a session started a match");
        return Go(4);
    }

    private SmokeResult Bots(SceneTree tree)
    {
        if (_frames == 1)
        {
            (tree.CurrentScene as MainMenu)?.PrimaryRow?.EmitSignal(BaseButton.SignalName.Pressed);
            _pressAt = Time.GetTicksMsec();
        }

        OnlineService service = OnlineService.Get(tree);
        // Who hosts is known once this player is in the lobby.
        if (tree.CurrentScene is LobbyRoomScreen { Session: { } lobby } && lobby.Members.Any(m => m.IsLocal))
        {
            Expect(lobby.IsHost, "the bot match is hosted by somebody else");
            Expect(lobby.Setup.Bots == OpenScct.Server.Online.BotFill.Fill, "the bot match has no bots");
            Expect(service.Hosting?.Request is { Listed: false, Upnp: false, LoopbackOnly: true, MasterUrl: null }, "the bot match is open to the network");
            service.Leave();
            return Finish(tree);
        }

        return Time.GetTicksMsec() - _pressAt > 30_000
            ? Finish(tree, "Play against bots opened no lobby: " + (service.LastError ?? tree.CurrentScene?.Name.ToString())) : SmokeResult.Running;
    }

    private static int Lit(Node menu) => menu.FindChildren("*", nameof(Button), true, false).OfType<LightButton>()
        .Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper);

    private static void Press(SceneTree tree, Key key)
    {
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down };
            tree.Root.PushInput(e);
        }
    }

    private void Expect(bool holds, string problem)
    {
        if (!holds) _problems.Add(problem);
    }

    /// <summary>Isolated data for one state. </summary>
    internal static MenuDashboardSnapshot Preview(string state)
    {
        string[] maps = WaitingMaps;
        ServerListResponse Sessions(params ServerEntry[] entries) => new() { Servers = entries };
        MenuDashboardSnapshot online = new()
        {
            Status = new(new MasterStatus { PlayersOnline = 31, Announcement = "Community night. Meet in the hub before a match." }),
            Hubs = new(Sessions(new ServerEntry { Id = "hub", Kind = ServerKind.Hub, Players = 12, MaxPlayers = 50 })),
            Changelog = MenuLayoutSmoke.PreviewSnapshot().Changelog,
            Account = new AccountInfo { Id = 1, Name = "Kestrel", Progress = new ProgressInfo { Level = 12, BestLevel = 12, Xp = PlayerRank.XpToReach(12) + 375 } },
        };
        return state switch
        {
            "waiting" or "rejoin" => online with
            {
                Games = new(Sessions(Session("a", maps[0], 3, 4, 0, 0, 1), Session("b", maps[1], 7, 8, 0, 0, 0, 0, 1, 1, 1) with { Phase = SessionPhase.Match },
                    Session("c", maps[2], 2, 4, 0, 1), Session("d", maps[0], 1, 4, 1))),
            },
            "quiet" => online with { Games = new(Sessions()), Hubs = new(Sessions()), Status = new(new MasterStatus { PlayersOnline = 3 }) },
            "loading" => new() { Status = new(Loading: true), Games = new(Loading: true), Hubs = new(Loading: true), Changelog = new(Loading: true) },
            "long" => online with
            {
                Games = new(Sessions(Session("a", "", 23, 24) with { Name = "A deliberately long session name that has to be cut before the edge of the row" })),
                Status = new(new MasterStatus { PlayersOnline = 12345, Announcement = MenuLayoutSmoke.PreviewSnapshot().Status.Value!.Announcement }),
                Account = online.Account! with { Name = "WWWWWWWWWWWWWWWWWWWWWWWW" },
            },
            _ => new(),
        };
    }

    /// <summary>Three installed maps with pictures, or the fixture map of a checkout without the original content.</summary>
    private static string[] WaitingMaps { get; } = [.. new[] { "AquaE", "ClubD", "SteeE" }.Select(m => MapImages.Default.FindMap(m) is null ? MapCatalog.TestBox : m)];

    private static ServerEntry Session(string id, string map, int players, int max, params byte[] teams) => new()
    {
        Id = id,
        Name = "Session " + id,
        Map = map,
        Mode = (int)EGameMode.GM_Multi,
        Players = players,
        MaxPlayers = max,
        PlayerTeams = teams,
        Kind = ServerKind.Game,
        Phase = SessionPhase.Lobby,
    };

    private static void Resize(SceneTree tree, Vector2I size)
    {
        if (DisplayServer.GetName() != "headless")
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            DisplayServer.WindowSetSize(size);
        }

        tree.Root.Size = size;
    }
}
