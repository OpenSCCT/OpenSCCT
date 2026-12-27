using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Project;
using OpenScct.Server;
using OpenScct.Server.Online;
using OpenScctGame.Controls;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// The "In the light" In-Game Menu, loading page, connecting page and Join by address from 800×600 to 4K. Then the join form
/// and a join on this PC that is stopped, and a round: its loading page, the menu over the running game with a key held in
/// play, every page the menu opens, its questions and leaving.
/// </summary>
public sealed class InGameLightSmoke : SmokeTest
{
    public const string TestName = "ingame-light";

    private const int SettleFrames = 10;

    private static readonly Vector2I[] Sizes = LightSizes.All;

    private static readonly Vector2I Usual = new(1600, 900), Ultrawide = new(3440, 1440), Square = new(1280, 1024);

    private static readonly InGameMenuContext Everything = new(true, InGameMenuNet.Lan, MatchBegun: true, Lives: 3, Practice: true);
    private static readonly InGameMenuContext Guest = new(false, InGameMenuNet.Lan, MatchBegun: true, Lives: 3);
    private static readonly InGameMenuContext Offline = new(true, InGameMenuNet.None, MatchBegun: true);

    private static readonly string[] States =
    [
        "menu-full", "menu-offline", "menu-tutorial", "quit-offline", "quit-host", "quit-guest", "lobby", "resign", "leaving",
        "loading-spy", "loading-merc", "joining", "travelling", "round", "unseen", "back", "address", "address-friend", "address-wrong",
    ];

