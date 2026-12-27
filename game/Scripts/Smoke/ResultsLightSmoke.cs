using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScctGame.Hud;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// The "In the light" results and scoreboard from 800×600 to 4K: a small and a full round, one that earned something, one
/// from a server without scoreboards, an unfinished one, a deathmatch and a kept round with its timeline. Then the keys.
/// </summary>
public sealed class ResultsLightSmoke : SmokeTest
{
    public const string TestName = "results-light";

    private const int SettleFrames = 10;

    private static readonly Vector2I[] Sizes =
    LightSizes.All;

    private static readonly string[] States = ["won", "earned", "full", "plain", "deathmatch", "kept", "timeline", "unfinished"];

    private readonly List<string> _problems = [];
    private UiLook _before;
    private int _state, _size, _frames, _stage;
    private bool _watched;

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
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                if (_frames < SettleFrames) return SmokeResult.Running;
                CheckPage(tree, States[_state], $"{Sizes[_size].X}x{Sizes[_size].Y} {States[_state]}: ", Sizes[_size]);
                MenuPage.Shot(tree.Root, $"results-light-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                if (_frames == 1) Open(tree, "full", Sizes[^1]);
                if (_frames == SettleFrames) Resize(tree, Sizes[0]);
                if (_frames < SettleFrames * 2) return SmokeResult.Running;
                CheckPage(tree, "full", "made smaller: ", Sizes[0]);
                return Go(3);
            default:
                return Use(tree);
        }
    }

    private SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        return SmokeResult.Running;
    }

    private void Open(SceneTree tree, string state, Vector2I size)
    {
        Resize(tree, size);
        MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
        if (state is "kept" or "timeline" or "unfinished")
        {
            RoundScoreboard board = Board(3) with { Server = "Lantern room", Partial = state == "unfinished", Completed = state != "unfinished", AsOfSeconds = state == "unfinished" ? 90 : null };
            DemosScreen page = FrontEnd.Show(tree, new DemosScreen { StartWithHistory = true, PreviewLocal = [], PreviewHistory = [new ArchivedScoreboard { Scoreboard = board, LocalParticipantId = 1, PlayedLocally = true }] });
            RoundScoreboardDialog.Open(page, board, 1, state == "unfinished" ? null : () => _watched = true, "Replay saved on this computer",
                state == "timeline" ? [.. Enumerable.Range(0, 130).Select(i => new MatchTimelineEvent(i * 5, "kill", "Player " + (i % 6) + " neutralised a mercenary with a long name"))] : null);
            if (state == "timeline") Press(page, "BoardPart_1");
            return;
        }

        int team = state == "full" ? 12 : 3;
        RoundScoreboard round = Board(team);
        if (state == "earned") OfflineProgressStore.Count(new ArchivedScoreboard { Scoreboard = round, LocalParticipantId = 1, PlayedLocally = true });
        ResultsScreen results = FrontEnd.ShowResults(tree, new MatchResult
        {
            Map = "SteeE", Winner = state == "deathmatch" ? HudSide.Merc : HudSide.Spy, LocalSide = HudSide.Spy, Reason = MatchEndReason.Story, ObjectivesTaken = 3, ObjectivesTotal = 3,
            Mode = state == "deathmatch" ? EGameMode.GM_MercDeathMatch : EGameMode.GM_Multi, LocalParticipantId = 1,
            Scoreboard = state is "plain" or "deathmatch" ? null : round,
            Rows = [.. Enumerable.Range(0, 6).Select(i => new MatchResultRow("Player_with_a_long_display_name_" + i, state == "deathmatch" || i % 2 == 1 ? HudSide.Merc : HudSide.Spy, 100 + i, i, 3, 2, i == 0))],
            Request = null,
        });
        results.SkipBanner();
    }

    /// <summary>A won round against bots, for checks of other things than this page.</summary>
    internal static MatchResult PlainResult() => new()
    {
        Map = "SteeE", Winner = HudSide.Spy, LocalSide = HudSide.Spy, Reason = MatchEndReason.Story, ObjectivesTaken = 3, ObjectivesTotal = 3,
        Mode = EGameMode.GM_Multi, LocalParticipantId = 1, Scoreboard = Board(3), Rows = [], Request = null,
    };

    /// <summary>A round with <paramref name="team"/> players on each side. The own one is the first spy.</summary>
    private static RoundScoreboard Board(int team) => new()
    {
        RoundId = Guid.NewGuid().ToString("N"), Map = "SteeE", Mode = 0, Winner = 0, Completed = true, StartedUtc = DateTimeOffset.UtcNow.AddMinutes(-20), EndedUtc = DateTimeOffset.UtcNow, ElapsedSeconds = 754,
        Rows =
        [
            .. Enumerable.Range(1, team * 2).Select(i => new ScoreboardPlayer
            {
                ParticipantId = i, Name = i == 1 ? "Kestrel" : "Player " + i + " with a long name", Team = i <= team ? 0 : 1, Kills = i, Deaths = i / 2, Score = i * 120, Lives = 2, Objectives = i % 3, PingMs = 40,
                Bot = i % 4 == 0, LeftEarly = i == team * 2, Rank = i % 4 == 0 ? 0 : new PlayerRank(i % 11, 55, 0, 0).Pack(), Stats = FeatKeys.All.ToDictionary(k => k, _ => i * 7),
            }),
        ],
    };

    private void CheckPage(SceneTree tree, string state, string where, Vector2I size)
    {
        Node page = tree.CurrentScene!.FindChildren("*", nameof(Control), true, false).OfType<LightRoundPage>().Single();
        Expect(Lit(page) == 1, where + $"{Lit(page)} items are lit");
        Expect(tree.Root.GuiGetFocusOwner() is { } focus && page.IsAncestorOf(focus), where + "nothing on the page has the focus");
        // Long player names and facts may end in an ellipsis. Everything else has to fit.
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Concat(LayoutCheck.Problems(page, size.X)).Where(p => !p.Contains("long", StringComparison.Ordinal)).Select(p => where + p));
        var main = (Control)page.FindChild("RoundMain", true, false);
        Expect(main.GetCombinedMinimumSize().X <= main.Size.X + 1f && main.GetCombinedMinimumSize().Y <= main.Size.Y + 1f,
            where + $"the page needs {main.GetCombinedMinimumSize()} and has {main.Size}");
        _problems.AddRange(Cut(page).Where(c => !c.Contains("long", StringComparison.Ordinal)).Select(p => where + p));
        int players = page.FindChildren("Player*", nameof(Button), true, false).OfType<LightPlayerRow>().Count();
        Expect(players == (state == "full" ? 24 : 6), where + $"{players} players");
        string[] words = Words(page);
        switch (state)
        {
            case "won":
                Expect(words.Contains("You won") && words.Contains("Spies won"), where + "it does not say who won");
                break;
            case "earned":
                Expect(words.Any(w => w.StartsWith('+') && w.EndsWith(" XP", StringComparison.Ordinal)), where + "what it earned is not shown");
                break;
            case "plain":
                Expect(words.Contains("Nothing more was recorded for this player."), where + "missing counts are not explained");
                break;
            case "deathmatch":
                Expect(words.Any(w => w.EndsWith("wins with 5 kills", StringComparison.Ordinal)), where + "the best player is not named");
                break;
            case "timeline":
                Expect(Shown(page, "MoreEvents") && words.Contains("00:05"), where + "the timeline is not shown");
                break;
            case "unfinished":
                Expect(words.Contains("Unfinished") && !Shown(page, "Watch"), where + "it does not say that it is unfinished");
                break;
        }
    }

    private SmokeResult Use(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "won", Sizes[4]);
        if (_frames < SettleFrames) return SmokeResult.Running;
        if (_frames == SettleFrames)
        {
            Node page = tree.CurrentScene!;
            Expect(Focus(tree) == "Player1" && Chosen(page) == "Kestrel", "the results opened on " + Focus(tree));
            Press(tree, Key.Down);
            Expect(Focus(tree) == "Player2" && Chosen(page).StartsWith("Player 2 ", StringComparison.Ordinal), "Down did not show the next player");
            Press(tree, Key.Tab);
            Expect(Focus(tree) == "Back", "Tab went to " + Focus(tree));
            Press(tree, Key.Tab);
            Expect(Focus(tree) == "Player2", "Tab did not come back to the player");
            Press(tree, Key.Escape);
            Expect(tree.CurrentScene is MainMenu, "Escape did not leave for the main menu");
            Open(tree, "kept", Sizes[4]);
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 2) return SmokeResult.Running;
        if (_frames == SettleFrames * 2)
        {
            for (int i = 0; i < 12; i++) Press(tree, Key.Down);
            Expect(Round(tree)!.IsAncestorOf(tree.Root.GuiGetFocusOwner()), "the arrow keys reached the page behind");
            Press(Round(tree)!, "BoardPart_1");
            Expect(Words(Round(tree)!).Any(w => w.StartsWith("The timeline of this match", StringComparison.Ordinal)), "a missing timeline is not explained");
            Press(tree, Key.Escape);
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 3) return SmokeResult.Running;
        if (_frames == SettleFrames * 3)
        {
            Expect(Round(tree) is null && tree.CurrentScene is DemosScreen && Focus(tree) == "Match0", "Escape did not go back to the match: " + Focus(tree));
            Open(tree, "kept", Sizes[4]);
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 4) return SmokeResult.Running;
        Press(Round(tree)!, "Watch");
        Expect(_watched, "Watch demo did nothing");
        UiStyle.Look = _before;
        MenuDashboardService.Get(tree).SetPreview(null);
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {Sizes.Length} window sizes, choosing a player, the timeline and the keys")
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(16)));
    }

    private static LightRoundPage? Round(SceneTree tree) => tree.CurrentScene!.FindChildren("*", nameof(Control), true, false).OfType<LightRoundPage>().FirstOrDefault(p => !p.IsQueuedForDeletion());

    private static string Chosen(Node page) => ((Label)page.FindChild("ChosenName", true, false)).Text;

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
