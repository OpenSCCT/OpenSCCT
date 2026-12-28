using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Net.Discovery;
using OpenScct.Project;
using OpenScctGame.Hub;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.Play;
using OpenScctGame.Play.Session;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// The "In the light" Account page, What's new, the announcement and Help and feedback from 800×600 to 4K and 5120×1440 in
/// each of their states. Then the keys, the mouse, the titles, the name, the question before a prestige, the releases, the
/// links and help in a running match. It uses made-up accounts and never asks a server for anything.
/// </summary>
public sealed class AccountLightSmoke : SmokeTest
{
    public const string TestName = "account-light";

    private const int SettleFrames = 10;

    /// <summary>A page that is only looked at needs fewer frames. There are over 400 of them.</summary>
    private const int LookFrames = 4;

    private static readonly Vector2I[] RoundSizes = [new(800, 600), new(1280, 720), new(1920, 1080), new(3440, 1440)];

    /// <summary>The last one is the smallest page there is when the text is half as large again (Options, Accessibility).</summary>
    private static readonly Vector2I[] Sizes = [.. LightSizes.All, new(1152, 648)];

    private static readonly Vector2I Ultrawide = new(3440, 1440), Tall = new(1280, 1024), Usual = new(1600, 900);

    private static readonly string[] States =
    [
        "no-master", "signed-out", "refused", "notice", "waiting", "pick-name", "change-name", "loading", "failed", "legacy", "signed-in", "conflict", "prestige",
        "prestige-confirm", "master", "new", "news", "news-old", "news-loading", "news-none", "announcement", "announcement-none", "help", "help-match", "help-failed",
        "hub", "hub-none",
    ];

