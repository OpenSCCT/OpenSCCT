using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.UI;
using OpenScct.Launcher.UI.Film;
using OpenScct.Launcher.UI.Maps;
using OpenScct.Launcher.UI.Play;

namespace OpenScct.LauncherShots;

/// <summary>What the window does, without pictures: keyboard, focus, progress and the question.</summary>
internal static class Checks
{
    private static readonly List<string> Failed = new();

    public static IReadOnlyList<string> Run()
    {
        Failed.Clear();
        foreach (Action check in new Action[] { Blades, Progress, Maps, Question, Keys, Guard, FocusLine, Film, Starts, Settings, Slide })
        {
            try { check(); }
            catch (Exception ex) when (ex is InvalidOperationException or NullReferenceException or ArgumentException) { Failed.Add($"{check.Method.Name}: {ex.Message}"); }
        }

        return Failed;
    }

    private static void That(bool right, string what) { if (!right) Failed.Add("check: " + what); }

    private static T Find<T>(Window window, Func<T, bool>? which = null) where T : Control =>
        window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible && (which is null || which(c))) ?? throw new InvalidOperationException("no " + typeof(T).Name);

    private static object? Focused(Window window) => window.FocusManager?.GetFocusedElement();

    private static string Name(object? control) => control is Control c ? AutomationProperties.GetName(c) ?? "" : "nothing";

    private static void Press(Window window, Key key, RawInputModifiers with = RawInputModifiers.None)
    {
        window.KeyPress(key, with, PhysicalKey.None, null);
        window.KeyRelease(key, with, PhysicalKey.None, null);
        Program.Settle(window);
    }

    private static void Blades()
    {
        DemoLauncher demo = Scene.Make(d => d.Phase = Phase.Update);
        LauncherWindow window = Program.Open(demo, 1180, 740);
        Find<PickButton>(window).Focus(NavigationMethod.Tab);
        Press(window, Key.Enter);
        That(demo.State.Selected == LauncherProduct.Editor, "Enter opens a closed blade");
        That(Name(Focused(window)).StartsWith("Open", StringComparison.Ordinal), $"the focus goes to the main button of the opened blade, not to {Name(Focused(window))}");
        window.CloseNow();
    }

    private static void Progress()
    {
        DemoLauncher demo = Scene.Make(d => d.Phase = Phase.Update);
        LauncherWindow window = Program.Open(demo, 1180, 740);
        Find<PlayPage>(window).FocusMain();
        Press(window, Key.Enter);
        That(demo.Phase == Phase.Downloading, "Enter starts the update");
        That(Name(Focused(window)).StartsWith("Cancel", StringComparison.Ordinal), $"the focus goes to Cancel when the work starts, not to {Name(Focused(window))}");
        StopButton stop = Find<StopButton>(window);
        List<LinkButton> links = window.GetVisualDescendants().OfType<LinkButton>().ToList();
        demo.Progress = 0.72;
        demo.Refresh();
        Program.Settle(window);
        That(ReferenceEquals(Focused(window), stop), "a progress report keeps the focus");
        That(links.SequenceEqual(window.GetVisualDescendants().OfType<LinkButton>()), "a progress report keeps the buttons");
        WorkBar bar = Find<WorkBar>(window);
        That(ControlAutomationPeer.CreatePeerForElement(bar).GetProvider<IRangeValueProvider>() is { } range && Math.Abs(range.Value - 72) < 0.01, "screen readers get the progress");
        demo.Phase = Phase.Stopping;
        demo.Refresh();
        Program.Settle(window);
        That(!Find<StopButton>(window).IsEnabled, "Cancel is off while the work stops");
        demo.Phase = Phase.UpdatePartly;
        demo.Refresh();
        Program.Settle(window);
        That(Name(Focused(window)).StartsWith("Update", StringComparison.Ordinal), $"the focus returns to the main button, not to {Name(Focused(window))}");
        window.CloseNow();
    }

    private static void Maps()
    {
        DemoLauncher demo = Scene.Make(d => d.ShowPage(LauncherPage.Maps));
        LauncherWindow window = Program.Open(demo, 1180, 740);
        MapWall wall = Find<MapWall>(window);
        int made = wall.Children.Count;
        That(made < 40, $"only the cards in sight are made, not {made}");
        wall.FocusCurrent();
        Press(window, Key.Right);
        Press(window, Key.Down);
        That(Name(Focused(window)).Contains("Boss House", StringComparison.Ordinal), $"the arrow keys walk over the cards, now at {Name(Focused(window))}");
        Press(window, Key.End);
        That(Focused(window) is MapCardView { Index: 180 } last && last.IsEffectivelyVisible, $"End goes to the last map, now at {(Focused(window) as MapCardView)?.Index}");
        ScrollViewer scroll = wall.FindAncestorOfType<ScrollViewer>()!;
        double place = scroll.Offset.Y;
        object? focus = Focused(window);
        That(place > 1000, "End scrolls down");
        demo.Maps[5].State = MapCardState.Working;
        for (int i = 1; i < 5; i++) { demo.Maps[5].Progress = i / 5.0; demo.Refresh(); Program.Settle(window); }
        That(scroll.Offset.Y == place, "progress keeps the place in the list");
        That(ReferenceEquals(focus, Focused(window)), "progress keeps the focus in the list");
        That(wall.Children.Count < 60, $"cards are used again, {wall.Children.Count} exist");
        Press(window, Key.PageUp);
        That(scroll.Offset.Y < place && Focused(window) is MapCardView, "Page Up moves the focus up");
        Press(window, Key.Home);
        That(Focused(window) is MapCardView { Index: 0 } && scroll.Offset.Y == 0, "Home goes to the first map");
        Press(window, Key.Right);
        Press(window, Key.Right);
        string code = ((MapCardView)Focused(window)!).Code;
        demo.SetMapFilter(MapFilter.Installed);
        Program.Settle(window);
        That(Focused(window) is MapCardView now && now.Code == code, "the focus stays on a map that passes the new filter");
        Press(window, Key.F, RawInputModifiers.Control);
        That(Focused(window) is TextBox, "Ctrl+F goes to the search");
        window.KeyTextInput("dawn");
        Program.Settle(window);
        That(demo.State.Maps.Cards.Count == 1, "typing searches");
        Press(window, Key.Down);
        That(Focused(window) is MapCardView, "Down goes from the search to the maps");
        demo.SetMapFilter(MapFilter.All);
        demo.SetMapSearch("");
        string far = demo.State.Maps.Cards[150].Code;
        demo.Open(new LauncherRequest(LauncherRequestKind.Map, far.ToLowerInvariant()));
        Program.Settle(window);
        That(Focused(window) is MapCardView asked && asked.Code == far && ToolTip.GetTip(asked) is string { Length: > 0 } && scroll.Offset.Y > 1000, $"a map link goes to its map, not to {Name(Focused(window))}");
        window.CloseNow();
    }

    private static void Question()
    {
        DemoLauncher demo = Scene.Make(d => d.Phase = Phase.Update);
        LauncherWindow window = Program.Open(demo, 1180, 740);
        Find<PlayPage>(window).FocusMain();
        object? before = Focused(window);
        demo.Ask(("Remove", ActionStyle.Danger), ("Keep the game", ActionStyle.Plain));
        demo.Refresh();
        Program.Settle(window);
        QuestionView view = Find<QuestionView>(window);
        That(Name(Focused(window)) == "Keep the game", $"a question about a loss starts on the safe answer, not on {Name(Focused(window))}");
        for (int i = 0; i < 7; i++)
        {
            Press(window, Key.Tab);
            That(Focused(window) is Visual at && view.IsVisualAncestorOf(at), $"Tab stays in the question, now at {Name(Focused(window))}");
        }

        Press(window, Key.Escape);
        That(demo.Answered == 1, "Escape gives the last answer");
        That(ReferenceEquals(before, Focused(window)), $"the focus returns after the question, now at {Name(Focused(window))}");
        window.CloseNow();
    }

    private static void Keys()
    {
        DemoLauncher demo = Scene.Make(d => { d.LongTexts = true; d.Phase = Phase.Ready; });
        LauncherWindow window = Program.Open(demo, 720, 480);
        var seen = new HashSet<string>();
        for (int i = 0; i < 20; i++) { Press(window, Key.Tab); seen.Add(Name(Focused(window))); }
        foreach (string name in new[] { "Play", "Maps", "Settings", "Minimise", "Close", "Website", "Play the video" })
            That(seen.Any(s => s.StartsWith(name, StringComparison.Ordinal)), $"Tab reaches {name}");
        That(seen.Any(s => s.StartsWith("OpenSCCT Editor", StringComparison.Ordinal)), "Tab reaches the closed blade");
        Press(window, Key.D3, RawInputModifiers.Control);
        That(demo.State.Page == LauncherPage.News, "Ctrl+3 opens What's new");
        ScrollViewer page = Find<ScrollViewer>(window);
        Press(window, Key.PageDown);
        That(page.Offset.Y > 0, "Page Down scrolls the notes");
        window.CloseNow();
    }

    private static void Guard()
    {
        PushButton.GuardMilliseconds = 60_000;
        DemoLauncher demo = Scene.Make(d => d.Phase = Phase.Downloading);
        LauncherWindow window = Program.Open(demo, 720, 480);
        StopButton stop = Find<StopButton>(window);
        Point place = stop.TranslatePoint(new Point(stop.Bounds.Width / 2, stop.Bounds.Height / 2), window)!.Value;
        for (int i = 0; i < 2; i++)
        {
            window.MouseDown(place, MouseButton.Left);
            window.MouseUp(place, MouseButton.Left);
            Program.Settle(window);
        }

        That(demo.Phase == Phase.UpdatePartly, $"a second click on Cancel starts nothing, now {demo.Phase}");
        PushButton.GuardMilliseconds = 0;
        window.CloseNow();
    }

    /// <summary>The focus line is for the keyboard. After a click it stays away, also on the Cancel that takes the place of Update.</summary>
    private static void FocusLine()
    {
        foreach (bool mouse in new[] { true, false })
        {
            DemoLauncher demo = Scene.Make(d => d.Phase = Phase.Update);
            LauncherWindow window = Program.Open(demo, 1180, 740);
            PushButton main = Find<PushButton>(window, b => AutomationProperties.GetName(b)?.StartsWith("Update", StringComparison.Ordinal) == true);
            if (mouse)
            {
                Point place = main.TranslatePoint(new Point(main.Bounds.Width / 2, main.Bounds.Height / 2), window)!.Value;
                window.MouseDown(place, MouseButton.Left);
                window.MouseUp(place, MouseButton.Left);
            }
            else
            {
                Press(window, Key.Tab);
                main.Focus(NavigationMethod.Tab);
                Press(window, Key.Enter);
            }

            demo.Phase = Phase.Downloading;
            demo.Refresh();
            Program.Settle(window);
            StopButton cancel = Find<StopButton>(window, b => b.IsEffectivelyVisible);
            That(ReferenceEquals(cancel, Focused(window)), "Cancel takes the focus of Update");
            That(cancel.KeyboardFocus == !mouse, mouse ? "no focus line after a click" : "a focus line after the keyboard");
            window.CloseNow();
        }
    }

    private static void Film()
    {
        DemoLauncher demo = Scene.Make(d => d.Phase = Phase.Ready);
        Motion.Forced = false;
        LauncherWindow window = Program.Open(demo, 1180, 740);
        FilmView film = Find<FilmView>(window);
        That(film.Playing, "the film plays");
        window.WindowState = WindowState.Minimized;
        That(!film.Playing, "the film stands still while the window is minimised");
        window.WindowState = WindowState.Normal;
        That(film.Playing, "the film goes on afterwards");
        demo.Phase = Phase.Running;
        demo.Refresh();
        That(!film.Playing, "the film stands still while the game runs");
        window.CloseNow();
        Motion.Forced = true;
        demo.Phase = Phase.Ready;
        demo.Refresh();
        window = Program.Open(demo, 1180, 740);
        film = Find<FilmView>(window);
        That(!film.Playing, "the film starts paused with less movement asked for");
        PushButton button = Find<PushButton>(window, b => AutomationProperties.GetName(b) == "Play the video");
        button.Focus(NavigationMethod.Tab);
        Press(window, Key.Enter);
        That(film.Playing && demo.State.FilmPlaying, "the player can start it all the same");
        window.CloseNow();
    }

    private static void Starts()
    {
        DemoLauncher demo = Scene.Make(_ => { });
        LauncherWindow window = Program.Open(demo, 1180, 740);
        Program.Settle(window);
        That(demo.Started == 1, $"the launcher starts once, not {demo.Started} times");
        window.CloseNow();
    }

    private static void Settings()
    {
        DemoLauncher demo = Scene.Make(d => d.ShowPage(LauncherPage.Settings));
        LauncherWindow window = Program.Open(demo, 1180, 740);
        Switch first = Find<Switch>(window, s => AutomationProperties.GetName(s) == "OpenSCCT Unreal");
        first.Focus(NavigationMethod.Tab);
        Press(window, Key.Space);
        That(demo.Extra.Contains(LauncherProduct.Unreal) && first.IsChecked == true, "Space flips a switch");
        That(ReferenceEquals(first, Focused(window)), "the switch keeps the focus");
        Press(window, Key.Space);
        That(!demo.Extra.Contains(LauncherProduct.Unreal), "Space flips it back, also with two rows of one name");
        window.CloseNow();
    }

    private static void Slide()
    {
        Motion.Forced = false;
        DemoLauncher demo = Scene.Make(d => d.Phase = Phase.Ready);
        LauncherWindow window = Program.Open(demo, 1180, 740);
        BladeView editor = Find<BladeView>(window, b => b.Product == LauncherProduct.Editor);
        double before = editor.Bounds.Width;
        demo.SelectProduct(LauncherProduct.Editor);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var widths = new List<double>();
        while (clock.ElapsedMilliseconds < 420)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (widths.Count == 0 || widths[^1] != editor.Bounds.Width) widths.Add(editor.Bounds.Width);
            System.Threading.Thread.Sleep(5);
        }

        That(before == 190 && widths[^1] == 986, $"a blade slides open from 190 to 986, not from {before} to {widths[^1]}");
        That(widths.Count > 2 && widths.SequenceEqual(widths.Order()), $"it slides one way, in {widths.Count} steps");
        window.CloseNow();
        Motion.Forced = true;
    }
}
