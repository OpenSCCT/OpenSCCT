using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Server.Online;
using OpenScctGame.Online;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=create-light</c>: the Create a session page in the "In the light" look (docs/MENUS.md) with its maps, its
/// longest settings and Match Configuration, from 800 x 600 to 4K. It checks what fits, that the arrow keys reach everything, Tab,
/// the choices, what stays after leaving the page and what is refused. Then it creates a real session with a password on
/// this PC. With SVM_PLAY_SHOTS and a window it saves every page.
/// </summary>
public sealed class CreateLightSmoke : SmokeTest
{
    public const string TestName = "create-light";

    private const int SettleFrames = 10, LanPort = 28978;
    private const string Password = "lantern";

    private static readonly Vector2I[] Sizes =
    LightSizes.All;

    private static readonly string[] States = ["maps", "teams", "rules"];

    private readonly List<string> _problems = [];
    private OnlineSettings _settings = null!;
    private (string Master, int Lan, int Port, string Setup, string Password, bool Offline, bool Listed, bool Upnp, string Name, bool Accounts, int Max, bool Picked, string Plan, string Kept) _saved;
    private int _state, _size, _frames, _stage;
    private ulong _since;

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
                _settings = OnlineSettings.Current;
                _saved = (_settings.MasterUrl, _settings.LanPort, _settings.HostPort, _settings.HostSetup, _settings.HostPassword, _settings.HostOffline,
                    _settings.HostListed, _settings.HostUpnp, _settings.HostName, _settings.HostRequireAccounts, _settings.HostMaxPlayers, _settings.HostPlayersChosen,
                    _settings.HostPlan, _settings.HostKeptRules);
                _settings.LanPort = LanPort;
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                // Pictures come two a frame: a saved page waits for those in view.
                if (_frames < (DisplayServer.GetName() == "headless" ? SettleFrames : 24)) return SmokeResult.Running;
                if (tree.CurrentScene is not HostScreen { HostButton: LightButton } page) return Finish(tree, "the light Create a session page did not open");
                CheckPage(tree, page, States[_state], Sizes[_size]);
                MenuPage.Shot(tree.Root, $"create-light-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                return Choices(tree);
            case 3:
                return Leaving(tree);
            default:
                return RealSession(tree);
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
        HostScreen.ForgetDraft();
        (_settings.MasterUrl, _settings.LanPort, _settings.HostPort, _settings.HostSetup, _settings.HostPassword, _settings.HostOffline, _settings.HostListed,
            _settings.HostUpnp, _settings.HostName, _settings.HostRequireAccounts, _settings.HostMaxPlayers, _settings.HostPlayersChosen, _settings.HostPlan, _settings.HostKeptRules) = _saved;
        _settings.Save();
        MenuDashboardService.Get(tree).SetPreview(null);
        if (failure is not null) _problems.Add(failure);
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {Sizes.Length} window sizes, keys, choices, a kept draft and a real session with a password")
            : SmokeResult.Fail(string.Join("; ", _problems.Take(12)));
    }

    private void Defaults()
    {
        HostScreen.ForgetDraft();
        _settings.MasterUrl = "http://127.0.0.1:9";
        _settings.HostSetup = _settings.HostPassword = _settings.HostPlan = _settings.HostKeptRules = string.Empty;
        _settings.HostName = "Lantern room";
        _settings.HostOffline = _settings.HostRequireAccounts = _settings.HostPlayersChosen = false;
        _settings.HostListed = _settings.HostUpnp = true;
        _settings.HostPort = 28979;
    }

    private void Open(SceneTree tree, string state, Vector2I size)
    {
        if (DisplayServer.GetName() != "headless")
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            DisplayServer.WindowSetSize(size);
        }