    private readonly List<string> _problems = [];
    private readonly List<InGameMenuAction> _acted = [];
    private UiLook _before;
    private MapCatalog _maps = null!;
    private Control? _world;
    private InGameMenu? _menu;
    private PlayRoot? _root;
    private string _map = string.Empty;
    private int _state, _size, _frames, _stage, _step, _stops;
    private double _stepAt;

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
                UiStyle.Look = UiLook.Light;
                _maps = OnlineService.Get(tree).Catalog.Maps;
                _map = new[] { "SteeE", "AquaE" }.FirstOrDefault(m => _maps.FindMap(m) is not null) ?? _maps.RotationMaps().First();
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                if (_frames < SettleFrames) return SmokeResult.Running;
                CheckPage(tree, States[_state], $"{Sizes[_size].X}x{Sizes[_size].Y} {States[_state]}: ", Sizes[_size]);
                MenuPage.Shot(tree.Root, $"ingame-light-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                // An open page follows the window from ultrawide to nearly square and back and keeps its focus.
                string live = new[] { "menu-full", "round", "address" }[_step];
                if (_frames == 1)
                {
                    Open(tree, live, Ultrawide);
                    if (live == "menu-full") _menu!.HelpButton!.GrabFocus();
                }

                if (_frames == SettleFrames) Resize(tree, Square);
                if (_frames == SettleFrames * 2)
                {
                    CheckPage(tree, live, "made narrow, " + live + ": ", Square);
                    Resize(tree, Ultrawide);
                }

                if (_frames < SettleFrames * 3) return SmokeResult.Running;
                CheckPage(tree, live, "made wide again, " + live + ": ", Ultrawide);
                if (live == "menu-full") Expect(Focus(tree) == "Help", "a new window size moved the focus to " + Focus(tree));
                if (++_step < 3) return Go(2);
                _step = 0;
                return Go(3);
            case 3:
                return UseMenu(tree);
            case 4:
                return UseForm(tree);
            default:
                return Play(context);
        }
    }

    private SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        return SmokeResult.Running;
    }

    private SmokeResult Finish(SceneTree tree)
    {
        Clear();
        UiStyle.Look = _before;
        MenuDashboardService.Get(tree).SetPreview(null);
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {Sizes.Length} window sizes, a live resize, the join form, a stopped join and a round with its menu")
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(14)));
    }

    private void Clear()
    {
        _menu?.Free();
        _menu = null;
        _world?.Free();
        _world = null;
    }

    private void Open(SceneTree tree, string state, Vector2I size)
    {
        Resize(tree, size);
        Clear();
        MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
        if (state.StartsWith("address", StringComparison.Ordinal))
        {
            OnlineSettings.Current.LastAddress = "203.0.113.7:28888";
            FrontEnd.Show(tree, new JoinWithIpScreen { FromSessions = true, PresetAddress = state == "address-friend" ? "game.a-rather-long-host-name.example:28900" : null });
            if (state != "address-wrong") return;
            var page = (JoinWithIpScreen)tree.CurrentScene!;
            page.Address!.Text = string.Empty;
            page.Address.EmitSignal(LineEdit.SignalName.TextChanged, string.Empty);
            Pressed(page, "JoinIp");
        }
        else if (state.StartsWith("loading", StringComparison.Ordinal))
        {
            FrontEnd.Show(tree, new LoadingScreen { Map = state == "loading-merc" ? Bright : _map, Merc = state == "loading-merc", Mode = EGameMode.GM_Multi, Maps = _maps });
        }
        else if (state is "joining" or "travelling" or "round" or "unseen" or "back")
        {
            FrontEnd.Show(tree, new ConnectingScreen { Preview = () => Visit(state), Stopped = () => _stops++ });
        }
        else
        {
            (tree.CurrentScene as Control)?.Hide();
            // The brightest thing a menu can lie over, and a picture for the look.
            _world = state is "menu-offline" or "quit-host" or "leaving"
                ? new ColorRect { Name = "World", Color = Colors.White }
                : new TextureRect { Name = "World", Texture = MapImages.Loading(_maps, _map, merc: false, seed: 0), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered };
            tree.Root.AddChild(_world);
            _world.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            _menu = Menu(state switch
            {
                "menu-offline" or "quit-offline" => Offline,
                "menu-tutorial" => Offline with { Tutorial = true },
                "quit-guest" or "leaving" => Guest,
                _ => Everything,
            });
            tree.Root.AddChild(_menu);
            InGameMenuButton? open = state switch
            {
                "lobby" => InGameMenuButton.ReturnToLobby,
                "resign" => InGameMenuButton.Resign,
                "leaving" => InGameMenuButton.QuitSession,
                _ => state.StartsWith("quit", StringComparison.Ordinal) ? InGameMenuButton.QuitSession : null,
            };
            if (open is { } button) _menu.Model.Click(button);
            if (state == "leaving") _menu.Model.EndSession(2);
            _menu.Sync();
        }
    }

    private InGameMenu Menu(InGameMenuContext context)
    {
        var menu = new InGameMenu
        {
            Now = () => 2,
            HelpContext = new ReportContext
            {
                Map = _map, Mode = "story",
                Session = context.Net == InGameMenuNet.None ? ReportSession.Offline : context.IAmServer ? ReportSession.OnlineHost : ReportSession.OnlineClient,
            },
        };
        menu.Model.Open(context, 0);
        menu.Acted += _acted.Add;
        return menu;
    }

    private LightConnecting Visit(string state) => new()
    {
        State = state switch { "joining" => OnlineClientState.Connecting, "round" => OnlineClientState.Loading, "unseen" => OnlineClientState.Match, _ => OnlineClientState.Travelling },
        Round = state is "travelling" or "round" or "unseen",
        Map = _map,
        Maps = _maps,
        Merc = state == "round",
        Seed = 0,
        Mode = "Story",
        Task = BriefingPages.For(_maps.GetMapSettings(_map), EGameMode.GM_Multi, state != "round").Objective,
        Server = "The lantern room on the third floor",
        Log =
        [
            "Trying direct 203.0.113.7:28888...", "  no answer", "Trying NAT punch via master.example:28900...", "  the NAT punch did not get through",
            "Trying relay relay.a-rather-long-host-name.example:28901...",
        ],
        CanShow = state != "unseen",
    };

    /// <summary>A map whose loading picture is bright where the words are.</summary>
    private string Bright => new[] { "stationorb", "PyroD" }.FirstOrDefault(m => _maps.FindMap(m) is not null) ?? _map;

    private Node Page(SceneTree tree) => _menu is not null ? _menu : tree.CurrentScene!;

    private void CheckPage(SceneTree tree, string state, string where, Vector2I size)
    {
        Node page = Page(tree);
        bool still = state is "leaving" or "loading-spy" or "loading-merc" or "round";
        Expect(Lit(page) == (still ? 0 : 1), where + $"{Lit(page)} items are lit");
        Expect(still || (tree.Root.GuiGetFocusOwner() is { } focus && page.IsAncestorOf(focus)), where + "nothing on the page has the focus");
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Concat(LayoutCheck.Problems(page, size.X)).Concat(Cut(page)).Select(p => where + p));
        _problems.AddRange(page.FindChildren("*", nameof(ScrollContainer), true, false).OfType<ScrollContainer>().Where(s => s.IsVisibleInTree() && s.GetVScrollBar().Visible).Select(s => where + s.Name + " has to scroll"));
        foreach (string column in new[] { "LoadingColumn", "JoinColumn" })
        {
            if (page.FindChild(column, true, false) is Control box)
                Expect(box.GetGlobalRect().Position.Y >= (column == "JoinColumn" ? 50f : 0f) && box.GetCombinedMinimumSize().Y <= box.Size.Y + 1f, where + column + " is too tall");
        }

        _problems.AddRange(page.FindChildren("*", string.Empty, true, false).OfType<Control>().Where(c => c.IsVisibleInTree() && c.FocusMode == Control.FocusModeEnum.All && c is LightButton or LineEdit)
            .Where(c => c.IsVisibleInTree() && c.AccessibilityName.Length == 0 && c is not Button { Text.Length: > 0 }).Select(c => where + $"{c.Name} has no name for a screen reader"));
        if (page.FindChild("JoinIp", true, false) is Control join && page.FindChildren("*", string.Empty, true, false).OfType<LightKeys>().First() is { } keys)
            Expect(join.GetGlobalRect().End.Y <= keys.GetGlobalRect().Position.Y + 1f, where + "Join runs under the keys");
        float unit = Math.Max(1f, Math.Min(size.X / 1600f, size.Y / 900f));
        _problems.AddRange(page.FindChildren("*", string.Empty, true, false).OfType<Control>().Where(c => c is LightRow or LineEdit or Label { AutowrapMode: not TextServer.AutowrapMode.Off })
            .Where(c => c.IsVisibleInTree() && c.GetGlobalRect().Size.X > 610f * unit).Select(c => where + $"{c.Name} is {c.GetGlobalRect().Size.X:0} px wide"));
        string[] rows = [.. page.FindChildren("*", nameof(Button), true, false).OfType<LightRow>().Where(r => r.IsVisibleInTree()).Select(r => r.Name.ToString())];
        string[]? expected = state switch
        {
            "menu-full" => ["Back", "ChangeGear", "SwitchTeam", "StrategicMap", "Options", "Help", "Resign", "ReturnToLobby", "QuitSession"],
            "menu-offline" => ["Back", "ChangeGear", "StrategicMap", "Options", "Help", "QuitSession"],
            "menu-tutorial" => ["Back", "Options", "Help", "QuitSession"],
            "quit-offline" or "quit-host" or "quit-guest" => ["Cancel", "EndSession", "QuitGame"],
            "lobby" => ["Cancel", "ReturnToLobby"],
            "resign" => ["Cancel", "Resign"],
            "leaving" => [],
            _ => null,
        };
        Expect(expected is null || rows.SequenceEqual(expected), where + "shows " + string.Join(", ", rows));
        if (state is "quit-offline" or "quit-host" or "quit-guest" or "lobby" or "resign") Expect(Focus(tree) == "Cancel", where + "opens on " + Focus(tree));
        if (_menu is not null && page.FindChild("Column", true, false) is Panel panel)
            Expect(!panel.GetGlobalRect().HasPoint((Vector2)size / 2f), where + "the middle of the screen, where the pointer appears, is not free");
        if (state is "joining" or "travelling" or "unseen" or "back") Expect(Shown(page, "Leave"), where + "there is no way to stop");
        if (state == "round") Expect(!Shown(page, "Leave"), where + "offers a button while the load holds the page");
        if (state is "round" or "travelling" or "loading-spy") Expect(Words(page).Contains(LightLoading.MapName(_maps, _map)), where + "the map is not named");
        if (state == "address-wrong") Expect(Words(page).Contains("Enter the host's address."), where + "an empty address does not say so");
        if (state == "address-friend") Expect(Focus(tree) == "Password", where + "the password has not the focus");
    }

    /// <summary>The questions: a press that comes too early does nothing, and coming back returns to the line in use.</summary>
    private SmokeResult UseMenu(SceneTree tree)
    {
        if (_frames == 1)
        {
            _acted.Clear();
            Open(tree, "menu-full", Usual);
            _menu!.Model.Click(InGameMenuButton.Resign);
            _menu.Sync();
            Press(tree, Key.Down);
            Press(tree, Key.Enter);
            Expect(_acted.Count == 0 && _menu.Model.Page == InGameMenuPage.ConfirmResign, "a press at once answered a question");
            _stepAt = Time.GetTicksMsec();
            return SmokeResult.Running;
        }

        if (Time.GetTicksMsec() - _stepAt < 600) return SmokeResult.Running;
        _stepAt = Time.GetTicksMsec();
        InGameMenu menu = _menu!;
        switch (_step++)
        {
            case 0:
                Expect(Focus(tree) == "Resign", "Down in a question went to " + Focus(tree));
                Press(tree, Key.Up);
                Press(tree, Key.Enter);
                Expect(menu.Model.Page == InGameMenuPage.Main && _acted.Count == 0, "Keep playing did not go back");
                break;
            case 1:
                Press(tree, Key.Up);
                Expect(Focus(tree) == "QuitSession", "Up from the first line went to " + Focus(tree));
                Press(tree, Key.Tab);
                Expect(Focus(tree) == "Back", "Tab from the last line went to " + Focus(tree));
                LightRow lobby = Row(menu, "ReturnToLobby");
                using (var moved = new InputEventMouseMotion { Relative = Vector2.One, Position = Middle(lobby), GlobalPosition = Middle(lobby) }) tree.Root.PushInput(moved);
                Expect(lobby.HasFocus() && menu.Model.Page == InGameMenuPage.Main && Lit(menu) == 1, "the pointer over a line did more than light it");
                Click(tree, lobby);
                Expect(menu.Model.Page == InGameMenuPage.ConfirmLobby, "a click did not open the lobby question");
                break;
            case 2:
                Press(tree, Key.Enter);
                Expect(menu.Model.Page == InGameMenuPage.Main && Focus(tree) == "ReturnToLobby", "Keep playing came back to " + Focus(tree));
                // The round changes under the question: it goes away.
                menu.Model.Click(InGameMenuButton.Resign);
                menu.Model.UpdateContext(Everything with { Lives = 0 });
                menu.Sync();
                Expect(menu.Model.Page == InGameMenuPage.Main && menu.FindChild("Resign", true, false) is null, "an old resign question stayed");
                menu.Model.UpdateContext(Everything);
                menu.Sync();
                menu.Model.Click(InGameMenuButton.Resign);
                menu.Sync();
                break;
            case 3:
                Pressed(menu, "Resign");
                Expect(_acted.SequenceEqual([InGameMenuAction.Resign]) && !menu.Model.IsOpen, "Resign did " + string.Join(", ", _acted));
                Reopen(Everything, InGameMenuButton.ReturnToLobby);
                break;
            case 4:
                Pressed(_menu!, "ReturnToLobby");
                Expect(_acted.SequenceEqual([InGameMenuAction.ReturnToLobby]), "Return to the lobby did " + string.Join(", ", _acted));
                Reopen(Everything, InGameMenuButton.QuitSession);
                break;
            case 5:
                Pressed(_menu!, "EndSession");
                Expect(_acted.SequenceEqual([InGameMenuAction.EndSessionForAll]), "End the session did " + string.Join(", ", _acted));
                Reopen(Guest, InGameMenuButton.QuitSession);
                break;
            case 6:
                Pressed(_menu!, "QuitGame");
                Expect(_acted.SequenceEqual([InGameMenuAction.QuitGame]), "Quit to desktop did " + string.Join(", ", _acted));
                Reopen(Guest, InGameMenuButton.QuitSession);
                break;
            case 7:
                Pressed(_menu!, "EndSession");
                Expect(_menu!.Model.Page == InGameMenuPage.Leaving && _menu.Model.Tick(5) == InGameMenuAction.LeaveSession, "a guest did not leave");
                Reopen(Everything, null);
                break;
            case 8:
                Pressed(_menu!, "SwitchTeam");
                Expect(_acted.SequenceEqual([InGameMenuAction.SwitchTeam]), "Switch team did " + string.Join(", ", _acted));
                break;
            default:
                _step = 0;
                Clear();
                return Go(4);
        }

        return SmokeResult.Running;

        void Reopen(InGameMenuContext context, InGameMenuButton? open)
        {
            _acted.Clear();
            _menu!.Free();
            _menu = Menu(context);
            tree.Root.AddChild(_menu);
            if (open is { } button) _menu.Model.Click(button);
            _menu.Sync();
        }
    }

    private SmokeResult UseForm(SceneTree tree)
    {
        if (_frames == 1)
        {
            Open(tree, "address", Usual);
            FrontEnd.ShowServerBrowser(tree);
            _stepAt = Time.GetTicksMsec();
            return SmokeResult.Running;
        }

        if (Time.GetTicksMsec() - _stepAt < 500) return SmokeResult.Running;
        _stepAt = Time.GetTicksMsec();
        switch (_step++)
        {
            case 0:
                Pressed(tree.CurrentScene!, "JoinAddress");
                Expect(tree.CurrentScene is JoinWithIpScreen { FromSessions: true }, "the Play page did not open Join by address");
                break;
            case 1:
                var form = (JoinWithIpScreen)tree.CurrentScene!;
                Expect(Focus(tree) == "Address", "the form opens on " + Focus(tree));
                form.Address!.SelectAll();
                Type(tree, "127.0.0.1");
                Expect(form.Address.Text == "127.0.0.1", "typing gave " + form.Address.Text);
                Press(tree, Key.Down);
                Expect(Focus(tree) == "Port", "Down from the address went to " + Focus(tree));
                break;
            case 2:
                form = (JoinWithIpScreen)tree.CurrentScene!;
                form.Port!.SelectAll();
                Type(tree, "0");
                Press(tree, Key.Enter);
                Expect(tree.CurrentScene == form && Words(form).Any(w => w.StartsWith("The port is a number", StringComparison.Ordinal)) && Focus(tree) == "Port", "a wrong port was taken");
                Press(tree, Key.Down);
                Press(tree, Key.Down);
                Expect(Focus(tree) == "JoinIp", "Down did not reach Join but " + Focus(tree));
                Press(tree, Key.Escape);
                Expect(tree.CurrentScene is ServerBrowserScreen, "Escape did not go back to the Play page");
                FrontEnd.ShowJoinWithIp(tree);
                break;
            case 3:
                Press(tree, Key.Escape);
                Expect(tree.CurrentScene is MainMenu, "Escape did not go back to the main menu");
                FrontEnd.ShowJoinWithIp(tree);
                break;
            case 4:
                // A port on this PC that nobody listens on.
                form = (JoinWithIpScreen)tree.CurrentScene!;
                form.Address!.Text = "127.0.0.1:9";
                form.Address.EmitSignal(LineEdit.SignalName.TextChanged, form.Address.Text);
                Expect(Row(form, "JoinIp").Note == "127.0.0.1:9", "Join says " + Row(form, "JoinIp").Note);
                Pressed(form, "JoinIp");
                Expect(OnlineSettings.Current.LastAddress == "127.0.0.1:9", "the address was not kept");
                break;
            case 5:
                Expect(tree.CurrentScene is ConnectingScreen && OnlineService.Get(tree).Client is not null, "the join did not start");
                break;
            case < 11:
                break;
            case 11:
                Expect(tree.CurrentScene is ConnectingScreen && Words(tree.CurrentScene).Any(w => w.StartsWith("Directly at 127.0.0.1", StringComparison.Ordinal)) &&
                    Words(tree.CurrentScene).Any(w => w.EndsWith(" seconds", StringComparison.Ordinal)), "the connecting page says " + string.Join(" / ", Words(tree.CurrentScene!)));
                MenuPage.Shot(tree.Root, "ingame-light-real-join");
                Press(tree, Key.Enter);
                Expect(tree.CurrentScene is MainMenu && OnlineService.Get(tree).Client is null, "Stop connecting did not stop");
                FrontEnd.Show(tree, new ConnectingScreen { Preview = () => Visit("travelling"), Stopped = () => _stops++ });
                break;
            case 12:
                Press(tree, Key.Escape);
                Expect(_stops == 0 && tree.CurrentScene!.FindChild("LeaveSession", true, false) is ConfirmBox, "Escape between maps did not ask");
                Press(tree, Key.Enter);
                Expect(_stops == 0, "Stay left the session");
                break;
            case 13:
                Expect(Focus(tree) == "Leave", "after Stay the focus is on " + Focus(tree));
                Press(tree, Key.Enter);
                Press(tree, Key.Right);
                Press(tree, Key.Enter);
                Expect(_stops == 1, "Leave did not leave the session");
                break;
            default:
                _step = 0;
                return Go(5);
        }

        return SmokeResult.Running;
    }

    /// <summary>A round from its loading page to the main menu, with the player's own key handling.</summary>
    private SmokeResult Play(SmokeContext context)
    {
        SceneTree tree = context.Tree;
        if (_frames == 1)
        {
            Resize(tree, Usual);
            var config = new PlayConfig
            {
                GameRoot = context.App.Options.GameRoot,
                Settings = new PlaySettings { Map = _map, Side = PlaySide.Spy, Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Thread, MapRoots = [.. context.App.Options.MapRoots], Bots = 0 },
            };
            LoadingScreen.Open(tree, _map, merc: false, EGameMode.GM_Multi, _maps, () => _root = PlayRoot.Enter(tree, config));
            _stepAt = context.ElapsedSeconds;
            return SmokeResult.Running;
        }

        if (_root?.LoadError is { } error) return SmokeResult.Fail("the round did not load: " + error);
        double waited = context.ElapsedSeconds - _stepAt;
        if (_step == 14)
        {
            // The round is gone here.
            if (waited < 0.8) return SmokeResult.Running;
            Expect(tree.CurrentScene is MainMenu && !GodotObject.IsInstanceValid(_root), "leaving the match did not end on the main menu");
            return Finish(tree);
        }

        if (_step == 0)
        {
            if (_root is not { IsLoaded: true, Session.LocalPawn: not null, Menu: not null, Controls: not null } || waited < 6)
                return waited > 150 ? SmokeResult.Fail("no player after 150 s") : SmokeResult.Running;
        }
        else if (waited < 0.8) return SmokeResult.Running;

        _stepAt = context.ElapsedSeconds;
        PlayRoot root = _root!;
        PlayMenu play = root.Menu!;
        InGameMenu menu = play.Menu!;
        switch (_step++)
        {
            case 0:
                root.Controls!.Enabled = true;
                // An arrow key is held to walk while the menu opens, and Enter comes at once.
                Send(tree, Key.Down, pressed: true);
                Press(tree, Key.Escape);
                Expect(play.IsOpen && Focus(tree) == "Back" && Lit(menu) == 1, "Escape did not open the menu but left " + Focus(tree));
                Send(tree, Key.Down, pressed: true, echo: true);
                Send(tree, Key.Enter, pressed: true);
                Send(tree, Key.Escape, pressed: true);
                Expect(play.IsOpen && Focus(tree) == "Back", "keys in the first half second reached the menu");
                break;
            case 1:
                Send(tree, Key.Down, pressed: true, echo: true);
                Send(tree, Key.Enter, pressed: true, echo: true);
                Expect(play.IsOpen && Focus(tree) == "Back", "a key held from play moved to " + Focus(tree));
                foreach (Key key in new[] { Key.Down, Key.Enter, Key.Escape }) Send(tree, key, pressed: false);
                MenuPage.Shot(tree.Root, "ingame-light-real-menu");
                Press(tree, Key.Down);
                Expect(Focus(tree) == "ChangeGear", "Down went to " + Focus(tree));
                Press(tree, Key.Enter);
                Expect(menu.Model.Page == InGameMenuPage.Gear && menu.FindChild("GearMenu", true, false) is not null, "Change gear did not open");
                break;
            case 2:
                Press(tree, Key.Escape);
                Expect(menu.Model.Page == InGameMenuPage.Main && Focus(tree) == "ChangeGear", "the gear page came back to " + Focus(tree));
                break;
            case 3:
                Row(menu, "StrategicMap").GrabFocus();
                Press(tree, Key.Enter);
                Expect(menu.FindChild("StrategicMap", true, false) is StrategicMapScreen, "the strategic map did not open");
                break;
            case 4:
                Press(tree, Key.Escape);
                Expect(menu.Model.Page == InGameMenuPage.Main && Focus(tree) == "StrategicMap", "the strategic map came back to " + Focus(tree));
                break;
            case 5:
                Row(menu, "Options").GrabFocus();
                Press(tree, Key.Enter);
                Expect(menu.Options is { } options && options.IsVisibleInTree(), "Options did not open");
                break;
            case 6:
                Expect(tree.Root.GuiGetFocusOwner() is { } inside && menu.Options!.IsAncestorOf(inside), "Options has not the focus but " + Focus(tree));
                MenuPage.Shot(tree.Root, "ingame-light-real-options");
                Press(tree, Key.Escape);
                Expect(menu.Model.Page == InGameMenuPage.Main && Focus(tree) == "Options", "Options came back to " + Focus(tree));
                break;
            case 7:
                Row(menu, "Help").GrabFocus();
                Press(tree, Key.Enter);
                Expect(menu.GetNodeOrNull("HelpFeedback") is HelpFeedbackScreen, "Help did not open");
                break;
            case 8:
                MenuPage.Shot(tree.Root, "ingame-light-real-help");
                Press(tree, Key.Escape);
                break;
            case 9:
                Expect(menu.Model.Page == InGameMenuPage.Main && Focus(tree) == "Help", "Help came back to " + Focus(tree));
                Press(tree, Key.Escape);
                Expect(!play.IsOpen && root.Controls!.Enabled && !menu.IsVisibleInTree(), "Escape did not give the game back");
                Press(tree, Key.Escape);
                break;
            case 10:
                Expect(Focus(tree) == "Back", "the menu opened again on " + Focus(tree));
                Row(menu, "QuitSession").GrabFocus();
                Press(tree, Key.Enter);
                Expect(menu.Model.Page == InGameMenuPage.ConfirmQuit && Focus(tree) == "Cancel", "leaving did not ask");
                break;
            case 11:
                MenuPage.Shot(tree.Root, "ingame-light-real-quit");
                Press(tree, Key.Escape);
                Expect(menu.Model.Page == InGameMenuPage.Main && Focus(tree) == "QuitSession", "Escape in the question came back to " + Focus(tree));
                Press(tree, Key.Enter);
                break;
            case 12:
                Expect(menu.Model.Page == InGameMenuPage.ConfirmQuit || menu.Model.Page == InGameMenuPage.Main, "an unexpected page " + menu.Model.Page);
                if (menu.Model.Page == InGameMenuPage.Main) Press(tree, Key.Enter);
                break;
            case 13:
                Press(tree, Key.Down);
                Expect(Focus(tree) == "EndSession", "Down went to " + Focus(tree));
                Press(tree, Key.Enter);
                break;
        }

        return SmokeResult.Running;
    }

    private static LightRow Row(Node page, string name) => (LightRow)page.FindChild(name, true, false);

    private static Vector2 Middle(Control of) => of.GetGlobalTransformWithCanvas() * (of.Size / 2f);

    private static void Click(SceneTree tree, Control on)
    {
        Vector2 at = Middle(on);
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at };
            tree.Root.PushInput(e);
        }
    }

    private static void Send(SceneTree tree, Key key, bool pressed, bool echo = false)
    {
        using var e = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed, Echo = echo };
        tree.Root.PushInput(e);
    }

    private static void Press(SceneTree tree, Key key)
    {
        Send(tree, key, pressed: true);
        Send(tree, key, pressed: false);
    }

    private static void Type(SceneTree tree, string text)
    {
        foreach (char c in text)
        {
            using var e = new InputEventKey { Unicode = c, Keycode = (Key)c, Pressed = true };
            tree.Root.PushInput(e);
        }
    }

    private static IEnumerable<string> Cut(Node page)
    {
        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree() && l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming))
        {
            float needs = label.GetThemeFont("font").GetStringSize(label.Text, HorizontalAlignment.Left, -1f, label.GetThemeFontSize("font_size")).X;
            if (needs > label.Size.X + 1f) yield return $"'{label.Text}' is cut";
        }

        foreach (LightButton button in page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>().Where(b => b.IsVisibleInTree() && b.Text.Length > 0))
        {
            float needs = button.GetThemeFont("font").GetStringSize(button.Text, HorizontalAlignment.Left, -1f, button.GetThemeFontSize("font_size")).X;
            if (needs > button.Size.X + 1f) yield return $"'{button.Text}' is cut";
        }
    }

    private static string[] Words(Node page) => [.. page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text)];

    private static string Focus(SceneTree tree) => tree.Root.GuiGetFocusOwner()?.Name.ToString() ?? "nothing";

    private static void Pressed(Node page, string name) =>
        page.FindChildren(name, nameof(Button), true, false).OfType<Button>().First(b => b.IsVisibleInTree()).EmitSignal(BaseButton.SignalName.Pressed);

    private static bool Shown(Node page, string name) => page.FindChildren(name, string.Empty, true, false).OfType<Control>().Any(c => c.IsVisibleInTree());

    private static int Lit(Node page) =>
        page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>().Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper) +
        page.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().Count(f => f.IsVisibleInTree() && f.HasFocus());

    private static void Resize(SceneTree tree, Vector2I size)
    {
        if (DisplayServer.GetName() != "headless")
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            DisplayServer.WindowSetSize(size);
        }

        tree.Root.Size = size;
    }

    private void Expect(bool holds, string problem)
    {
        if (!holds) _problems.Add(problem);
    }
}
