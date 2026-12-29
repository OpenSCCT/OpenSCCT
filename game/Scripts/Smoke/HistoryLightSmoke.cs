using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScct.Server;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;
using LibraryEntry = OpenScctGame.Play.Demo.DemoEntry;

namespace OpenScctGame.Smoke;

/// <summary>
/// The "In the light" Match history from 800×600 to 4K: many matches, full teams, a saved demo, an account's match without
/// a side, and none. Then the kinds, the search, the order, more matches, the keys, the mouse and the scoreboard.
/// </summary>
public sealed class HistoryLightSmoke : SmokeTest
{
    public const string TestName = "history-light";

    private const int SettleFrames = 10;

    private static readonly Vector2I[] Sizes =
    LightSizes.All;

    private static readonly string[] States = ["list", "demo", "online", "account", "empty"];

    private static readonly string[] Maps = ["SteeE", "AquaE", "ClubD", "MuseE"];

    private readonly List<string> _problems = [];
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
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], Sizes[_size]);
                if (_frames < SettleFrames) return SmokeResult.Running;
                CheckPage(tree, States[_state], $"{Sizes[_size].X}x{Sizes[_size].Y} {States[_state]}: ", Sizes[_size]);
                MenuPage.Shot(tree.Root, $"history-light-{States[_state]}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                // The open page follows the window from the largest size to the smallest.
                if (_frames == 1) Open(tree, "list", Sizes[^1]);
                if (_frames == SettleFrames) Resize(tree, Sizes[0]);
                if (_frames < SettleFrames * 2) return SmokeResult.Running;
                CheckPage(tree, "list", "made smaller: ", Sizes[0]);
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

    private SmokeResult Finish(SceneTree tree)
    {
        MenuDashboardService.Get(tree).SetPreview(null);
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {Sizes.Length} window sizes, kinds, search, order, more matches, keys, mouse and a scoreboard")
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(14)));
    }

    private static void Open(SceneTree tree, string state, Vector2I size)
    {
        Resize(tree, size);
        MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
        ArchivedScoreboard[] matches = Matches();
        FrontEnd.Show(tree, new DemosScreen
        {
            StartWithHistory = true,
            PreviewHistory = state is "empty" or "account" ? [] : matches,
            PreviewLocal = state == "demo" ? [(Demo(matches[0].Scoreboard), false)] : [],
            PreviewRoundDemo = state != "online" ? null : round => new OpenScct.Net.Discovery.DemoEntry
            {
                RoundId = round, Size = 1, NetVersion = MasterApi.Hex(NetClasses.Create().ComputeProtocolHash()), Expires = DateTimeOffset.UtcNow.AddDays(7),
            },
            PreviewCloud = state != "account" ? null :
            [
                .. Enumerable.Range(1, 3).Select(i => new MatchHistoryEntry { Id = i, RoundId = Guid.NewGuid().ToString("N"), Map = Maps[i], Mode = i, Server = "Lantern room", Winner = i % 2, Ended = DateTimeOffset.UtcNow.AddDays(-i), DurationSeconds = 700 }),
            ],
        });
    }

    private void CheckPage(SceneTree tree, string state, string where, Vector2I size)
    {
        Node page = tree.CurrentScene!;
        Expect(Lit(page) == 1, where + $"{Lit(page)} items are lit");
        Expect(tree.Root.GuiGetFocusOwner() is { } focus && page.IsAncestorOf(focus), where + "nothing on the page has the focus");
        foreach (string name in new[] { "TopBar", "CareerMatches", "MatchSearch", "Mode0", "MatchOrder", "Refresh", "Back" }) Expect(Shown(page, name), where + "missing " + name);
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Concat(LayoutCheck.Problems(page, size.X)).Select(p => where + p));
        var main = (Control)page.FindChild("CareerMain", true, false);
        Expect(main.GetCombinedMinimumSize().X <= main.Size.X + 1f && main.GetCombinedMinimumSize().Y <= main.Size.Y + 1f,
            where + $"the page needs {main.GetCombinedMinimumSize()} and has {main.Size}");
        _problems.AddRange(Cut(page).Select(p => where + p));
        Expect(Rows(page).Length == state switch { "empty" => 0, "account" => 3, _ => 20 }, where + $"{Rows(page).Length} matches");
        Expect(Shown(page, "MatchPanel") == (state != "empty"), where + "the details show at the wrong time");
        Expect(Shown(page, "WatchDemo") == (state is "demo" or "online"), where + "the demo's button shows at the wrong time");
        if (state is "demo" or "online")
            Expect(((Button)page.FindChild("WatchDemo", true, false)).Text == (state == "demo" ? "Watch demo" : "Download"), where + "the demo's button says the wrong thing");
        switch (state)
        {
            case "list":
                Expect(Words(page).Contains("Won as a spy"), where + "the details do not say how it ended");
                Expect(Shown(page, "MoreMatches"), where + "older matches cannot be reached");
                break;
            case "account":
                Expect(Words(page).Contains("Mercs won") && !Words(page).Any(w => w is "Won" or "Lost"), where + "a side was guessed");
                break;
            case "empty":
                Expect(Words(page).Any(w => w.StartsWith("No matches yet", StringComparison.Ordinal)), where + "an empty history does not say so");
                break;
        }
    }

    private SmokeResult Use(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "list", Sizes[4]);
        if (_frames < SettleFrames) return SmokeResult.Running;
        Node page = tree.CurrentScene!;
        if (_frames == SettleFrames)
        {
            Expect(Focus(tree) == "Match0", "the page opened on " + Focus(tree));
            Press(tree, Key.Down);
            Expect(Focus(tree) == "Match1" && Fact(page) == RowFact(Rows(page)[1]), "Down did not show the next match: " + Fact(page));
            Press(tree, Key.Up);
            var visited = new List<string>();
            for (int i = 0; i < 8; i++)
            {
                Press(tree, Key.Tab);
                visited.Add(Focus(tree));
            }

            Expect(visited.SequenceEqual(["Scoreboard", "Back", "StatsPage", "CareerMatches", "Mode0", "MatchOrder", "MatchSearch", "Match0"]), "Tab went " + string.Join(", ", visited));

            Press(page, "MoreMatches");
            Expect(Rows(page).Length == 26 && !Shown(page, "MoreMatches"), $"Show more matches showed {Rows(page).Length}");
            string newest = RowFact(Rows(page)[0]);
            Press(page, "MatchOrder");
            Expect(Rows(page).Length == 20 && RowFact(Rows(page)[0]) != newest, "the order did not change");
            Press(page, "MatchOrder");

            int all = Matches().Length, one = Matches().Count(m => m.Scoreboard.Mode == 4);
            var kind = page.FindChildren("Mode*", nameof(Button), true, false).OfType<LightValueRow>().First(r => r.AccessibilityName == "Disk Hunt");
            Expect(int.Parse(kind.Value, System.Globalization.CultureInfo.InvariantCulture) == one && one < all, "the kinds are counted wrong");
            kind.EmitSignal(BaseButton.SignalName.Pressed);
            Expect(Rows(page).Length == one, $"Disk Hunt shows {Rows(page).Length} of {one}");
            Press(page, "Mode0");

            var search = (LineEdit)page.FindChild("MatchSearch", true, false);
            search.GrabFocus();
            search.Text = "aquarius";
            search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
            Expect(Rows(page).Length > 0 && Rows(page).All(r => RowFact(r).Contains("Aquarius", StringComparison.Ordinal)), "the search found other maps");
            Expect(search.HasFocus(), "the search lost the focus while typing");
            search.Text = "nobody";
            search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
            Expect(Rows(page).Length == 0 && !Shown(page, "MatchPanel") && Words(page).Any(w => w.StartsWith("No match has", StringComparison.Ordinal)), "a search without a match does not say so");
            search.Text = string.Empty;
            search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
            return SmokeResult.Running;
        }

        if (_frames == SettleFrames * 2)
        {
            // The pointer lights a row. Only a click shows it, and only a second one opens it.
            LightMatchRow third = Rows(page)[2];
            string before = Fact(page);
            using (var moved = new InputEventMouseMotion { Relative = Vector2.One, Position = Middle(third), GlobalPosition = Middle(third) }) tree.Root.PushInput(moved);
            Expect(third.HasFocus() && Fact(page) == before, "a pointer over a match changed the details");
            Click(tree, third, twice: false);
            Expect(Fact(page) == RowFact(third) && Dialog(page) is null, "a click did not only show the match");
            Click(tree, third, twice: true);
            Expect(Dialog(page) is not null, "a double-click did not open the scoreboard");
            Dialog(page)?.Free();
            Rows(page)[0].GrabFocus();
            Press(tree, Key.Enter);
            Expect(Dialog(page) is not null, "Enter did not open the scoreboard");
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 3) return SmokeResult.Running;
        if (Dialog(page) is { } board)
        {
            MenuPage.Shot(board, "history-light-scoreboard");
            board.Free();
        }

        Press(page, "CareerStats");
        Expect(tree.CurrentScene is StatsScreen { AllStats: true }, "All stats did not open");
        Press(tree.CurrentScene!, "CareerMatches");
        Expect(tree.CurrentScene is DemosScreen && tree.CurrentScene.FindChild("MatchSearch", true, false) is not null, "Match history did not open from Career");
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene is MainMenu, "Escape did not go back to the main menu");
        // The Demos page keeps its own look, and its history leads here.
        FrontEnd.ShowDemos(tree);
        Press(tree.CurrentScene!, "HistoryTab");
        Expect(tree.CurrentScene?.FindChild("MatchSearch", true, false) is not null, "the Demos page's history did not open this page");
        return Finish(tree);
    }

    private static LightMatchRow[] Rows(Node page) => [.. page.FindChildren("Match*", nameof(Button), true, false).OfType<LightMatchRow>().Where(r => r.IsVisibleInTree())];

    private static string Fact(Node page) => ((Label)page.FindChild("PanelMap", true, false)).Text + ", " + ((Label)page.FindChild("Played", true, false).FindChild("Fact", true, false)).Text;

    /// <summary>What the details should say of a row: rows carry the map and the start.</summary>
    private static string RowFact(LightMatchRow row) => row.GetMeta("fact").AsString();

    private static Control? Dialog(Node page) => page.FindChild("RoundScoreboardDialog", true, false) as Control;

    private static Vector2 Middle(Control of) => of.GetGlobalTransformWithCanvas() * (of.Size / 2f);

    private static void Click(SceneTree tree, Control on, bool twice)
    {
        Vector2 at = Middle(on);
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, DoubleClick = twice && down, Position = at, GlobalPosition = at };
            tree.Root.PushInput(e);
        }
    }

    private static LibraryEntry Demo(RoundScoreboard board) => new("smoke.scctdemo",
        new DemoHeader { Map = board.Map, RoundId = board.RoundId, ProtocolHash = NetClasses.Create().ComputeProtocolHash(), GameOptions = "?GameMode=0", TickRate = 60, ServerName = board.Server },
        new DemoIndex(), 1);

    internal static ArchivedScoreboard[] Matches() =>
    [
        .. Enumerable.Range(0, 26).Select(i => new ArchivedScoreboard
        {
            PlayedLocally = true,
            LocalParticipantId = 1,
            LeftEarly = i == 5,
            Scoreboard = new RoundScoreboard
            {
                RoundId = $"{i + 1:x32}", Map = Maps[i % Maps.Length], Mode = new[] { 0, 4, 7, 3 }[i % 4], Winner = i % 3 == 0 ? 0 : 1, Completed = i != 6, Partial = i == 6, Practice = i == 3,
                Server = i % 2 == 0 ? "Lantern room" : string.Empty, StartedUtc = DateTimeOffset.UtcNow.AddHours(-1 - (i * 20)), ElapsedSeconds = 600 + i,
                Rows = [.. Enumerable.Range(1, i == 0 ? 16 : 4).Select(p => new ScoreboardPlayer { ParticipantId = p, Name = p == 1 ? "Kestrel" : "Player " + p, Team = (p + (i % 2) + 1) % 2, Kills = p, Bot = p > 2 })],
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