        tree.Root.Size = size;
        Defaults();
        MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
        HostScreen page = FrontEnd.ShowHost(tree, fromSessions: true);
        if (state == "maps") return;
        page.Model!.Load(page.Model.Setup with { Bots = BotFill.Custom, SpyBots = 3, MercBots = 4, MaxPlayers = 12, Alternate = page.Model.Setup.Alternate with { On = true } });
        Pressed(page, "Access_1");
        if (state != "rules") return;
        page.Model.SelectMode(EGameMode.GM_DiskHunt);
        Pressed(page, "MoreRules");
    }

    private void CheckPage(SceneTree tree, HostScreen page, string state, Vector2I size)
    {
        string where = $"{size.X}x{size.Y} {state}: ";
        Control? focus = tree.Root.GuiGetFocusOwner();
        Expect(Lit(page) == 1, where + $"{Lit(page)} items are lit");
        if (state == "maps") Expect(focus is LightMapTile tile && tile.Map == page.Model!.Setup.Map, where + "the session's map is not the one in use: " + focus?.Name);
        Expect(page.RulesOpen == (state == "rules"), where + "Match Configuration is in the wrong state");
        foreach (string name in new[] { "TabHome", "TabPlay", "Options", "Account", "Mode_0", "Access_0", "Places_0", "MoreRules", "Summary", "Host", "Back" })
            Expect(Shown(page, name), where + "missing " + name);
        Expect(Shown(page, "MapSearch") == (state != "rules") && Shown(page, "MapDefaults") == (state == "rules"), where + "the head has the wrong buttons");
        if (state != "maps") Expect(Shown(page, "SpyBots") && Shown(page, "MercBots") && Shown(page, "Password"), where + "the exact teams or the password are missing");
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Select(p => where + p));
        // A map's name may be cut: its picture and its tooltip say it in full.
        string[] titles = [.. page.ShownTiles.Select(t => "'" + t.Title)];
        _problems.AddRange(LayoutCheck.Problems(page, size.X).Where(p => !titles.Any(t => p.StartsWith(t, StringComparison.Ordinal))).Select(p => where + p));
        var main = (Control)page.FindChild("Main", true, false);
        Expect(main.GetCombinedMinimumSize().X <= main.Size.X + 1f && main.GetCombinedMinimumSize().Y <= main.Size.Y + 1f,
            where + $"the page needs {main.GetCombinedMinimumSize()} and has {main.Size}");
        foreach (string strip in new[] { "TopBar", "Footer" })
        {
            var bar = (Control)page.FindChild(strip, true, false);
            Expect(bar.GetCombinedMinimumSize().X <= bar.Size.X + 1f, where + strip + " does not fit");
        }

        var settings = (ScrollContainer)page.FindChild("SettingsScroll", true, false);
        Expect(settings.Size.Y >= 150f, where + "the settings have no room");
        // The usual choices need no scrolling, except in the smallest windows.
        if (state == "maps" && size.Y >= 720 && size.X >= 1280)
            Expect(settings.GetChild<Control>(0).Size.Y <= settings.Size.Y + 1f, where + $"the settings need {settings.GetChild<Control>(0).Size.Y} and have {settings.Size.Y}");
        if (size.X is 800 or 1600) CheckReach(tree, page, where);
    }

    /// <summary>Everything that takes the focus is reached by the arrow keys from where the page starts.</summary>
    private void CheckReach(SceneTree tree, HostScreen page, string where)
    {
        var seen = new HashSet<Control>();
        var open = new Queue<Control>();
        if (tree.Root.GuiGetFocusOwner() is { } start) open.Enqueue(start);
        while (open.TryDequeue(out Control? at))
        {
            if (!seen.Add(at)) continue;
            foreach (Side side in new[] { Side.Left, Side.Top, Side.Right, Side.Bottom })
                if (at.FindValidFocusNeighbor(side) is { } next && !seen.Contains(next)) open.Enqueue(next);
        }

        string[] missed = [.. page.FindChildren("*", nameof(Control), true, false).OfType<Control>()
            .Where(c => c.FocusMode == Control.FocusModeEnum.All && c.IsVisibleInTree() && c is Button or LineEdit && c.IsVisibleInTree() && !seen.Contains(c)).Select(c => c.Name.ToString())];
        Expect(missed.Length == 0, where + "the arrow keys do not reach " + string.Join(", ", missed.Take(6)));
    }

    private SmokeResult Choices(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "maps", new Vector2I(1600, 900));
        if (_frames < SettleFrames) return SmokeResult.Running;
        var page = (HostScreen)tree.CurrentScene!;
        CreateSessionModel model = page.Model!;

        // Tab walks the groups and comes round.
        var walked = new List<string>();
        for (int i = 0; i < 9; i++)
        {
            Press(tree, Key.Tab);
            walked.Add(tree.Root.GuiGetFocusOwner()?.Name.ToString() ?? "nothing");
        }

        string walk = string.Join(',', walked);
        Expect(walk.StartsWith("Mode_0,Access_0,Places_1,MaxPlayersLess,MoreRules,Host,MapSearch,Group0,", StringComparison.Ordinal) && walk.EndsWith("Map_" + model.Setup.Map, StringComparison.Ordinal),
            "Tab walked " + walk);

        // A map takes its rules with it, and a second press goes on to the large button.
        LightMapTile other = page.ShownTiles.First(t => t.Map != model.Setup.Map);
        other.GrabFocus();
        Expect(model.Setup.Map != other.Map, "moving over a map chose it");
        Press(tree, Key.Enter);
        Expect(model.Setup.Map == other.Map && page.Summary.Contains(other.Title, StringComparison.Ordinal), "Enter did not choose the map: " + page.Summary);
        Press(tree, Key.Enter);
        Expect(page.HostButton!.HasFocus(), "a second Enter did not go on to Create session");

        // The search and the random map.
        int all = page.ShownTiles.Count;
        var search = (LineEdit)page.FindChild("MapSearch", true, false);
        Type(search, other.Map);
        Expect(page.ShownTiles.Count >= 1 && page.ShownTiles.Count < all && page.ShownTiles.Any(t => t.Map == other.Map), $"the search shows {page.ShownTiles.Count} of {all} maps");
        Type(search, "no such map");
        Expect(page.ShownTiles.Count == 0 && Shown(page, "NoMaps"), "an empty search does not say so");
        Type(search, string.Empty);
        Pressed(page, "RandomMap");
        Expect(model.Setup.Map != other.Map, "Random map kept the map");

        // The numbers.
        int places = model.Setup.MaxPlayers, minutes = model.Setup.TimeLimit;
        Pressed(page, places == LobbySetup.MaxMaxPlayers ? "MaxPlayersLess" : "MaxPlayersMore");
        Expect(Math.Abs(model.Setup.MaxPlayers - places) == 1 && page.Summary.Contains($"up to {model.Setup.MaxPlayers} players", StringComparison.Ordinal), "Places did not change: " + page.Summary);
        model.SetNumber(SessionRow.TimeLimit, 1);
        Pressed(page, "TimeLimitLess");
        Expect(page.Summary.Contains("no time limit", StringComparison.Ordinal), "no minutes is not called no time limit: " + page.Summary);
        model.SetNumber(SessionRow.TimeLimit, minutes);

        // The bots.
        Pressed(page, "Places_2");
        Expect(model.Setup is { Bots: BotFill.Custom, SpyBots: 1, MercBots: 1 } && Shown(page, "SpyBots"), "Set teams did not start with a bot on each side");
        Pressed(page, "Places_0");
        Expect(model.Setup.Bots == BotFill.Fill && !Shown(page, "SpyBots"), "Fill with bots did not");

        // Match Configuration: what differs is counted, and the map's rules come back.
        Pressed(page, "MoreRules");
        Pressed(page, "MapDefaults");
        Expect(page.RulesOpen && ((LightValueRow)page.FindChild("MoreRules", true, false)).Value == "Map defaults", "Map defaults did not take the map's rules");
        Pressed(page, "RespawnMore");
        Pressed(page, "Revenge");
        Expect(((LightValueRow)page.FindChild("MoreRules", true, false)).Value == "2 changed", "two changes read " + ((LightValueRow)page.FindChild("MoreRules", true, false)).Value);
        Expect(!Shown(page, "GamesInARow"), "Revenge still shows the rounds");
        Pressed(page, "MapDefaults");
        Expect(((LightValueRow)page.FindChild("MoreRules", true, false)).Value == "Map defaults" && model.Setup.Bots == BotFill.Fill, "Map defaults did not take the rules back alone");
        Press(tree, Key.Escape);
        Expect(!page.RulesOpen && tree.CurrentScene == page, "Escape did not close Match Configuration only");
        Expect(tree.Root.GuiGetFocusOwner()?.Name == "MoreRules", "closing Match Configuration lost the place");

        // A password that is asked for must be there.
        Pressed(page, "Access_1");
        Pressed(page, "Host");
        Expect(tree.CurrentScene == page && Shown(page, "Status") && tree.Root.GuiGetFocusOwner()?.Name == "Password", "a session with an empty password was not refused");
        Type((LineEdit)page.FindChild("Password", true, false), "a b?c");
        Expect(((LineEdit)page.FindChild("Password", true, false)).Text == "abc", "the password kept letters it cannot have");
        Type((LineEdit)page.FindChild("Port", true, false), "80");
        Pressed(page, "Host");
        Expect(tree.CurrentScene == page && page.RulesOpen && tree.Root.GuiGetFocusOwner()?.Name == "Port", "a port out of range was not refused");
        Pressed(page, "Access_2");
        Expect(!Shown(page, "Listed") && !Shown(page, "Upnp"), "an offline session still offers the online settings");
        return Go(3);
    }

    /// <summary>What was set stays after leaving the page, and Back goes where the page was opened from.</summary>
    private SmokeResult Leaving(SceneTree tree)
    {
        if (_frames == 1)
        {
            Open(tree, "maps", new Vector2I(1600, 900));
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames) return SmokeResult.Running;
        if (tree.CurrentScene is HostScreen page)
        {
            page.Model!.SetNumber(SessionRow.MaxPlayers, 6);
            Pressed(page, "Access_1");
            Type((LineEdit)page.FindChild("Password", true, false), Password);
            page.HostButton!.GrabFocus();
            Press(tree, Key.Escape);
            Expect(tree.CurrentScene is ServerBrowserScreen, "Escape did not go back to Play");
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 2) return SmokeResult.Running;
        page = FrontEnd.ShowHost(tree);
        Expect(page.Model!.Setup.MaxPlayers == 6 && ((LineEdit)page.FindChild("Password", true, false)).Text == Password, "what was set is gone");
        Expect(_settings.HostPassword.Length == 0, "leaving the page changed the settings");
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene is MainMenu, "Escape did not go back to Home");
        return Go(4);
    }

    private SmokeResult RealSession(SceneTree tree)
    {
        OnlineService service = OnlineService.Get(tree);
        if (Time.GetTicksMsec() - _since > 40_000)
        {
            string state = "the real session got as far as " + tree.CurrentScene?.Name + " " + service.Client?.State + " " + service.LastError;
            service.Leave();
            return Finish(tree, state);
        }

        if (_frames == 1)
        {
            Defaults();
            // Offline: nothing is asked of a session server or a router.
            _settings.HostOffline = true;
            FrontEnd.ShowHost(tree, fromSessions: true);
            return SmokeResult.Running;
        }

        if (tree.CurrentScene is HostScreen page)
        {
            if (_frames != SettleFrames) return SmokeResult.Running;
            page.Model!.SetNumber(SessionRow.MaxPlayers, 6);
            page.Model.SetNumber(SessionRow.TimeLimit, 7);
            page.Model.SetPlaylist(new HostPlaylist(true, false, page.ShownTiles.Take(2).Select(t => new PlaylistEntry(t.Map, page.Model.Setup.Mode))));
            Type((LineEdit)page.FindChild("Password", true, false), Password);
            page.HostButton!.GrabFocus();
            Press(tree, Key.Enter);
            return SmokeResult.Running;
        }

        if (tree.CurrentScene is not LobbyRoomScreen { Session: { } lobby } || !lobby.Members.Any(m => m.IsLocal) || lobby.Plan is null) return SmokeResult.Running;
        Expect(lobby.IsHost, "the created session is not this player's own");
        Expect(_settings.HostPassword == Password && _settings is { HostOffline: true, HostMaxPlayers: 6 }, "the settings were not kept for next time");
        LobbySetup kept = LobbySetup.FromOptions(_settings.HostSetup);
        Expect(kept.TimeLimit == 7, string.Create(CultureInfo.InvariantCulture, $"the session has {kept.TimeLimit} minutes"));
        Expect(lobby.Plan is { KeepRules: true, Playlist: { On: true, Entries.Count: 2 } } plan && plan.ToText() == _settings.HostPlan, "the playlist did not come into the session");
        service.Leave();
        return Finish(tree);
    }

    private static bool Shown(Node page, string name) => page.FindChild(name, true, false) is Control c && c.IsVisibleInTree();

    private static void Pressed(Node page, string name) => ((Button)page.FindChild(name, true, false)).EmitSignal(BaseButton.SignalName.Pressed);

    private static void Type(LineEdit field, string text)
    {
        field.Text = text;
        field.EmitSignal(LineEdit.SignalName.TextChanged, text);
    }

    private static int Lit(Node page) => page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>()
        .Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper) +
        page.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().Count(f => f.IsVisibleInTree() && f.HasFocus());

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
}