    private readonly List<string> _problems = [];
    private readonly List<string> _links = [];
    private string? _title;
    private string _copied = string.Empty;
    private bool _browser, _wide;
    private ulong _openedAt;
    private PlayRoot? _play;
    private long _tick;
    private int _round;
    private int _state, _size, _frames, _stage;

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
                _title = SettingsStore.Current.Title;
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                if (_frames < LookFrames) return SmokeResult.Running;
                CheckPage(tree, States[_state], $"{Sizes[_size].X}x{Sizes[_size].Y} {States[_state]}: ", Sizes[_size]);
                MenuPage.Shot(tree.Root, $"account-light-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                // An open page follows the window from ultrawide to 5:4 and back.
                string[] live = ["signed-in", "signed-out", "news", "help", "hub"];
                if (_frames == 1) Open(tree, live[_state], Ultrawide);
                if (_frames == SettleFrames) Resize(tree, Tall);
                if (_frames == SettleFrames * 2)
                {
                    CheckPage(tree, live[_state], live[_state] + " made smaller: ", Tall);
                    Resize(tree, Ultrawide);
                }

                if (_frames < SettleFrames * 3) return SmokeResult.Running;
                CheckPage(tree, live[_state], live[_state] + " made larger: ", Ultrawide);
                return ++_state < live.Length ? Go(2) : Go(3);
            case 3:
                return UseAccount(tree);
            case 4:
                return UseNews(tree);
            case 5:
                return UseHelp(tree);
            case 6:
                return UseHub(tree);
            default:
                return UseRound(context);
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
        MenuDashboardService.Get(tree).SetPreview(null);
        Expect(SettingsStore.Current.Title == _title, "a preview changed the saved title");
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {Sizes.Length} window sizes, resizing, titles, a name change, the prestige question, releases, links, keys, mouse and help in a match")
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(20)));
    }

    // ---- the states -------------------------------------------------------------------------------------------------

    private void Open(SceneTree tree, string state, Vector2I size)
    {
        Resize(tree, size);
        MenuDashboardSnapshot data = MenuLightSmoke.Preview("waiting");
        MenuDashboardSnapshot longer = FixtureDashboard.PreviewSnapshot();
        MenuDashboardService.Get(tree).SetPreview(state switch
        {
            "news" => data with { Changelog = new(longer.Changelog.Value! with { Unavailable = false }) },
            "news-old" => data with { Changelog = longer.Changelog },
            "news-loading" => data with { Changelog = new(Loading: true) },
            "news-none" => data with { Changelog = new(Unavailable: true) },
            "announcement" => data with { Status = longer.Status with { Unavailable = true } },
            "announcement-none" => data with { Status = new(new MasterStatus { PlayersOnline = 3 }) },
            "signed-out" or "refused" or "notice" or "waiting" or "no-master" => data with { Account = null },
            _ => data,
        });
        if (state.StartsWith("news", StringComparison.Ordinal))
            FrontEnd.Show(tree, new DashboardDetailsScreen { PreviewLink = _links.Add });
        else if (state.StartsWith("announcement", StringComparison.Ordinal))
            FrontEnd.Show(tree, new DashboardDetailsScreen { IsAnnouncement = true });
        else if (state.StartsWith("help", StringComparison.Ordinal))
        {
            MainMenu menu = FrontEnd.ShowMainMenu(tree);
            _browser = state != "help-failed";
            HelpFeedbackScreen help = HelpFeedbackScreen.Open(menu, menu.HelpButton, new ReportContext
            {
                Source = ReportSource.Game, Version = "0.9.0", Platform = "Test OS / x64", Session = ReportSession.OnlineHost, Map = "Aquarius", Mode = "Story", Side = "Spy",
            }, new ProjectLinkActions(url =>
            {
                _links.Add(url);
                return _browser;
            }, text => _copied = text), matchContinues: state == "help-match")!;
            if (state == "help-failed") Press(help, "SuggestFeature");
        }
        else if (state.StartsWith("hub", StringComparison.Ordinal)) FrontEnd.Show(tree, Hub(state == "hub-none" ? 0 : 9));
        else FrontEnd.Show(tree, Account(state));
    }

    /// <summary>The hub's page with made-up hubs. The first is official and full, the last is far down the list.</summary>
    internal static HubScreen Hub(int count) => new()
    {
        Preview = [.. Enumerable.Range(0, count).Select(i => new ServerEntry
        {
            Id = "hub" + i, Name = i == 0 ? "OpenSCCT hub Frankfurt" : "Hub number " + i, Region = i % 2 == 0 ? "eu" : string.Empty,
            Address = string.Empty, Players = i == 0 ? 32 : i, MaxPlayers = 32, Trusted = i == 0, Dedicated = i == 1,
        })],
    };

    internal static AccountScreen Account(string state)
    {
        AccountScreen page = FixtureAccount.Page(state is "notice" or "refused" ? "signed-out" : state is "failed" ? "loading" : state is "conflict" ? "signed-in" : state);
        AccountScreen.PreviewState preview = page.Preview!;
        page.Free();
        return new AccountScreen
        {
            Preview = state == "failed" ? preview with { Status = "The master server could not be reached." } : state == "signed-out" ? preview with { Status = null } : preview,
            Notice = state == "notice" ? "Sign in to join this server. It only lets players with an account in." : null,
            PreviewAppearance = state == "conflict" ? ("Your account has another look saved. Choose which one to keep.", true) : null,
        };
    }

    private void CheckPage(SceneTree tree, string state, string where, Vector2I size)
    {
        Node page = Page(tree);
        bool asks = state == "prestige-confirm";
        Expect(Lit(page) == 1, where + $"{Lit(page)} items are lit");
        Expect(tree.Root.GuiGetFocusOwner() is { } focus && page.IsAncestorOf(focus), where + "nothing on the page has the focus");
        Expect(Shown(page, "Back") && Shown(page, "TopBar") != state.StartsWith("help", StringComparison.Ordinal), where + "Back or the bar is missing");
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Concat(LayoutCheck.Problems(page, size.X)).Select(p => where + p));
        var main = (Control)page.FindChild("PageMain", true, false);
        // A container grows past its anchors, so what counts is where it ends.
        float foot = Find<Control>(page, "Keys").GetGlobalRect().Position.Y;
        Expect(main.GetGlobalRect().End.Y <= foot + 1f, where + $"the page ends at {main.GetGlobalRect().End.Y:0}, under the keys at {foot:0}");
        _problems.AddRange(Cut(page).Concat(LongLines(page)).Select(p => where + p));
        foreach (Control nameless in page.FindChildren("*", nameof(Control), true, false).OfType<Control>().Where(c => c.IsVisibleInTree() && c.FocusMode == Control.FocusModeEnum.All
            && c is not ScrollContainer && c.AccessibilityName.Length == 0 && string.IsNullOrEmpty((c as Button)?.Text))) _problems.Add(where + nameless.Name + " has no name for screen readers");
        float middle = (main.GetGlobalRect().Position.X + main.GetGlobalRect().End.X) / 2f;
        Expect(Math.Abs(middle - (size.X / 2f)) < 2f, where + $"the page stands at {middle:0}, not in the middle");
        string words = string.Join("\n", Words(page));
        foreach (string mark in new[] { "·", "→", "—", ", and ", ", but ", ", so ", ", or ", ", then " })
            if (!state.StartsWith("news", StringComparison.Ordinal) && !state.StartsWith("announcement", StringComparison.Ordinal)) Expect(!words.Contains(mark, StringComparison.Ordinal), where + $"the words have '{mark}'");
        string[] needs = state switch
        {
            "no-master" => ["FindSession", "OfflineHelp"],
            "signed-out" => ["SignIn", "GuestHelp", "Identity", "Progress", "Settings"],
            "refused" => ["SignIn", "Status", "Identity"],
            "notice" => ["SignIn", "Notice", "Status"],
            "waiting" => ["Code", "Url", "CopyAddress", "CancelSignIn"],
            "pick-name" => ["Name", "Claim", "SignOut"],
            "change-name" => ["Name", "Claim", "CancelName"],
            "loading" => ["LoadingRank", "ChangeName", "SignOut", "FullStats"],
            "failed" => ["LoadingRank", "TryAgain", "SignOut"],
            "legacy" => ["LegacyRank", "Stats", "FullStats"],
            "signed-in" or "new" => ["XpBar", "EmblemRow", "Stats", "FullStats", "MatchHistory", "AchievementsPage", "TitleList", "ChangeName", "SignOut", "SettingsHelp"],
            "conflict" => ["AppearanceStatus", "ReloadAppearance", "ReapplyAppearance"],
            "prestige" => ["Prestige", "PrestigeHelp"],
            "prestige-confirm" => ["PrestigeConfirmation"],
            "master" => ["MasterRank"],
            "news" or "news-old" => ["Releases", "ReleaseNotes", "ReleaseLink", "AllReleases"],
            "news-loading" or "news-none" => ["ReleaseTitle", "AllReleases"],
            "announcement" => ["AnnouncementText", "FeedStatus"],
            "announcement-none" => ["AnnouncementText"],
            "hub" => ["HubList", "Hub_hub0", "RefreshHubs", "PlayerName", "Side", "Address", "JoinHub", "Listed", "HostHub", "HelpFeedbackButton"],
            "hub-none" => ["NoHubs", "RefreshHubs", "JoinHub", "HostHub"],
            _ => ["SuggestFeature", "ExistingIssues", "Documentation", "Contribute", "Development", "PullRequests", "NewPullRequest", "SessionDetails", "CopyDetails"],
        };
        foreach (string name in needs) Expect(Shown(page, name), where + "missing " + name);
        if (page is AccountScreen { Preview: { Status: { } status } }) Expect(words.Contains(status, StringComparison.Ordinal), where + "the message is lost");
        Expect(asks || !Shown(page, "PrestigeConfirmation"), where + "a question opened by itself");
        Expect(Shown(page, "MatchContinues") == (state == "help-match"), where + "the running match is named at the wrong time");
        Expect(state != "help-failed" || Shown(page, "TargetUrl") && Find<LineEdit>(page, "TargetUrl").Text == _links[^1], where + "a link that did not open cannot be copied");
        if (page.FindChild("TitleScroll", true, false) is Control titles) Expect(titles.Size.Y >= 90f, where + $"the titles have {titles.Size.Y:0} high");
        if (page.FindChild("NotesScroll", true, false) is Control { Visible: true } notes && notes.IsVisibleInTree()) Expect(notes.Size.Y >= 150f, where + $"the notes have {notes.Size.Y:0} high");
        if (page.FindChild("LinksScroll", true, false) is ScrollContainer links) Expect(!links.GetVScrollBar().Visible, where + "the links scroll");
    }

    // ---- using them -------------------------------------------------------------------------------------------------

    private SmokeResult UseAccount(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "actions", Usual);
        if (_frames < SettleFrames) return SmokeResult.Running;
        if (tree.CurrentScene is not AccountScreen page) return Fail(tree, "the Account page left by itself");
        if (_frames == SettleFrames)
        {
            Expect(Focus(tree) == "Title_none", "the page opened on " + Focus(tree));
            Tabs(tree, ["Back", "TabHome", "ChangeName", "FullStats", "Title_none"]);
            Press(tree, Key.Down);
            string lit = Focus(tree);
            Expect(lit.StartsWith("Title_", StringComparison.Ordinal) && lit != "Title_none", "Down in the titles went to " + lit);
            Expect(Find<Label>(page, "TitleNote").Text == Find<Control>(page, lit).TooltipText, "a lit title does not say how it was earned");

            // Crossing a title wears nothing. Enter does.
            Button recruit = Find<Button>(page, "Title_level_10");
            Move(tree, recruit);
            Expect(recruit.HasFocus() && ((LightTitleRow)recruit).Value.Length == 0, "a pointer over a title put it on");
            Press(tree, Key.Enter);
            Expect(((LightTitleRow)recruit).Value == "In use" && recruit.HasFocus() && Said(page).Contains("Recruit", StringComparison.Ordinal), "Enter did not put the title on");
            LightTitleRow locked = page.FindChildren("Title_*", nameof(Button), true, false).OfType<LightTitleRow>().First(r => !r.Unlocked);
            locked.EmitSignal(BaseButton.SignalName.Pressed);
            Expect(locked.Value == "Locked" && ((LightTitleRow)recruit).Value == "In use" && Said(page).Contains("locked", StringComparison.Ordinal), "a locked title was put on");
            Press(page, "Title_none");

            Press(page, "ChangeName");
            Expect(Focus(tree) == "Name" && Find<LineEdit>(page, "Name").Text == page.Preview!.Account!.Name, "Change name lost the name");
            Press(page, "CancelName");
            Expect(Focus(tree) == "ChangeName", "Cancel went to " + Focus(tree));
            Press(page, "ChangeName");
            return SmokeResult.Running;
        }

        if (_frames == SettleFrames * 2)
        {
            // The first Escape can end the typing. The next goes back one step only.
            Press(tree, Key.Escape);
            if (tree.CurrentScene == page && Shown(page, "Name")) Press(tree, Key.Escape);
            Expect(tree.CurrentScene == page && Shown(page, "ChangeName"), "Escape did not go back from the name to the account");
            if (tree.CurrentScene != page) return Fail(tree, "Escape left the page");

            Press(page, "Prestige");
            Expect(Question(page) is not null && page.PreviewPrestiges == 0, "a prestige did not ask first");
            Press(tree, Key.Enter);
            Expect(Question(page) is null && page.PreviewPrestiges == 0, "the question starts on yes");
            return SmokeResult.Running;
        }

        // An answered question is gone in the next frame. Only then can it be asked again.
        if (_frames == (SettleFrames * 2) + 2)
        {
            Press(page, "Prestige");
            Expect(Question(page) is not null, "the question did not open again");
            Press(tree, Key.Escape);
            Expect(Question(page) is null && page.PreviewPrestiges == 0 && tree.CurrentScene == page, "Escape did not answer no");
            return SmokeResult.Running;
        }

        if (_frames == (SettleFrames * 2) + 4)
        {
            Press(page, "Prestige");
            Press(Question(page)!, "Yes");
            Expect(page.PreviewPrestiges == 1, "yes did not enter the prestige");
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 3) return SmokeResult.Running;
        Expect(tree.Root.GuiGetFocusOwner() is { } after && page.IsAncestorOf(after), "the focus was lost after the question");
        Find<Control>(page, "FullStats").GrabFocus();
        Press(tree, Key.E);
        Expect(tree.CurrentScene == page, "E went past the last page");
        Press(tree, Key.Q);
        Expect(tree.CurrentScene is StatsScreen, "Q did not go to Career");

        FrontEnd.Show(tree, Account("signed-in"));
        Press(tree.CurrentScene!, "ChangeName");
        Expect(Said(tree.CurrentScene!).StartsWith("You can change your name again on", StringComparison.Ordinal) && !Shown(tree.CurrentScene!, "Claim"), "a name that has to wait can be changed");
        Press(tree.CurrentScene!, "Account");
        Expect(tree.CurrentScene is AccountScreen, "the account in the bar left the page");
        Press(tree.CurrentScene!, "MatchHistory");
        Expect(tree.CurrentScene is DemosScreen, "Match history did not open");
        FrontEnd.Show(tree, Account("signed-in"));
        Press(tree.CurrentScene!, "AchievementsPage");
        Expect(tree.CurrentScene is AchievementsScreen, "Achievements did not open");
        FrontEnd.Show(tree, Account("waiting"));
        Expect(Focus(tree) == "CopyAddress", "the sign-in waits on " + Focus(tree));
        Press(tree.CurrentScene!, "CancelSignIn");
        Expect(Focus(tree) == "SignIn" && Said(tree.CurrentScene!) == "Sign-in cancelled.", "Cancel sign-in did not go back");
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene is MainMenu, "Escape did not go to the main menu");
        FrontEnd.Show(tree, Account("no-master"));
        Press(tree, Key.Enter);
        Expect(tree.CurrentScene is ServerBrowserScreen, "Find a session did not open");
        return Go(4);
    }

    private SmokeResult UseNews(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "news", Sizes[0]);
        if (_frames < SettleFrames) return SmokeResult.Running;
        if (tree.CurrentScene is not DashboardDetailsScreen page) return Fail(tree, "What's new left by itself");
        var scroll = Find<ScrollContainer>(page, "NotesScroll");
        if (_frames == SettleFrames)
        {
            Expect(Focus(tree) == "Release0" && Chosen(page) == "v0.9.6", "What's new opened on " + Focus(tree));
            Press(tree, Key.Down);
            Expect(Focus(tree) == "Release1" && Chosen(page) == "v0.9.5", "Down did not show the next release");
            Move(tree, Find<Control>(page, "Release3"));
            Expect(Focus(tree) == "Release3" && Chosen(page) == "v0.9.5", "a pointer over a release changed the notes");
            Press(tree, Key.Enter);
            Expect(Chosen(page) == "v0.9.3", "Enter did not show the release");
            _links.Clear();
            Press(page, "ReleaseLink");
            Press(page, "AllReleases");
            Expect(_links.SequenceEqual(["https://github.com/OpenSCCT/OpenSCCT/releases/tag/v0.9.3", "https://github.com/OpenSCCT/OpenSCCT/releases"]), "the links went to " + string.Join(", ", _links));
            Tabs(tree, ["ReleaseLink", "AllReleases", "Back", "TabHome", "Release3"]);
            Press(tree, Key.Pagedown);
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 2) return SmokeResult.Running;
        Expect(!scroll.GetVScrollBar().Visible || scroll.ScrollVertical > 0, "Page Down did not scroll the notes");
        // New data keeps the release that is being read.
        MenuDashboardSnapshot old = FixtureDashboard.PreviewSnapshot();
        MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting") with { Changelog = old.Changelog });
        Expect(Chosen(page) == "v0.9.3" && Shown(page, "FeedStatus"), "new data changed the release");
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene is MainMenu && Focus(tree) == "WhatsNew", "What's new went back to " + Focus(tree));
        DashboardDetailsScreen.ShowAnnouncement(tree);
        Press(tree, Key.Enter);
        Expect(tree.CurrentScene is MainMenu, "Back did not leave the announcement");
        return Go(5);
    }

    private SmokeResult UseHub(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "hub", Sizes[0]);
        if (_frames < SettleFrames) return SmokeResult.Running;
        if (tree.CurrentScene is not HubScreen page) return Fail(tree, "the hub's page left by itself");
        bool listed = OnlineSettings.Current.HubListed;
        if (_frames == SettleFrames)
        {
            Expect(Focus(tree) == "Hub_hub0", "the hub's page opened on " + Focus(tree));
            Tabs(tree, ["Side_0", "JoinHub", "HostHub", "Back", "TabHome", "Hub_hub0"]);
            Press(tree, Key.Enter);
            Expect(Find<Label>(page, "HeadNote").Text == "You cannot join OpenSCCT hub Frankfurt: it is full.", "a full hub says " + Find<Label>(page, "HeadNote").Text);
            Press(tree, Key.Up);
            Find<Control>(page, "Hub_hub8").GrabFocus();
            Press(page, "Side_1");
            Press(page, "Listed");
            Expect(OnlineSettings.Current.HubListed != listed, "the hub list switch did nothing");
            Press(page, "Listed");
            Expect(OnlineSettings.Current.HubListed == listed, "the hub list switch did not go back");
            Find<Control>(page, "Address").GrabFocus();
            Press(tree, Key.Down);
            Expect(Focus(tree) == "JoinHub", "Down from the address went to " + Focus(tree));
            Press(tree, Key.Up);
            Expect(Focus(tree) == "Address", "Up to the address went to " + Focus(tree));
            Find<LineEdit>(page, "Address").Text = "not an address:99999999";
            Press(page, "JoinHub");
            Expect(Find<Label>(page, "HeadNote").Text.Length > 0 && tree.CurrentScene == page, "a wrong address was not refused with words");
            Find<Control>(page, "Hub_hub8").GrabFocus();
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 2) return SmokeResult.Running;
        Expect(Find<Control>(page, "HubScroll").GetGlobalRect().Grow(1f).Encloses(Find<Control>(page, "Hub_hub8").GetGlobalRect()), "the last hub did not scroll into view");
        Find<Control>(page, "Address").GrabFocus();
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene is MainMenu, "Escape did not leave the hub's page");
        return Go(7);
    }

    private SmokeResult UseHelp(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "help", Usual);
        if (_frames < SettleFrames) return SmokeResult.Running;
        var menu = (MainMenu)tree.CurrentScene!;
        if (_frames > SettleFrames)
        {
            if (_frames < SettleFrames * 2) return SmokeResult.Running;
            Expect(menu.GetNodeOrNull("HelpFeedback") is null && tree.Root.GuiGetFocusOwner() == menu.HelpButton, "help gave the focus to " + Focus(tree));
            Expect(menu.OptionsButton!.FocusMode != Control.FocusModeEnum.None, "the menu behind help stays out of reach");
            return Go(6);
        }

        Node help = Page(tree);
        Expect(help is HelpFeedbackScreen, "help did not open over the menu");
        Tabs(tree, ["Documentation", "SessionDetails", "CopyDetails", "Back", "SuggestFeature"]);
        // The arrow keys reach everything they should and never the page behind.
        for (int i = 0; i < 12; i++)
        {
            Press(tree, i % 5 == 4 ? Key.Right : Key.Down);
            Expect(help.IsAncestorOf(tree.Root.GuiGetFocusOwner()!) && Focus(tree) != "SessionDetails", "the arrow keys went to " + Focus(tree));
        }

        _links.Clear();
        foreach ((string name, ProjectDestination to) in new[]
                 {
                     ("SuggestFeature", ProjectDestination.FeatureRequest), ("ExistingIssues", ProjectDestination.Issues), ("Documentation", ProjectDestination.Documentation),
                     ("Contribute", ProjectDestination.Contributing), ("Development", ProjectDestination.Development), ("PullRequests", ProjectDestination.PullRequests),
                     ("NewPullRequest", ProjectDestination.NewPullRequest),
                 })
        {
            Press(help, name);
            Expect(_links[^1] == ProjectLinks.Url(to, ((HelpFeedbackScreen)help).Context), name + " went to another page");
        }

        Press(help, "CopyDetails");
        Expect(_copied == Find<TextEdit>(help, "SessionDetails").Text && Find<Label>(help, "ActionStatus").Text == "Details copied.", "the details were not copied");
        Expect(!LightTopBar.Step(1), "E works behind help");
        Press(tree, Key.Escape);
        return SmokeResult.Running;
    }

    /// <summary>Help from the pause menu of a running match on the fixture map, with a picture of the game.</summary>
    private SmokeResult UseRound(SmokeContext context)
    {
        SceneTree tree = context.Tree;
        if (_play is null)
        {
            Resize(tree, RoundSizes[_round]);
            // Without this a round is drawn at 16:9 at most and stretched over the window, and the page over it as well.
            _wide = SettingsStore.Current.Ultrawide;
            SettingsStore.Current.Ultrawide = true;
            bool window = DisplayServer.GetName() != "headless";
            _play = PlayRoot.Enter(tree, new PlayConfig
            {
                Settings = new PlaySettings { Map = "TestBox", Bots = 0, Rules = PlayRules.PlayLevel, HostMode = PlayHostMode.Inline, MapRoots = [.. context.App.Options.MapRoots] },
                Render = window, Hud = window, Audio = false, TicksPerFrame = 1,
            });
        }

        if (_play.LoadError is { } error) return Fail(tree, "the match did not load: " + error);
        if (!_play.IsLoaded || _play.Session?.LocalPawn is null || _play.Menu?.Menu is not { } menu)
        {
            _frames = 0;
            return SmokeResult.Running;
        }

        var help = menu.GetNodeOrNull<HelpFeedbackScreen>("HelpFeedback");
        if (_frames == SettleFrames)
        {
            menu.HelpActions = new ProjectLinkActions(_ => true, _ => { });
            // The menu takes no press in its first half second.
            if (_openedAt == 0)
            {
                _play.Menu!.Open();
                _openedAt = Time.GetTicksMsec();
            }

            if (Time.GetTicksMsec() < _openedAt + 700)
            {
                _frames--;
                return SmokeResult.Running;
            }

            _openedAt = 0;
            menu.HelpButton!.EmitSignal(BaseButton.SignalName.Pressed);
        }
        else if (_frames == SettleFrames * 2)
        {
            if (help is null) return Fail(tree, "help did not open in the match");
            Expect(Shown(help, "MatchContinues") && help.Context.Map == "TestBox", "help in a match does not know the match");
            _tick = _play.Session!.Client.LocalTick;
            if (DisplayServer.GetName() != "headless")
            {
                help.ScreenshotFolder = System.IO.Path.Combine(RenderSmokeArgs.RepoRoot, "local", "account-light-captures");
                Press(help, "CaptureScreenshot");
            }
        }
        else if (_frames == SettleFrames * 4)
        {
            if (help is null) return Fail(tree, "help closed by itself in the match");
            string where = $"{RoundSizes[_round].X}x{RoundSizes[_round].Y} in a match: ";
            if (DisplayServer.GetName() != "headless")
            {
                Expect(help.ScreenshotFile is not null && Shown(help, "ScreenshotPreview") && Shown(help, "ShowScreenshot"), where + "no picture of the game was saved");
                MenuPage.Shot(tree.Root, $"account-light-round-{RoundSizes[_round].X}x{RoundSizes[_round].Y}");
            }

            _problems.AddRange(LayoutCheck.BoundsProblems(help, RoundSizes[_round]).Concat(LayoutCheck.Problems(help, RoundSizes[_round].X)).Concat(Cut(help)).Select(p => where + p));
            Expect(Find<Control>(help, "PageMain").GetGlobalRect().End.Y <= Find<Control>(help, "Keys").GetGlobalRect().Position.Y + 1f, where + "the page ends under the keys");
            Expect((Vector2I)tree.Root.GetVisibleRect().Size == RoundSizes[_round], where + $"the picture is {tree.Root.GetVisibleRect().Size}");
            Expect(Lit(help) == 1, where + $"{Lit(help)} items are lit");
            Expect(_play.Session!.Client.LocalTick > _tick, where + "help stopped the match");
            Press(tree, Key.Escape);
        }
        else if (_frames == SettleFrames * 5)
        {
            Expect(help is null && menu.Model.Page == InGameMenuPage.Main && tree.Root.GuiGetFocusOwner() == menu.HelpButton, "Escape in help did not go back to the pause menu");
            if (++_round < RoundSizes.Length)
            {
                Resize(tree, RoundSizes[_round]);
                _frames = SettleFrames - 1;
                return SmokeResult.Running;
            }

            _play.Session!.Stop();
            _play.QueueFree();
            SettingsStore.Current.Ultrawide = _wide;
            return Finish(tree);
        }

        return SmokeResult.Running;
    }

    private SmokeResult Fail(SceneTree tree, string problem)
    {
        _problems.Add(problem);
        return Finish(tree);
    }

    // ---- looking ----------------------------------------------------------------------------------------------------

    /// <summary>The page on top: help lies over the menu.</summary>
    private static Node Page(SceneTree tree) => tree.CurrentScene!.GetNodeOrNull("HelpFeedback") ?? tree.CurrentScene!;

    private static ConfirmBox? Question(Node page) => page.GetChildren().OfType<ConfirmBox>().FirstOrDefault(b => !b.IsQueuedForDeletion());

    private static string Said(Node page) => page.FindChildren("*", nameof(Label), true, false).OfType<Label>().FirstOrDefault(l => l.IsVisibleInTree() && l.Text.Length > 0 && (l.Name.ToString() is "Status" or "HeadNote"))?.Text ?? string.Empty;

    private static string Chosen(Node page) => Find<Label>(page, "ReleaseFacts").Text.Split(',')[0];

    private static T Find<T>(Node page, string name) where T : Node => (T)page.FindChild(name, true, false);

    private void Tabs(SceneTree tree, string[] expected)
    {
        var visited = new List<string>();
        foreach (string _ in expected)
        {
            Press(tree, Key.Tab);
            visited.Add(Focus(tree));
        }

        Expect(visited.SequenceEqual(expected), "Tab went " + string.Join(", ", visited));
    }

    private static void Move(SceneTree tree, Control over)
    {
        Vector2 at = over.GetGlobalTransformWithCanvas() * (over.Size / 2f);
        using var moved = new InputEventMouseMotion { Relative = Vector2.One, Position = at, GlobalPosition = at };
        tree.Root.PushInput(moved);
    }

    /// <summary>Lines of more than about ninety letters are hard to follow on a wide window.</summary>
    private static IEnumerable<string> LongLines(Node page)
    {
        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree() && l.AutowrapMode != TextServer.AutowrapMode.Off))
        {
            foreach (string line in label.Text.Split('\n').Where(l => l.Length > 95))
            {
                float needs = label.GetThemeFont("font").GetStringSize(line, HorizontalAlignment.Left, -1f, label.GetThemeFontSize("font_size")).X;
                float letters = line.Length * Math.Min(1f, label.Size.X / needs);
                if (letters > 95f) yield return $"'{line[..40]}…' has {letters:0} letters on a line";
            }
        }
    }

    private static IEnumerable<string> Cut(Node page)
    {
        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>()
                     .Where(l => l.IsVisibleInTree() && l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming))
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

    private static void Press(Node page, string name) =>
        page.FindChildren(name, nameof(Button), true, false).OfType<Button>().First(b => b.IsVisibleInTree()).EmitSignal(BaseButton.SignalName.Pressed);

    private static bool Shown(Node page, string name) => page.FindChildren(name, string.Empty, true, false).OfType<Control>().Any(c => c.IsVisibleInTree());

    /// <summary>The lit items: buttons, and a field while it has the focus.</summary>
    private static int Lit(Node page) => page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>()
        .Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper)
        + page.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().Count(f => f.IsVisibleInTree() && f.HasFocus());

    private static void Press(SceneTree tree, Key key)
    {
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down };
            tree.Root.PushInput(e);
        }
    }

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
