using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using OpenScct.Maps;
using OpenScct.Net;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScct.Server;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;
using LibraryEntry = OpenScctGame.Play.Demo.DemoEntry;
using RecentEntry = OpenScct.Net.Discovery.DemoEntry;

namespace OpenScctGame.Smoke;

/// <summary>
/// The "In the light" Demos library, Maps and content and the setup page at sixteen window sizes and in every state. Then the
/// filters, the keys, the mouse, a download that touches nothing, and deleting files made for this check.
/// </summary>
public sealed class LibraryLightSmoke : SmokeTest
{
    public const string TestName = "library-light";

    private const int SettleFrames = 10;
    private const int PageFrames = 6;

    private static readonly string[] States =
    [
        "demos", "demos-download", "demos-other-version", "demos-long", "demos-empty", "demos-no-match", "demos-folder-error", "recent", "recent-empty", "recent-signed-out", "recent-no-server",
        "recent-loading", "recent-failed", "recent-downloading", "maps", "maps-running", "maps-failed", "maps-loading", "maps-offline", "maps-no-match", "maps-folders", "maps-packs", "setup",
    ];

    private static readonly string[] Maps = ["SteeE", "AquaE", "ClubD", "MuseE"];

    private readonly List<string> _problems = [];
    private readonly TaskCompletionSource<string> _shown = new();
    private UiLook _before;
    private ContentScreen.LightPreview? _content;
    private TaskCompletionSource<string>? _download;
    private string? _folder;
    private int _state, _size, _frames, _stage;
    private int _waitedAt;
    private ulong _since;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            return Next(context.Tree);
        }
        catch (InvalidOperationException e)
        {
            _problems.Add($"stage {_stage}, frame {_frames}: {e.Message}");
            return Finish(context.Tree);
        }
    }

    private SmokeResult Next(SceneTree tree)
    {
        _frames++;
        switch (_stage)
        {
            case 0:
                if (!AccountSettings.Isolated) return SmokeResult.Fail("this check needs isolated settings");
                _before = UiStyle.Look;
                UiStyle.Look = UiLook.Light;
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, States[_state], LightSizes.All[_size]);
                if (_frames < PageFrames) return SmokeResult.Running;
                CheckPage(tree, States[_state], $"{LightSizes.All[_size].X}x{LightSizes.All[_size].Y} {States[_state]}: ", LightSizes.All[_size]);
                // Pictures take the longest, so most windows only show the pages and not every state.
                if (LightSizes.All[_size] is { X: 800 or 1920, Y: not 1200 } or { X: 1280, Y: 720 or 1024 } || States[_state] is "demos" or "recent-empty" or "maps" or "maps-packs" or "setup") MenuPage.Shot(tree.Root, $"library-light-{States[_state]}-{LightSizes.All[_size].X}x{LightSizes.All[_size].Y}");
                if (++_state < States.Length) return Go(1);
                _state = 0;
                return ++_size < LightSizes.All.Length ? Go(1) : Go(2);
            case 2:
                return Follow(tree, _state == 0 ? "demos" : _state == 1 ? "maps" : "setup");
            case 3:
                return UseDemos(tree);
            case 4:
                return UseRecent(tree);
            case 5:
                return UseMaps(tree);
            default:
                return DeleteDemos(tree);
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
        MenuDashboardService.Get(tree).SetPreview(null);
        if (_folder is not null && Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        return _problems.Count == 0
            ? SmokeResult.Pass($"{States.Length} states at {LightSizes.All.Length} window sizes, live resizes, filters, keys, mouse, downloads, removal and deletion")
            : SmokeResult.Fail(string.Join("; ", _problems.DistinctBy(p => p[(p.IndexOf(": ", StringComparison.Ordinal) + 1)..]).Take(24)));
    }

    /// <summary>The open page follows the window from ultrawide to nearly square and back, then to the smallest.</summary>
    private SmokeResult Follow(SceneTree tree, string state)
    {
        Vector2I[] way = [new(3440, 1440), new(1280, 1024), new(3440, 1440), new(800, 600)];
        int step = (_frames - 1) / SettleFrames, at = (_frames - 1) % SettleFrames;
        if (at == 0 && step == 0) Open(tree, state, way[0]);
        else if (at == 0) Resize(tree, way[step]);
        if (at < SettleFrames - 1) return SmokeResult.Running;
        CheckPage(tree, state, $"{state} resized to {way[step].X}x{way[step].Y}: ", way[step]);
        if (step < way.Length - 1) return SmokeResult.Running;
        if (++_state < 3) return Go(2);
        return Go(3);
    }

    // ---- the pages --------------------------------------------------------------------------------------------------

    private void Open(SceneTree tree, string state, Vector2I size)
    {
        Resize(tree, size);
        MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
        if (state == "setup")
        {
            FrontEnd.Show(tree, new LinuxSetupScreen { PreviewProblem = LinuxSetupContent.OverrideProblem("C:/Games/Splinter Cell Chaos Theory/converted") });
            return;
        }

        if (state.StartsWith("maps", StringComparison.Ordinal))
        {
            OpenMaps(tree, state);
            return;
        }

        FrontEnd.Show(tree, new DemosScreen
        {
            PreviewLocal = state is "demos-empty" or "demos-folder-error" ? [] : state == "demos-long" ? [(Long(), true)] : Demos(),
            PreviewRecent = state == "recent-empty" ? new DemoListResponse() : null,
            PreviewPages = state == "recent-empty" ? null : Page,
            PreviewRecentState = state switch
            {
                "recent-signed-out" => DemosScreen.RecentState.SignedOut,
                "recent-no-server" => DemosScreen.RecentState.NoServer,
                "recent-loading" => DemosScreen.RecentState.Loading,
                "recent-failed" => DemosScreen.RecentState.Failed,
                _ => null,
            },
            PreviewLocalError = state == "demos-folder-error" ? "Access to the path is denied." : null,
            PreviewDownload = (_, received) =>
            {
                received(3_400_000);
                return _shown.Task;
            },
        });
        Node page = tree.CurrentScene!;
        if (state.StartsWith("recent", StringComparison.Ordinal)) Press(page, "RecentTab");
        if (state == "recent-downloading") Press(page, "Keep");
        if (state == "demos-download") Rows(page)[1].GrabFocus();
        if (state == "demos-other-version") Rows(page)[2].GrabFocus();
        if (state == "demos-no-match") Type(page, "DemoSearch", "nobody");
    }

    private void OpenMaps(SceneTree tree, string state)
    {
        _content = new ContentScreen.LightPreview
        {
            Index = state is "maps-loading" or "maps-offline" ? null : new ContentIndex { Maps = [.. Enumerable.Range(0, 30).Select(OnlineMap)] },
            Error = state == "maps-offline" ? "the server did not answer in time" : null,
        };
        foreach (int i in new[] { 0, 1, 2 }) _content.Installed.Add(Installed(OnlineMap(i)));
        _content.Installed.Add(new InstalledContent { Id = "community/Harbour_Night", Code = "Harbour_Night", Version = "1.0", InstalledAt = DateTimeOffset.UtcNow.AddDays(-40) });
        _content.Old.Add(OnlineMap(1).Code);
        _content.InGame.Add(OnlineMap(3).Code);
        _content.Packs.Add(("Quiet steps", "quiet"));
        if (state == "maps-running")
            _content.Jobs[OnlineMap(5).Code] = new ContentPacks.DownloadJob(OnlineMap(5)) { Step = "Downloading " + OnlineMap(5).Title, Received = 13_000_000, Total = 32_000_000 };
        if (state == "maps-failed") _content.Jobs[OnlineMap(5).Code] = new ContentPacks.DownloadJob(OnlineMap(5)) { Error = "the file did not match its checksum" };
        FrontEnd.Show(tree, new ContentScreen { Preview = _content });
        Node page = tree.CurrentScene!;
        if (state is "maps-running" or "maps-failed") Row(page, OnlineMap(5).Code).GrabFocus();
        if (state == "maps-no-match") Type(page, "Search", "nobody");
        if (state == "maps-folders") Press(page, "Folders");
        if (state == "maps-packs") Press(page, "AnimationsPart");
    }

    private void CheckPage(SceneTree tree, string state, string where, Vector2I size)
    {
        Node page = tree.CurrentScene!;
        Expect(Lit(page) == 1, where + $"{Lit(page)} items are lit");
        Expect(tree.Root.GuiGetFocusOwner() is { } focus && page.IsAncestorOf(focus), where + "nothing on the page has the focus");
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Concat(LayoutCheck.Problems(page, size.X).Where(p => state != "demos-long" || (!p.Contains(Long().Header.Map, StringComparison.Ordinal) && !p.Contains("WideName", StringComparison.Ordinal)))).Select(p => where + p));
        _problems.AddRange(Cut(page, state == "demos-long").Select(p => where + p));
        string all = string.Join("\n", page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text));
        Expect(!all.Contains('·', StringComparison.Ordinal), where + "a middle dot is in the text");
        if (state == "setup")
        {
            Expect(all.Contains("Modernisations", StringComparison.Ordinal) && all.Contains("Steam", StringComparison.Ordinal) && all.Contains("incomplete", StringComparison.Ordinal) && Shown(page, "Quit"), where + "the setup does not say what to do");
            var setup = (Control)page.FindChild("Setup", true, false);
            Expect(setup.GetCombinedMinimumSize().Y <= setup.Size.Y + 1f && setup.GetGlobalRect().Position.Y >= -1f && setup.GetGlobalRect().End.Y <= size.Y + 1f, where + "the setup does not fit");
            return;
        }

        foreach (string name in new[] { "TopBar", "Refresh", "Back" }) if (state != "maps-packs" || name != "Refresh") Expect(Shown(page, name), where + "missing " + name);
        var main = (Control)page.FindChild("PageMain", true, false);
        Expect(main.GetCombinedMinimumSize().X <= main.Size.X + 1f && main.GetCombinedMinimumSize().Y <= main.Size.Y + 1f, where + $"the page needs {main.GetCombinedMinimumSize()} and has {main.Size}");
        foreach (Control control in page.FindChildren("*", nameof(Control), true, false).OfType<Control>().Where(c => c.IsVisibleInTree() && c.FocusMode == Control.FocusModeEnum.All))
            Expect(control.AccessibilityName.Length > 0 || control is Godot.Button { Text.Length: > 0 }, where + $"{control.Name} has no name for a screen reader");
        Rect2 body = main.GetGlobalRect();
        Expect(Math.Abs(body.Position.X - (size.X - body.End.X)) < 3f, where + "the page is not in the middle");
        foreach (LightLibraryRow row in Rows(page).Take(1)) Expect(row.Size.X <= 1100f, where + $"a row is {row.Size.X} wide");
        CheckState(page, state, where, all);
    }

    private void CheckState(Node page, string state, string where, string all)
    {
        switch (state)
        {
            case "demos":
                Expect(Rows(page).Length == 20 && Shown(page, "MoreDemos"), where + $"{Rows(page).Length} demos, or the older ones cannot be reached");
                Expect(Actions(page) == "Watch Scoreboard Delete", where + "a saved demo offers " + Actions(page));
                foreach (string name in new[] { "Mode0", "DemoStorage", "DemoOrder", "DemoRecording", "OpenFolder", "DemoSearch", "HistoryTab" }) Expect(Shown(page, name), where + "missing " + name);
                break;
            case "demos-download":
            case "demos-long":
                Expect(Actions(page) == "Watch Keep Delete", where + "a download offers " + Actions(page));
                Expect(all.Contains("after 7 days", StringComparison.Ordinal), where + "a download does not say that it goes");
                break;
            case "demos-other-version":
                Expect(Actions(page) == "Delete" && all.Contains("game version 0.6.1", StringComparison.Ordinal), where + "a demo of another version offers " + Actions(page));
                break;
            case "demos-empty":
                Says("No demos yet", "Recent online");
                break;
            case "demos-no-match":
                Says("No demo matches", "Show all demos");
                break;
            case "demos-folder-error":
                Says("The demos folder cannot be read", "Try again");
                break;
            case "recent":
                Expect(Rows(page).Length == 12 && Actions(page) == "Watch Keep", where + $"{Rows(page).Length} online demos that offer {Actions(page)}");
                Expect(all.Contains("Page 1 of 3", StringComparison.Ordinal) && Shown(page, "NextPage") && !Shown(page, "DemoStorage"), where + "the pages are missing");
                break;
            case "recent-empty":
                Says("No recent demos", "On this PC");
                break;
            case "recent-signed-out":
                Says("Sign in to see recent rounds", "Sign in");
                break;
            case "recent-no-server":
                Says("No session server is set", "Open Play");
                break;
            case "recent-loading":
                Says("Loading recent rounds…", string.Empty);
                break;
            case "recent-failed":
                Says("Recent rounds did not load", "Try again");
                break;
            case "recent-downloading":
                Expect(Shown(page, "DownloadProgress") && all.Contains(", 3.2 MB of ", StringComparison.Ordinal), where + "the download does not show how far it is");
                Expect(Button(page, "Watch").Disabled && Button(page, "Keep").Disabled, where + "a second download can be started");
                break;
            case "maps":
                Expect(Rows(page).Length == 31 && Actions(page) == "Download", where + $"{Rows(page).Length} maps, the first offers {Actions(page)}");
                Expect(all.Contains("3 of 30 extra maps", StringComparison.Ordinal), where + "the maps are not counted");
                break;
            case "maps-running":
                Expect(Actions(page) == "Stop" && Shown(page, "RowProgress") && Shown(page, "PanelProgress") && all.Contains("12.4 / 30.5 MB", StringComparison.Ordinal), where + "a running download offers " + Actions(page));
                break;
            case "maps-failed":
                Expect(Actions(page) == "Download" && Button(page, "Download").Text == "Try again" && all.Contains("did not match its checksum", StringComparison.Ordinal), where + "a failed download offers " + Actions(page));
                break;
            case "maps-loading":
                Expect(all.Contains("Loading the list of maps…", StringComparison.Ordinal) && Rows(page).Length == 4, where + "the maps on this PC are not shown while the list loads");
                break;
            case "maps-offline":
                Expect(all.Contains("did not answer in time", StringComparison.Ordinal) && Rows(page).Length == 4, where + "the list's error is not shown");
                break;
            case "maps-no-match":
                Expect(all.Contains("No map matches.", StringComparison.Ordinal) && Shown(page, "ShowAllMaps") && !Shown(page, "MapPanel"), where + "a search without a map does not say so");
                break;
            case "maps-folders":
                Expect(Actions(page) == "OpenFolder" && all.Contains(ContentScreen.Slashes(ContentPaths.PacksFolder), StringComparison.Ordinal), where + "the folders are not shown");
                break;
            case "maps-packs":
                Expect(Rows(page).Length == 2 && Shown(page, "ImportAnimations") && all.Contains("need the same pack", StringComparison.Ordinal), where + "the animation packs are not shown");
                break;
        }

        void Says(string title, string action)
        {
            Expect(all.Contains(title, StringComparison.Ordinal) && Rows(page).Length == 0 && !Shown(page, "DemoPanel"), where + "it does not say: " + title);
            Expect(action.Length == 0 ? !Shown(page, "EmptyAction") : Shown(page, "EmptyAction") && Button(page, "EmptyAction").Text == action, where + "it does not offer: " + action);
        }
    }

    // ---- using them -------------------------------------------------------------------------------------------------

    private SmokeResult UseDemos(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "demos", new(1600, 900));
        if (_frames < SettleFrames) return SmokeResult.Running;
        Node page = tree.CurrentScene!;
        if (_frames == SettleFrames)
        {
            Expect(Focus(tree) == "Demo0", "Demos opened on " + Focus(tree));
            Press(tree, Key.Down);
            Expect(Focus(tree) == "Demo1" && Title(page) == Rows(page)[1].Title, "Down did not show the next demo");
            Press(tree, Key.Pagedown);
            Expect(Array.IndexOf(Rows(page), tree.Root.GuiGetFocusOwner()) > 3, "Page Down went to " + Focus(tree));
            Press(tree, Key.Pageup);
            Press(tree, Key.Pageup);
            var visited = new List<string>();
            for (int i = 0; i < 8; i++)
            {
                Press(tree, Key.Tab);
                visited.Add(Focus(tree));
            }

            Expect(visited.SequenceEqual(["Watch", "Back", "TabHome", "LocalTab", "Mode0", "DemoStorage", "DemoSearch", "Demo0"]), "Tab went " + string.Join(", ", visited));
            // The arrow keys alone reach the switches, the search and the actions.
            Press(tree, Key.Left);
            Expect(Within(tree, page, "DemoNav"), "Left did not reach the filters: " + Focus(tree));
            Rows(page)[0].GrabFocus();
            Press(tree, Key.Right);
            Expect(Within(tree, page, "DemoPanel"), "Right did not reach the actions: " + Focus(tree));
            Press(tree, Key.Left);
            Expect(Focus(tree) == "Demo0", "Left did not go back to the demo: " + Focus(tree));

            Press(page, "MoreDemos");
            Expect(Rows(page).Length == 24 && !Shown(page, "MoreDemos"), $"Show more demos showed {Rows(page).Length}");
            Expect(!Shown(page, "ClearFilters"), "Show all is offered without a filter");
            string newest = Rows(page)[0].Key;
            Press(page, "DemoOrder");
            Expect(Rows(page)[0].Key != newest, "the order did not change");
            Press(page, "DemoStorage");
            Expect(Rows(page).Length > 0 && Rows(page).All(r => r.State != "Download"), "Saved shows downloads");
            Press(page, "DemoStorage");
            Expect(Rows(page).Length > 0 && Rows(page).All(r => r.State == "Download"), "Downloads shows saved demos");
            Press(page, "ClearFilters");
            Expect(Rows(page).Length == 20 && Rows(page)[0].Key == newest, "Show all did not take the filters back");
            LightValueRow hunt = page.FindChildren("Mode*", nameof(Godot.Button), true, false).OfType<LightValueRow>().First(r => r.AccessibilityName == "Disk Hunt");
            hunt.EmitSignal(BaseButton.SignalName.Pressed);
            Expect(Rows(page).Length.ToString(CultureInfo.InvariantCulture) == hunt.Value, $"Disk Hunt says {hunt.Value} and shows {Rows(page).Length}");
            Press(page, "Mode0");
            foreach (string words in new[] { "aquarius", "Player 3", "Lantern", "demo-07" })
            {
                Type(page, "DemoSearch", words);
                Expect(Rows(page).Length > 0, "the search does not find " + words);
            }

            Expect(Focus(tree) == "DemoSearch" && Rows(page).Length == 1, "the search lost the focus or found other files");
            Press(page, "ClearFilters");
            bool saves = OnlineSettings.Current.RecordDemos;
            Press(page, "DemoRecording");
            Expect(OnlineSettings.Current.RecordDemos == !saves, "Save demos did not change");
            Press(page, "DemoRecording");
            Expect(OnlineSettings.Current.RecordDemos == saves, "Save demos did not change back");

            // The files of these demos do not exist, so each action says what went wrong.
            Rows(page)[1].GrabFocus();
            Press(page, "Keep");
            Expect(Status(page).StartsWith("Could not keep the demo", StringComparison.Ordinal), "Keep did nothing: " + Status(page));
            Press(tree, Key.Enter);
            Expect(tree.CurrentScene == page && Status(page).StartsWith("Could not open the demo", StringComparison.Ordinal), "Enter did not open playback: " + Status(page));
            Rows(page)[2].GrabFocus();
            string before = Status(page);
            Press(tree, Key.Enter);
            Expect(Status(page) == before, "Enter opened a demo of another version");
            ((DemosScreen)page).ShowError(string.Empty);
            return SmokeResult.Running;
        }

        if (_frames == SettleFrames * 2)
        {
            Rows(page)[0].GrabFocus();
            Hover(tree, page);
            LightLibraryRow third = Rows(page)[3];
            Click(tree, third, twice: false);
            Expect(Title(page) == third.Title && Status(page).Length == 0, "a click did not only show the demo");
            Click(tree, third, twice: true);
            Expect(Status(page).StartsWith("Could not open", StringComparison.Ordinal), "a double-click did not open playback");
            Rows(page)[0].GrabFocus();
            Press(page, "Scoreboard");
            Expect(page.FindChild("RoundScoreboardDialog", true, false) is not null, "the scoreboard did not open");
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 3) return SmokeResult.Running;
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene == page, "Escape left the library instead of the scoreboard");
        Press(page, "HistoryTab");
        Expect(tree.CurrentScene?.FindChild("MatchSearch", true, false) is not null, "Match history did not open");
        return Go(4);
    }

    private SmokeResult UseRecent(SceneTree tree)
    {
        if (_frames == 1)
        {
            Resize(tree, new(1600, 900));
            FrontEnd.Show(tree, new DemosScreen
            {
                PreviewLocal = [],
                PreviewPages = Page,
                PreviewDownload = (_, _) => (_download = new TaskCompletionSource<string>()).Task,
            });
        }

        if (_frames < SettleFrames) return SmokeResult.Running;
        Node page = tree.CurrentScene!;
        if (_frames == SettleFrames)
        {
            Press(tree, Key.Enter);
            Expect(Rows(page).Length == 12, "the empty library does not lead to the online demos");
            string first = Rows(page)[0].Key;
            Press(page, "NextPage");
            Expect(Rows(page)[0].Key != first && Words(page).Contains("Page 2 of 3"), "the next page did not open");
            Press(page, "PreviousPage");
            Expect(Rows(page)[0].Key == first, "the page before did not open");
            Rows(page)[0].GrabFocus();
            Press(tree, Key.Enter);
            Expect(_download is not null && Shown(page, "DownloadProgress"), "Enter did not download the demo to watch it");
            _download?.SetException(new IOException("the connection was lost."));
            return SmokeResult.Running;
        }

        if (_frames == SettleFrames * 2)
        {
            Expect(!Shown(page, "DownloadProgress") && Status(page).StartsWith("Could not download the demo", StringComparison.Ordinal) && !Button(page, "Keep").Disabled, "a failed download does not say so: " + Status(page));
            Press(page, "Keep");
            _download?.SetResult(Path.Combine(Path.GetTempPath(), "openscct-no-such-file" + DemoFile.Extension));
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 3) return SmokeResult.Running;
        Expect(Status(page).StartsWith("Downloaded, but could not keep", StringComparison.Ordinal), "Keep did not try to keep the download: " + Status(page));
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene is MainMenu, "Escape did not go back to the main menu");
        return Go(5);
    }

    private SmokeResult UseMaps(SceneTree tree)
    {
        if (_frames == 1) Open(tree, "maps", new(1600, 900));
        if (_frames < SettleFrames) return SmokeResult.Running;
        Node page = tree.CurrentScene!;
        ContentScreen.LightPreview content = _content!;
        string code = OnlineMap(5).Code;
        if (_frames == SettleFrames)
        {
            Expect(Focus(tree) == "Map0", "Maps and content opened on " + Focus(tree));
            var visited = new List<string>();
            for (int i = 0; i < 8; i++)
            {
                Press(tree, Key.Tab);
                visited.Add(Focus(tree));
            }

            Expect(visited.SequenceEqual(["Download", "Back", "TabHome", "MapsPart", "Group0", "DownloadedOnly", "Search", "Map0"]), "Tab went " + string.Join(", ", visited));
            Press(tree, Key.Pagedown);
            Expect(Focus(tree) != "Map0", "Page Down stayed on the first map");
            Rows(page)[0].GrabFocus();
            Hover(tree, page);
            Press(page, "DownloadedOnly");
            Expect(Rows(page).Length == 5, $"On this PC shows {Rows(page).Length} maps");
            Press(page, "DownloadedOnly");
            var group = (LightValueRow)Button(page, "Group1");
            group.EmitSignal(BaseButton.SignalName.Pressed);
            Expect(Rows(page).Length.ToString(CultureInfo.InvariantCulture) == group.Value, $"a group says {group.Value} and shows {Rows(page).Length}");
            Press(page, "Group0");
            Type(page, "Search", code);
            Expect(Rows(page).Length == 1, "the search does not find a map's code");
            Type(page, "Search", "nobody");
            Press(page, "ShowAllMaps");
            Expect(Rows(page).Length == 31, "Show all maps did not show them");

            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 2) return SmokeResult.Running;
        if (_frames == SettleFrames * 2)
        {
            Click(tree, Rows(page)[4], twice: false);
            Expect(content.Jobs.Count == 0 && Title(page) == Rows(page)[4].Title, "a click did not only show the map");
            Row(page, code).GrabFocus();
            Press(tree, Key.Enter);
            Expect(content.Jobs.ContainsKey(code) && Actions(page) == "Stop" && Focus(tree) == Row(page, code).Name.ToString(), "Enter did not download the map");
            Expect(!content.Jobs[code].Stop.IsCancellationRequested, "the download stopped by itself");
            return SmokeResult.Running;
        }

        // A button that replaced another takes no press in its first 0.4 seconds.
        if (_frames is SettleFrames * 2 + 1 or SettleFrames * 6 + 1 or SettleFrames * 11 + 1)
        {
            if (_waitedAt != _frames) (_waitedAt, _since) = (_frames, Time.GetTicksMsec());
            if (Time.GetTicksMsec() - _since < 600)
            {
                _frames--;
                return SmokeResult.Running;
            }
        }

        if (_frames < SettleFrames * 6) return SmokeResult.Running;
        if (_frames == SettleFrames * 6)
        {
            Press(page, "Stop");
            Expect(content.Jobs[code].Stop.IsCancellationRequested, "Stop did not stop the download");
            content.Jobs[code].Error = "stopped";
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 11) return SmokeResult.Running;
        if (_frames == SettleFrames * 11)
        {
            Expect(Row(page, code).State == "Stopped" && Button(page, "Download").Text == "Try again", "a stopped download does not say so");
            content.Jobs.Remove(code);
            content.Installed.Add(Installed(OnlineMap(5)));
            content.Generation++;
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 16) return SmokeResult.Running;
        if (_frames == SettleFrames * 16)
        {
            Expect(Row(page, code).State == "On this PC" && Actions(page) == "Remove", "a finished download is not on this PC");
            Press(page, "Remove");
            Expect(content.Installed.Any(i => i.Code == code) && Confirm(page) is not null, "Remove did not ask first");
            Press(tree, Key.Escape);
            Expect(content.Installed.Any(i => i.Code == code) && tree.CurrentScene == page, "Escape did not cancel the removal");
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 17) return SmokeResult.Running;
        if (_frames == SettleFrames * 17)
        {
            Press(page, "Remove");
            Confirm(page)?.Answer(true);
            Expect(content.Installed.All(i => i.Code != code) && Row(page, code).State.Length == 0, "the map was not removed");
            Expect(Status(page).EndsWith("is removed.", StringComparison.Ordinal), "the removal was not confirmed");
            return SmokeResult.Running;
        }

        if (_frames == SettleFrames * 18) Press(page, "AnimationsPart");
        if (_frames < SettleFrames * 19) return SmokeResult.Running;
        Expect(Focus(tree) == "Pack0", "Animation packs opened on " + Focus(tree));
        Press(tree, Key.Down);
        Expect(content.Animations.Length == 0 && Focus(tree) == "Pack1", "Down went to " + Focus(tree) + " or changed the pack");
        if (Focus(tree) == "Pack1") Press(tree, Key.Enter);
        Expect(content.Animations == "quiet" && Rows(page)[1].State == "In use" && !Shown(page, "UsePack"), $"Enter on {Focus(tree)} did not use the pack: {content.Animations}, {Rows(page)[1].State}, {Actions(page)}");
        Press(page, "MapsPart");
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene is MainMenu, "Escape did not leave Maps and content");
        return Go(6);
    }

    /// <summary>Deletes recordings made for this check in a folder of their own.</summary>
    private SmokeResult DeleteDemos(SceneTree tree)
    {
        if (_frames == 1)
        {
            _folder = Path.Combine(Path.GetTempPath(), "openscct-library-light-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            Resize(tree, new(1280, 720));
            FrontEnd.Show(tree, new DemosScreen { PreviewLocal = [.. Enumerable.Range(0, 3).Select(i => (Recorded(i), false))] });
        }

        if (_frames < SettleFrames) return SmokeResult.Running;
        Node page = tree.CurrentScene!;
        LightLibraryRow[] rows = Rows(page);
        if (_frames == SettleFrames)
        {
            rows[1].GrabFocus();
            Press(page, "Delete");
            Expect(File.Exists(rows[1].Key) && Confirm(page) is { } box && box.Question.Contains(Path.GetFileName(rows[1].Key), StringComparison.Ordinal) && box.NoButton!.HasFocus(), "Delete did not ask first, or not for this file");
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 2) return SmokeResult.Running;
        if (_frames == SettleFrames * 2)
        {
            MenuPage.Shot(tree.Root, "library-light-delete");
            Press(tree, Key.Escape);
            Expect(File.Exists(rows[1].Key) && rows.Length == 3 && tree.CurrentScene == page, "Escape did not keep the demo");
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 3) return SmokeResult.Running;
        string gone = rows[1].Key, next = rows[2].Key;
        Press(page, "Delete");
        Confirm(page)?.Answer(true);
        Expect(!File.Exists(gone) && File.Exists(next) && Rows(page).Length == 2, "the demo was not deleted, or another one was");
        Expect(tree.Root.GuiGetFocusOwner() is LightLibraryRow { } focus && focus.Key == next, "the focus did not go to the next demo");
        return Finish(tree);
    }

    /// <summary>The pointer lights a row and changes nothing else.</summary>
    private void Hover(SceneTree tree, Node page)
    {
        LightLibraryRow second = Rows(page)[1];
        string before = Title(page);
        using (var moved = new InputEventMouseMotion { Relative = Vector2.One, Position = Middle(second), GlobalPosition = Middle(second) }) tree.Root.PushInput(moved);
        Expect(second.HasFocus() && Title(page) == before, "a pointer over a row changed the details");
    }

    // ---- made-up demos and maps -------------------------------------------------------------------------------------

    private static (LibraryEntry Entry, bool Cached)[] Demos()
    {
        ulong protocol = NetClasses.Create().ComputeProtocolHash();
        return
        [
            .. Enumerable.Range(0, 24).Select(i =>
            {
                var header = new DemoHeader
                {
                    Map = Maps[i % Maps.Length], GameOptions = "?GameMode=" + new[] { 0, 4, 7, 3 }[i % 4], ProtocolHash = i == 2 ? protocol ^ 1 : protocol, GameVersion = i == 2 ? "0.6.1" : "0.8.173",
                    ServerName = i % 2 == 0 ? "Lantern room" : string.Empty, StartUnixMs = DateTimeOffset.UtcNow.AddHours(-1 - (i * 20)).ToUnixTimeMilliseconds(), TickRate = 60,
                };
                var index = new DemoIndex { FirstTick = 100, LastTick = (uint)(36100 + (i * 60)) };
                foreach (int p in Enumerable.Range(1, i == 0 ? 16 : 4)) index.Players.Add(new OpenScct.Net.DemoPlayer(p, p == 1 ? "Kestrel" : "Player " + p, (byte)((p + 1) % 2)));
                if (i is 0 or 3)
                    index.Scoreboard = new RoundScoreboard { RoundId = $"{i + 1:x32}", Map = header.Map, Completed = true, Winner = 0, StartedUtc = DateTimeOffset.UtcNow, ElapsedSeconds = 600, Rows = [new ScoreboardPlayer { ParticipantId = 1, Name = "Kestrel", Kills = 2 }] };
                return (new LibraryEntry(Path.Combine(Path.GetTempPath(), $"openscct-none-demo-{i:00}{DemoFile.Extension}"), header, index, 1_200_000 + (i * 300_000)), i % 5 == 1);
            }),
        ];
    }

    private static LibraryEntry Long()
    {
        var index = new DemoIndex { FirstTick = 100, LastTick = 400_000 };
        foreach (int p in Enumerable.Range(1, 24)) index.Players.Add(new OpenScct.Net.DemoPlayer(p, "WideNameWWWWWW" + p, (byte)(p % 2)));
        return new LibraryEntry(Path.Combine(Path.GetTempPath(), "openscct-none-Aquarius_training_grounds_with_a_long_file_name_2026-12-27_20-08" + DemoFile.Extension), new DemoHeader
        {
            Map = "Aquarius training grounds with a deliberately long map title", GameOptions = "?GameMode=7", ProtocolHash = NetClasses.Create().ComputeProtocolHash(), GameVersion = "0.8.173",
            ServerName = "Community server with a deliberately long descriptive name", StartUnixMs = DateTimeOffset.UtcNow.AddDays(-400).ToUnixTimeMilliseconds(), TickRate = 60,
        }, index, 123_456_789);
    }

    private LibraryEntry Recorded(int i)
    {
        string path = Path.Combine(_folder!, $"round-{i}{DemoFile.Extension}");
        using (var writer = new DemoWriter(path, new DemoHeader
        {
            Map = Maps[i], GameOptions = "?GameMode=0", ProtocolHash = NetClasses.Create().ComputeProtocolHash(), TickRate = 60, ServerName = "Lantern room",
            StartUnixMs = DateTimeOffset.UtcNow.AddHours(-i).ToUnixTimeMilliseconds(),
        })) writer.Finish();
        (DemoHeader header, DemoIndex index) = DemoFile.ReadInfo(path);
        return new LibraryEntry(path, header, index, new FileInfo(path).Length);
    }

    private static DemoListResponse Page(int page) => new()
    {
        Page = page, PageSize = 12, Total = 30,
        Demos =
        [
            .. Enumerable.Range(0, page == 2 ? 6 : 12).Select(i => new RecentEntry
            {
                Id = 900_000_000_000_000 + (page * 100) + i, Map = Maps[(i + page) % Maps.Length], Mode = new[] { 0, 4, 7, 3 }[i % 4], ServerName = "Lantern room", GameVersion = "0.8.173",
                NetVersion = i == 3 ? "0" : MasterApi.Hex(NetClasses.Create().ComputeProtocolHash()), Size = 8_400_000 + i, DurationSeconds = 700 + i,
                Time = DateTimeOffset.UtcNow.AddHours(-1 - (i * 9) - (page * 110)), Expires = DateTimeOffset.UtcNow.AddHours(150 - (i * 12)),
                Players = [new() { Name = "Kestrel", Team = 0 }, new() { Name = "Player 2", Team = 1 }],
            }),
        ],
    };

    private static ContentMap OnlineMap(int i) => new()
    {
        Id = Group(i) + "/" + Code(i), Code = Code(i), Title = i < Maps.Length ? string.Empty : "Harbour " + (i + 1), Category = Group(i), Version = "1." + i, Modes = i % 3 == 0 ? ["Story", "DiskHunt", "Deathmatch"] : ["Story"],
        Full = new ContentDownload("https://example.invalid/map.zip", 21_000_000 + (i * 2_100_000), string.Empty),
    };

    private static string Code(int i) => i < Maps.Length ? "Smoke_" + Maps[i] : $"Harbour_{i:00}";

    private static string Group(int i) => i < 8 ? "enhanced" : i < 14 ? "recovered" : "community";

    private static InstalledContent Installed(ContentMap map) => new() { Id = map.Id, Code = map.Code, Version = map.Version, InstalledAt = DateTimeOffset.UtcNow.AddDays(-3) };

    // ---- looking ----------------------------------------------------------------------------------------------------

    private static LightLibraryRow[] Rows(Node page) => [.. page.FindChildren("*", nameof(Godot.Button), true, false).OfType<LightLibraryRow>().Where(r => r.IsVisibleInTree())];

    private static LightLibraryRow Row(Node page, string key) => Rows(page).First(r => r.Key == key);

    private static string Title(Node page) => page.FindChildren("PanelTitle", nameof(Label), true, false).OfType<Label>().First(l => l.IsVisibleInTree()).Text;

    private static string Status(Node page) => page.FindChildren("Status", nameof(Label), true, false).OfType<Label>().FirstOrDefault(l => l.IsVisibleInTree())?.Text ?? string.Empty;

    /// <summary>The names of the buttons beside the chosen line.</summary>
    private static string Actions(Node page) => string.Join(' ', page.FindChildren("*", nameof(PanelContainer), true, false).OfType<LightDetailPanel>().Where(p => p.IsVisibleInTree())
        .SelectMany(p => p.FindChildren("*", nameof(Godot.Button), true, false).OfType<LightButton>()).Where(b => b.IsVisibleInTree()).Select(b => b.Name.ToString()));

    private static ConfirmBox? Confirm(Node page) => page.GetChildren().OfType<ConfirmBox>().FirstOrDefault(b => !b.IsQueuedForDeletion());

    private static bool Within(SceneTree tree, Node page, string name) => tree.Root.GuiGetFocusOwner() is { } focus && page.FindChild(name, true, false).IsAncestorOf(focus);

    private static void Type(Node page, string field, string text)
    {
        var search = (LineEdit)page.FindChild(field, true, false);
        search.GrabFocus();
        search.Text = text;
        search.EmitSignal(LineEdit.SignalName.TextChanged, text);
    }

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

    /// <param name="wraps">Only the names that are too long on purpose may end in an ellipsis.</param>
    private static IEnumerable<string> Cut(Node page, bool wraps)
    {
        if (!wraps)
        {
            foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree()))
            {
                if (label.MaxLinesVisible > 0 && label.GetLineCount() > label.MaxLinesVisible) yield return $"'{label.Text}' needs {label.GetLineCount()} lines";
                if (label.AutowrapMode != TextServer.AutowrapMode.Off || label.TextOverrunBehavior == TextServer.OverrunBehavior.NoTrimming) continue;
                float wide = label.GetThemeFont("font").GetStringSize(label.Text, HorizontalAlignment.Left, -1f, label.GetThemeFontSize("font_size")).X;
                if (wide > label.Size.X + 1f) yield return $"'{label.Text}' is cut";
            }
        }

        foreach (LightButton button in page.FindChildren("*", nameof(Godot.Button), true, false).OfType<LightButton>().Where(b => b.IsVisibleInTree() && b.Text.Length > 0))
        {
            float needs = button.GetThemeFont("font").GetStringSize(button.Text, HorizontalAlignment.Left, -1f, button.GetThemeFontSize("font_size")).X;
            if (needs > button.Size.X + 1f) yield return $"'{button.Text}' is cut";
        }
    }

    private static string[] Words(Node page) => [.. page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text)];

    private static string Focus(SceneTree tree) => tree.Root.GuiGetFocusOwner()?.Name.ToString() ?? "nothing";

    private static Button Button(Node page, string name) => page.FindChildren(name, nameof(Godot.Button), true, false).OfType<Button>().FirstOrDefault(b => b.IsVisibleInTree())
        ?? throw new InvalidOperationException("no button " + name + " is shown");

    private static void Press(Node page, string name) => Button(page, name).EmitSignal(BaseButton.SignalName.Pressed);

    private static bool Shown(Node page, string name) => page.FindChildren(name, string.Empty, true, false).OfType<Control>().Any(c => c.IsVisibleInTree());

    private static int Lit(Node page) => page.FindChildren("*", nameof(Godot.Button), true, false).OfType<LightButton>()
        .Count(b => b.IsVisibleInTree() && b.GetThemeStylebox("normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper) +
        page.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().Count(l => l.IsVisibleInTree() && l.HasFocus());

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
