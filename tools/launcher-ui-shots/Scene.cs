using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.UI;
using OpenScct.Launcher.UI.Maps;
using OpenScct.Launcher.UI.Play;

namespace OpenScct.LauncherShots;

/// <summary>One state of the window.</summary>
internal sealed record Scene(string Name, Func<DemoLauncher> Launcher, Action<LauncherWindow>? After = null, bool MayTrim = false, double Scale = 1, (int Width, int Height)[]? Sizes = null)
{
    public static IEnumerable<Scene> All()
    {
        foreach (Phase phase in Enum.GetValues<Phase>())
            yield return new("play-" + phase.ToString().ToLowerInvariant(), () => Make(d => d.Phase = phase), MayTrim: phase == Phase.Long);

        yield return new("play-progress-3", () => Make(d => { d.Phase = Phase.Downloading; d.Progress = 0.03; }));
        yield return new("play-progress-97", () => Make(d => { d.Phase = Phase.Downloading; d.Progress = 0.97; }));
        yield return new("play-hover", () => Make(d => d.Phase = Phase.Update), w => Hover<PickButton>(w));
        yield return new("play-hover-film", () => Make(d => { d.Phase = Phase.Update; d.SelectProduct(LauncherProduct.Editor); }), w => Hover<PickButton>(w));
        yield return new("play-focus", () => Make(d => d.Phase = Phase.Update), w => w.GetVisualDescendants().OfType<PickButton>().First(b => b.IsEffectivelyVisible).Focus(NavigationMethod.Tab));
        yield return new("play-focus-main", () => Make(d => d.Phase = Phase.Update), w => w.GetVisualDescendants().OfType<PlayPage>().First().FocusMain());
        yield return new("play-focus-cancel", () => Make(d => d.Phase = Phase.Downloading), w => w.GetVisualDescendants().OfType<StopButton>().First(b => b.IsEffectivelyVisible).Focus(NavigationMethod.Tab));
        yield return new("play-focus-link", () => Make(d => d.Phase = Phase.Downloading), w => w.GetVisualDescendants().OfType<LinkButton>().First(b => b.IsEffectivelyVisible).Focus(NavigationMethod.Tab));
        yield return new("play-hover-link", () => Make(d => d.Phase = Phase.Update), w => Hover<LinkButton>(w));
        yield return new("play-editor", () => Make(d => d.SelectProduct(LauncherProduct.Editor)));
        yield return new("play-paused", () => Make(d => d.SetFilmPlaying(false)));
        foreach ((string name, LauncherProduct product) in new[] { ("game", LauncherProduct.Game), ("editor", LauncherProduct.Editor), ("unreal", LauncherProduct.Unreal), ("pc", LauncherProduct.RetailPc), ("ps2", LauncherProduct.Ps2) })
            yield return new("five-" + name, () => Make(d => { Extras(d); d.Phase = Phase.Update; d.SelectProduct(product); }));
        yield return new("three", () => Make(d => { d.Extra.Add(LauncherProduct.Unreal); d.Phase = Phase.Update; }));
        yield return new("four", () => Make(d => { d.Extra.Add(LauncherProduct.Unreal); d.Extra.Add(LauncherProduct.RetailPc); d.Phase = Phase.Update; }));
        yield return new("notice-info", () => Make(d => { d.Own = Update(); d.Notice = new(Severity.Info, "Red Diamond is installed.", null, new("Close", () => { })); }));
        yield return new("notice-error", () => Make(d => { d.Phase = Phase.Update; d.Own = Update(); d.Notice = new(Severity.Error, "The game files could not be removed, because OpenSCCT is running. Close the game and try again.", new("Try again", () => { }), new("Close", () => { })); }));
        yield return new("notice-long", () => Make(d => { d.Phase = Phase.Update; d.Own = Update(); d.Notice = new(Severity.Error, string.Concat(Enumerable.Repeat("Der Zugriff auf C:\\Users\\Benutzer\\AppData\\Local\\OpenSCCT\\versions\\0.8.188\\OpenScctGame.Content.Characters.dll wurde verweigert. ", 3)), new("Erneut versuchen", () => { }), new("Schließen", () => { })); }), MayTrim: true);
        yield return new("question", () => Make(d => { d.Phase = Phase.Update; d.Ask(("Remove", ActionStyle.Danger), ("Keep the game", ActionStyle.Plain)); }));
        yield return new("question-update", () => Make(d =>
        {
            d.Phase = Phase.Update;
            d.Question = new("Update before you play?", "Version 0.8.188 is ready. Players with a newer version cannot join your session.",
                [new("Update now", () => { }, Style: ActionStyle.Primary), new("Play without updating", () => { }, "0.8.187"), new("Cancel", () => { })]);
        }));

        yield return new("maps-few", () => Make(d => { d.FewMaps = true; d.ShowPage(LauncherPage.Maps); }));
        yield return new("maps-few-hover", () => Make(d => { d.FewMaps = true; d.ShowPage(LauncherPage.Maps); }), w => Hover<MapCardView>(w));
        yield return new("maps", () => Make(d => { Work(d); d.ShowPage(LauncherPage.Maps); }));
        yield return new("maps-focus", () => Make(d => d.ShowPage(LauncherPage.Maps)), w => w.GetVisualDescendants().OfType<MapWall>().First().FocusCurrent());
        yield return new("maps-list", () => Make(d => d.ShowPage(LauncherPage.Maps)), w => w.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible).IsDropDownOpen = true);
        yield return new("maps-menu", () => Make(d => d.ShowPage(LauncherPage.Maps)), w => w.GetVisualDescendants().OfType<MapCardView>().First().RaiseEvent(new ContextRequestedEventArgs()));
        yield return new("maps-updates", () => Make(d => { d.ShowPage(LauncherPage.Maps); d.SetMapFilter(MapFilter.Updates); }));
        yield return new("maps-none", () => Make(d => { d.ShowPage(LauncherPage.Maps); d.SetMapSearch("zzz"); }));
        yield return new("maps-loading", () => Make(d => { d.MapsLoading = true; d.ShowPage(LauncherPage.Maps); }));
        yield return new("maps-message", () => Make(d => { d.MapMessage = new(Severity.Warning, "GitHub could not be reached. This list is from yesterday.", new("Try again", () => { })); d.ShowPage(LauncherPage.Maps); }));
        yield return new("maps-work", () => Make(d => { Work(d); d.MapWork = new("Downloading 3 maps", "Boss House, 11 of 38 MB, 12 MB/s", 0.31, new("Cancel", () => { })); d.ShowPage(LauncherPage.Maps); }));
        yield return new("maps-long", () => Make(d => { d.LongTexts = true; Work(d); d.ShowPage(LauncherPage.Maps); }), MayTrim: true);
        yield return new("news", () => Make(d => { d.Extra.Add(LauncherProduct.Unreal); d.ShowPage(LauncherPage.News); }));
        yield return new("news-long", () => Make(d => { d.LongTexts = true; Extras(d); d.ShowPage(LauncherPage.News); }));
        yield return new("news-loading", () => Make(d => { d.NewsLoading = true; d.ShowPage(LauncherPage.News); }));
        yield return new("news-offline", () => Make(d => { d.NewsMessage = new(Severity.Error, "GitHub could not be reached.", new("Try again", () => { })); d.ShowPage(LauncherPage.News); }));
        yield return new("settings", () => Make(d => { Extras(d); d.ShowPage(LauncherPage.Settings); }));
        yield return new("settings-long", () => Make(d => { d.LongTexts = true; Extras(d); d.ShowPage(LauncherPage.Settings); }), MayTrim: true);

