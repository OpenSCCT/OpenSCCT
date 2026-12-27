using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Scoreboards;
using OpenScctGame.Hud;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// The offline progress of this PC through its pages at each window size: a counted round on the results page, one
/// cosmetic and then all of them unlocked in the Armoury, the reset question and the empty record after it. Checks that
/// the account's look in the settings never moves. The record is in memory (smoke runs are isolated).
/// </summary>
public sealed class OfflineProgressSmoke : SmokeTest
{
    public const string TestName = "offline-progress";
    public override string Name => TestName;

    private static readonly Vector2I[] Sizes = [new(800, 600), new(1280, 720), new(1920, 1080), new(3840, 2160)];
    private static readonly string[] Steps = ["results", "armoury-locked", "armoury-one", "armoury-ask", "armoury-all", "achievements", "stats", "reset-ask", "reset-done", "hosting"];

    private readonly List<string> _problems = new();
    private Control? _screen;
    private int _size, _step, _frames;
    private string[] _accountLook = [];

    public override SmokeResult Step(SmokeContext context)
    {
        if (_frames == 0)
        {
            if (_step == 0)
            {
                Resize(context.Tree, Sizes[_size]);
                _accountLook = [.. SettingsStore.Current.CosmeticsSpy];
            }

            Enter(context.Tree, Steps[_step]);
        }

        if (++_frames < 14)
        {
            return SmokeResult.Running;
        }

        _frames = 0;
        Vector2I size = Sizes[_size];
        string where = $"{Steps[_step]} {size.X}x{size.Y}";
        _problems.AddRange(LayoutCheck.BoundsProblems(_screen!, size).Concat(LayoutCheck.Problems(_screen!, size.X)).Select(p => where + ": " + p));
        Check(where);
        MenuPage.Shot(_screen!, $"offline-{Steps[_step]}-{size.X}x{size.Y}");
        if (++_step == Steps.Length)
        {
            _step = 0;
            if (++_size == Sizes.Length)
            {
                return _problems.Count == 0
                    ? SmokeResult.Pass($"{Steps.Length} offline progress steps at {Sizes.Length} resolutions")
                    : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(20)));
            }
        }

        return SmokeResult.Running;
    }

    private void Enter(SceneTree tree, string step)
    {
        switch (step)
        {
            case "results":
                RoundScoreboard board = Board();
                OfflineProgressStore.Count(new ArchivedScoreboard { Scoreboard = board, LocalParticipantId = 1, PlayedLocally = true });
                _screen = FrontEnd.ShowResults(tree, new MatchResult { Winner = HudSide.Merc, Scoreboard = board, LocalParticipantId = 1 });
                (_screen as ResultsScreen)?.SkipBanner();
                break;
            case "armoury-locked":
                ProgressSourceBar.Offline = true;
                _screen = FrontEnd.ShowArmoury(tree);
                break;
            case "armoury-one":
                Button item = Find(LockedItem());
                item.GrabFocus();
                item.EmitSignal(BaseButton.SignalName.Pressed);
                break;
            case "armoury-ask":
                Press("UnlockAll");
                break;
            case "armoury-all":
                Press("Yes");
                break;
            case "achievements":
                _screen = FrontEnd.ShowAchievements(tree);
                break;
            case "stats":
                _screen = FrontEnd.ShowStats(tree);
                break;
            case "hosting":
                HostScreen host = FrontEnd.ShowHost(tree);
                _screen = host;
                host.SettingsTabs!.CurrentTab = 2;
                var offline = (CheckBox)host.FindChild("OfflineSession", true, false);
                offline.ButtonPressed = true;
                offline.GrabFocus();
                break;
            case "reset-ask":
                Press("ResetOffline");
                break;
            case "reset-done":
                Press("Yes");
                break;
        }
    }

    private void Check(string where)
    {
        OfflineProgress p = OfflineProgressStore.Current;
        void Expect(bool ok, string what)
        {
            if (!ok)
            {
                _problems.Add(where + ": " + what);
            }
        }

        string[] labels = _screen!.FindChildren("*", nameof(Label), true, false).OfType<Label>()
            .Where(l => l.IsVisibleInTree()).Select(l => l.Text).ToArray();
        switch (Steps[_step])
        {
            case "results":
                Expect(labels.Any(l => l.Contains("Offline progress", StringComparison.Ordinal)), "no offline award");
                Expect(p.Stats.Matches == 1, "the round was not counted once");
                break;
            case "armoury-one":
                Expect(p.FreeUnlocks.Count == 1, "one item should be unlocked");
                Expect(OfflineProgressStore.OwnLook(CosmeticSide.Spy)[CosmeticSlot.Body] is not null, "the item is not worn");
                Expect(_screen.GetViewport().GuiGetFocusOwner()?.Name.ToString().StartsWith("Item", StringComparison.Ordinal) == true,
                    "keyboard focus left the list");
                break;
            case "armoury-all":
                Expect(p.Unlocked().Count == CosmeticCatalog.All.Count, "not everything is unlocked");
                Expect(p.Earned.Count == OfflineProgressStore.LastCounted!.Achievements.Count, "unlocking earned something");
                break;
            case "reset-ask":
                Expect(_screen.FindChild("Text", true, false) is Label q && q.Text.Contains("online progress are not touched", StringComparison.Ordinal),
                    "the question does not say online progress stays");
                break;
            case "hosting":
                Expect(labels.Any(l => l.Contains("Nothing counts for your account", StringComparison.Ordinal)), "the page does not say where an offline session counts");
                Expect(_screen.FindChild("Listed", true, false) is CheckBox { Disabled: true }, "an offline session can be listed");
                break;
            case "reset-done":
                Expect(p is { Stats.Matches: 0, TotalXp: 0, FreeUnlocks.Count: 0, Earned.Count: 0 }, "the record was not cleared");
                Expect(OfflineProgressStore.OwnLook(CosmeticSide.Spy).IsDefault, "the offline look stayed");
                break;
        }

        Expect(_accountLook.SequenceEqual(SettingsStore.Current.CosmeticsSpy), "the account's look changed");
    }

    private static string LockedItem() =>
        "Item" + CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Body).First().Id.Replace('.', '_');

    private Button Find(string name) => _screen!.FindChild(name, true, false) as Button
        ?? throw new InvalidOperationException("Missing button " + name);

    private void Press(string name) => Find(name).EmitSignal(BaseButton.SignalName.Pressed);

    private static RoundScoreboard Board()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new RoundScoreboard
        {
            RoundId = Guid.NewGuid().ToString("N"), Map = "SteeE", Mode = 5, Winner = 1, Reason = 0, Completed = true,
            StartedUtc = now.AddMinutes(-9), EndedUtc = now, ElapsedSeconds = 540, AsOfSeconds = 540,
            Rows =
            [
                new ScoreboardPlayer { ParticipantId = 1, Name = "Player", Team = 1, Score = 64, Kills = 22, Deaths = 3, Stats = new Dictionary<string, int>() },
                new ScoreboardPlayer { ParticipantId = 2, Name = "SpyBot1", Team = 0, Bot = true, Stats = new Dictionary<string, int>() },
            ],
        };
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
}
