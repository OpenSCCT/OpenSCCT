using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core.Engine;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// The "In the light" Career page from 800×600 to 4K: the overview full, new, old and signed out, the achievements, every
/// category of all stats. Then the keys, the parts, a scoreboard and the offline questions.
/// </summary>
public sealed class CareerLightSmoke : SmokeTest
{
    public const string TestName = "career-light";

    private const int SettleFrames = 10;

    private const string Master = "http://127.0.0.1:9";

    private static readonly Vector2I[] Sizes =
    [
        new(800, 600), new(1024, 768), new(1280, 720), new(1280, 800), new(1600, 900), new(1920, 1080),
        new(2560, 1440), new(3440, 1440), new(3840, 1080), new(3840, 2160),
    ];

    private static readonly string[] States = ["overview", "new", "legacy", "signed-out", "prestige", "achievements", "earned", "general", "gadgets", "maps"];

    private readonly List<string> _problems = [];
    private UiLook _before;
    private string _masterBefore = string.Empty;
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
                _before = UiStyle.Look;
                UiStyle.Look = UiLook.Light;
                _masterBefore = OnlineSettings.Current.MasterUrl;
                OnlineSettings.Current.MasterUrl = Master;
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                if (_frames < SettleFrames) return SmokeResult.Running;
                CheckPage(tree, States[_state], $"{Sizes[_size].X}x{Sizes[_size].Y} {States[_state]}: ", Sizes[_size]);
                MenuPage.Shot(tree.Root, $"career-light-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                // The open page follows the window from the largest size to the smallest.
                if (_frames == 1) Open(tree, States[_state], Sizes[^1]);
                if (_frames == SettleFrames) Resize(tree, Sizes[0]);
                if (_frames < SettleFrames * 2) return SmokeResult.Running;
                CheckPage(tree, States[_state], $"{States[_state]} made smaller: ", Sizes[0]);
                _state = _state == 0 ? 5 : _state == 5 ? 7 : 0;
                return _state == 0 ? Go(3) : Go(2);
            case 3:
                return Everything(tree);
            case 4:
                return Keys(tree);
            default:
                return Offline(tree);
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
        UiStyle.Look = _before;
        OnlineSettings.Current.MasterUrl = _masterBefore;
        MenuDashboardService.Get(tree).SetPreview(null);
        AccountService.Get(tree).SignOutLocally();
        ProgressSourceBar.Offline = true;
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {Sizes.Length} window sizes, every counter and achievement, the keys, a scoreboard and the offline questions")
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(14)));
    }

    private static void Open(SceneTree tree, string state, Vector2I size)
    {
        Resize(tree, size);
        MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
        ProgressSourceBar.Offline = false;
        AccountService service = AccountService.Get(tree);
        if (state == "signed-out") service.SignOutLocally();
        else service.Update(state switch
        {
            "new" => new AccountInfo { Id = 1, Name = "Kestrel", Career = new(), Progress = new() },
            "legacy" => Account() with { Career = null, Stats = Account().Stats with { SpyRounds = null, MercRounds = null } },
            "prestige" => Account() with { Name = "Long Player Name", Stats = new() { Matches = 12345, Kills = 123456, Deaths = 98765, SpyWins = 4000, MercWins = 3000, Losses = 5345 }, Progress = new() { Prestige = 3, Level = 42, Xp = 120000, TotalXp = 900000 } },
            _ => Account(),
        });
        if (state is "achievements" or "earned")
        {
            FrontEnd.Show(tree, new AchievementsScreen { InitialAchievement = state == "earned" ? Shown()[0].Id : Shown()[3].Id });
            return;
        }

        FrontEnd.Show(tree, new StatsScreen { AllStats = state is "general" or "gadgets" or "maps", PreviewMatches = state == "new" ? [] : Matches() });
        if (state == "gadgets") Press(tree.CurrentScene!, "FilterGadgets");
        if (state == "maps") Press(tree.CurrentScene!, "FilterMaps");
    }

    private void CheckPage(SceneTree tree, string state, string where, Vector2I size)
    {
        Node page = tree.CurrentScene!;
        Expect(Lit(page) == 1, where + $"{Lit(page)} items are lit");
        Expect(tree.Root.GuiGetFocusOwner() is { } focus && page.IsAncestorOf(focus), where + "nothing on the page has the focus");
        foreach (string name in new[] { "TopBar", "CareerOverview", "CareerAchievements", "CareerMatches", "CareerStats", "Back" }) Expect(Shown(page, name), where + "missing " + name);
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Concat(LayoutCheck.Problems(page, size.X)).Select(p => where + p));
        var main = (Control)page.FindChild("CareerMain", true, false);
        Expect(main.GetCombinedMinimumSize().X <= main.Size.X + 1f && main.GetCombinedMinimumSize().Y <= main.Size.Y + 1f,
            where + $"the page needs {main.GetCombinedMinimumSize()} and has {main.Size}");
        _problems.AddRange(Cut(page).Select(p => where + p));
        int unlocks = Count<LightUnlockRow>(page), matches = Count<LightMatchRow>(page);
        switch (state)
        {
            case "overview":
                Expect(unlocks == 3 && matches == (size.X == 1280 && size.Y == 720 ? 3 : 4), where + $"{unlocks} unlocks and {matches} matches");
                Expect(Words(page).Contains("won of 13") && Words(page).Contains("Won") && Words(page).Contains("Lost"), where + "the record is missing");
                break;
            case "new":
                Expect(matches == 0 && Words(page).Contains("No counted matches yet"), where + "a new player is not told so");
                break;
            case "legacy":
                Expect(Words(page).Contains("—") && !Words(page).Any(w => w.StartsWith("won of", StringComparison.Ordinal)), where + "missing counters look like numbers");
                break;
            case "signed-out":
                Expect(Shown(page, "CareerAction") && unlocks == 0 && matches == 0, where + "there is no way to sign in");
                break;
        }
    }

    /// <summary>Every counter shows once in its category, and every achievement has a picture, a name that fits and a goal.</summary>
    private SmokeResult Everything(SceneTree tree)
    {
        Vector2I[] sizes = [Sizes[0], Sizes[2], Sizes[4]];
        if (_state >= sizes.Length)
        {
            _state = 0;
            return Go(4);
        }

        string where = $"{sizes[_state].X}x{sizes[_state].Y} ";
        int turn = _frames - 1, at = turn / SettleFrames;
        if (at < StatsModel.Categories.Length)
        {
            string category = StatsModel.Categories[at];
            if (turn == 0) Open(tree, "general", sizes[_state]);
            if (turn % SettleFrames == 0) Press(tree.CurrentScene!, "Filter" + category);
            if (turn % SettleFrames != SettleFrames - 1) return SmokeResult.Running;
            StatsModel.Row[] rows = [.. StatsModel.Build(Account()).Where(r => r.Category == category)];
            string[] values = [.. tree.CurrentScene!.FindChild("StatsScroll", true, false).FindChildren("Value", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text)];
            Expect(values.Order().SequenceEqual(rows.Select(r => r.Value).Order()), where + $"{category}: {values.Length} of {rows.Length} counters show");
            _problems.AddRange(Cut(tree.CurrentScene!).Select(p => where + category + ": " + p));
            return SmokeResult.Running;
        }

        turn -= StatsModel.Categories.Length * SettleFrames;
        if (turn == 0) Open(tree, "achievements", sizes[_state]);
        if (turn < 60) return SmokeResult.Running;
        Node page = tree.CurrentScene!;
        LightCosmeticTile[] tiles = [.. page.FindChildren("Achievement_*", nameof(Button), true, false).OfType<LightCosmeticTile>()];
        Expect(tiles.Length == Shown().Length && tiles.Length > 20, where + $"{tiles.Length} achievements show");
        // One for each frame: the words are measured after the page has made room for them.
        int next = turn - 60;
        if (next > 0) _problems.AddRange(Cut(page).Select(p => where + p));
        if (next < tiles.Length) tiles[next].GrabFocus();
        if (next > 0)
        {
            LightCosmeticTile tile = tiles[next - 1];
            Expect(tile.Item is null || tile.Picture is not null, where + tile.Title + " has no picture");
            Expect(next == tiles.Length || ((Label)page.FindChild("ItemName", true, false)).Text == tiles[next].Title, where + tile.Title + " does not show");
        }

        if (next < tiles.Length) return SmokeResult.Running;
        _state++;
        return Go(3);
    }

    private SmokeResult Keys(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "overview", Sizes[4]);
        if (_frames < SettleFrames) return SmokeResult.Running;
        if (_frames == SettleFrames)
        {
            Expect(Focus(tree) == "CareerOverview", "the page opened on " + Focus(tree));
            var visited = new List<string>();
            for (int i = 0; i < 6; i++)
            {
                Press(tree, Key.Tab);
                visited.Add(Focus(tree));
            }

            Expect(visited.SequenceEqual(["Unlock0", "Match0", "ProgressRow", "Back", "StatsPage", "CareerOverview"]), "Tab went " + string.Join(", ", visited));
            Press(tree.CurrentScene!, "Match0");
            return SmokeResult.Running;
        }

        if (_frames == SettleFrames * 2)
        {
            Expect(tree.CurrentScene!.FindChild("RoundScoreboardDialog", true, false) is LightRoundPage, "a match did not open its scoreboard");
            tree.CurrentScene!.FindChild("RoundScoreboardDialog", true, false)?.Free();
            Press(tree.CurrentScene!, "Unlock0");
            Expect(tree.CurrentScene is AchievementsScreen && Focus(tree).StartsWith("Achievement_", StringComparison.Ordinal), "an unlock did not open its achievement");
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 3) return SmokeResult.Running;
        Achievement several = Shown().First(a => CareerModel.Rewards(a, ArmouryScreen.Wearable).Count > 1);
        ((Control)tree.CurrentScene!.FindChild("Achievement_" + several.Id, true, false)).GrabFocus();
        string first = ((Label)tree.CurrentScene.FindChild("RewardCount", true, false)).Text;
        Press(tree, Key.Enter);
        Expect(((Label)tree.CurrentScene.FindChild("RewardCount", true, false)).Text != first, "Enter did not show the next look");
        Press(tree.CurrentScene, "CareerStats");
        Expect(tree.CurrentScene is StatsScreen { AllStats: true } && Focus(tree) == "FilterOverview", "All stats did not open");
        Press(tree.CurrentScene, "CareerMatches");
        Expect(tree.CurrentScene is DemosScreen, "Match history did not open");
        Open(tree, "overview", Sizes[4]);
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene is MainMenu, "Escape did not go back to the main menu");
        return Go(5);
    }

    /// <summary>The progress of this PC: its own numbers, the question before a reset, and the focus afterwards.</summary>
    private SmokeResult Offline(SceneTree tree)
    {
        if (_frames == 1)
        {
            Open(tree, "general", Sizes[4]);
            Press(tree.CurrentScene!, "ProgressRow");
        }

        if (_frames < SettleFrames) return SmokeResult.Running;
        Node page = tree.CurrentScene!;
        if (_frames == SettleFrames)
        {
            // Two rows have the name, one on each part.
            Expect(ProgressSourceBar.Offline, "the progress did not change to this PC’s");
            Expect(Shown(page, "ResetOffline"), "the offline progress cannot be reset");
            Press(page, "ResetOffline");
            return SmokeResult.Running;
        }

        if (_frames == SettleFrames * 2)
        {
            Expect(page.FindChild("Yes", true, false) is Button, "nothing asks before the reset");
            Expect(Lit(page) == 1, "the question does not have the only lit item");
            MenuPage.Shot(tree.Root, "career-light-question");
            Press(tree, Key.Escape);
        }

        if (_frames < SettleFrames * 3) return SmokeResult.Running;
        Expect(tree.CurrentScene == page && tree.Root.GuiGetFocusOwner() is { } focus && page.IsAncestorOf(focus) && focus.IsVisibleInTree(), "the question took the page or the focus with it");
        return Finish(tree);
    }

    /// <summary>Part of the way through level 12, the level the bar’s made-up data has.</summary>
    private static readonly int Xp = Enumerable.Range(0, 1000).Select(i => i * 100).Where(x => PlayerRank.FromXp(0, x).Level == 12).Skip(4).First();

    private static Achievement[] Shown() => [.. AchievementsScreen.Listed(null)];

    /// <summary>A player with some rounds, three unlocks on their way and one earned.</summary>
    private static AccountInfo Account()
    {
        Achievement[] counted = [.. Shown().Where(a => a.Goal(new AccountProgress()).Target > 1).Take(4)];
        return new AccountInfo
        {
            Id = 1,
            Name = "Kestrel",
            Stats = new() { Matches = 24, SpyWins = 9, MercWins = 5, Losses = 10, Kills = 61, Deaths = 48, SpyRounds = new() { Matches = 13, Wins = 9 }, MercRounds = new() { Matches = 11, Wins = 5 } },
            Career = new()
            {
                Feats = FeatKeys.All.Select((k, i) => (k, i)).ToDictionary(p => p.k, p => 3 + p.i),
                Maps = [new() { Map = "Stee", SpyWins = 3, MercWins = 2 }, new() { Map = "Aqua", SpyWins = 1, MercWins = 2 }],
            },
            Progress = new() { Level = 12, Xp = Xp, TotalXp = Xp, BestLevel = 12 },
            Achievements =
            [
                new AchievementInfo { Id = Shown()[0].Id, Title = Shown()[0].Title, Current = 1, Target = 1, Earned = DateTimeOffset.UtcNow },
                .. counted.Where(a => a.Id != Shown()[0].Id).Select((a, i) => new AchievementInfo { Id = a.Id, Title = a.Title, Current = (int)(a.Goal(new AccountProgress()).Target * (0.96 - (i * 0.2))), Target = a.Goal(new AccountProgress()).Target }),
            ],
        };
    }

    private static ArchivedScoreboard[] Matches() =>
    [
        .. new[] { ("SteeE", 4, 0, 0), ("AquaE", 1, 1, 0), ("SteeE", 3, 0, 0), ("AquaE", 2, 1, 1), ("SteeE", 6, 1, 0) }.Select((m, i) => new ArchivedScoreboard
        {
            Master = Master,
            AccountId = 1,
            PlayedLocally = true,
            LocalParticipantId = 1,
            Scoreboard = new RoundScoreboard
            {
                RoundId = Guid.NewGuid().ToString("N"), Map = m.Item1, Mode = m.Item2, Winner = m.Item4, Completed = true, Server = "Lantern room",
                StartedUtc = DateTimeOffset.UtcNow.AddHours(-1 - (i * 20)), ElapsedSeconds = 600,
                Rows = [new ScoreboardPlayer { ParticipantId = 1, Name = "Kestrel", Team = m.Item3, Score = 12 }],
            },
        }),
    ];

    private static IEnumerable<string> Cut(Node page)
    {
        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree() && l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming))
        {
            float needs = label.GetThemeFont("font").GetStringSize(label.Text, HorizontalAlignment.Left, -1f, label.GetThemeFontSize("font_size")).X;
            if (needs > label.Size.X + 1f) yield return $"'{label.Text}' is cut";
        }

        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree() && l.MaxLinesVisible > 0 && l.GetLineCount() > l.MaxLinesVisible))
            yield return $"'{label.Text}' needs {label.GetLineCount()} lines";

        foreach (LightButton button in page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>().Where(b => b.IsVisibleInTree() && b.Text.Length > 0))
        {
            float needs = button.GetThemeFont("font").GetStringSize(button.Text, HorizontalAlignment.Left, -1f, button.GetThemeFontSize("font_size")).X;
            if (needs > button.Size.X + 1f) yield return $"'{button.Text}' is cut";
        }
    }

    private static int Count<T>(Node page) where T : Control => page.FindChildren("*", nameof(Button), true, false).OfType<T>().Count(c => c.IsVisibleInTree());

    private static string[] Words(Node page) => [.. page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text)];

    private static string Focus(SceneTree tree) => tree.Root.GuiGetFocusOwner()?.Name.ToString() ?? "nothing";

    /// <summary>Presses the visible one: both parts of the page are always there.</summary>
    private static void Press(Node page, string name) =>
        page.FindChildren(name, nameof(Button), true, false).OfType<Button>().First(b => b.IsVisibleInTree()).EmitSignal(BaseButton.SignalName.Pressed);

    private static bool Shown(Node page, string name) => page.FindChildren(name, string.Empty, true, false).OfType<Control>().Any(c => c.IsVisibleInTree());

    private static int Lit(Node page) => page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>()
        .Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper);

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