        // The same size in points at other scalings, and a large screen without scaling.
        foreach (double scale in new[] { 1.25, 1.5, 2 })
        {
            yield return new("play-update", () => Make(d => d.Phase = Phase.Update), Scale: scale, Sizes: [(1180, 740)]);
            yield return new("five-editor", () => Make(d => { Extras(d); d.SelectProduct(LauncherProduct.Editor); }), Scale: scale, Sizes: [(720, 480)]);
        }

        yield return new("maps", () => Make(d => d.ShowPage(LauncherPage.Maps)), Scale: 1.5, Sizes: [(1180, 740)]);
        yield return new("play-update", () => Make(d => d.Phase = Phase.Update), Sizes: [(3840, 2160)]);
        yield return new("maps", () => Make(d => d.ShowPage(LauncherPage.Maps)), Sizes: [(3840, 2160)]);
    }

    public static DemoLauncher Make(Action<DemoLauncher> set)
    {
        var launcher = new DemoLauncher();
        set(launcher);
        launcher.Refresh();
        return launcher;
    }

    public static void Hover<T>(Window window) where T : Control
    {
        Control target = window.GetVisualDescendants().OfType<T>().First(c => c.IsEffectivelyVisible);
        window.MouseMove(target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value);
    }

    private static void Extras(DemoLauncher demo) => demo.Extra.UnionWith([LauncherProduct.Unreal, LauncherProduct.RetailPc, LauncherProduct.Ps2]);

    private static void Work(DemoLauncher demo)
    {
        demo.Maps[1].State = MapCardState.Waiting;
        demo.Maps[3].State = MapCardState.Failed;
        demo.Maps[5].State = MapCardState.Working;
        demo.Maps[5].Progress = 0.31;
    }

    private static LauncherOwnState Update() => new("0.9.28", "Launcher 0.9.29 is ready", new("Restart to finish", () => { }, Style: ActionStyle.Primary));
}
