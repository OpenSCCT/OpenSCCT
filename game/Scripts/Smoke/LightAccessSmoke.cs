using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>light-access</c>: the settings of the Accessibility page on the light pages. Every page opens with blue and orange
/// sides and the largest text. The text has to be larger than without the setting on every screen, 4K included. Nothing may
/// keep the original side colours or be cut off, and everything that takes the focus needs a name for a screen reader.
/// </summary>
internal sealed class LightAccessSmoke : SmokeTest
{
    public const string TestName = "light-access";

    private static readonly Vector2I[] Sizes = [new(1920, 1080), new(1366, 768), new(1280, 1024), new(3440, 1440), new(3840, 2160)];

    /// <summary>The original side colours: on the page, on the lit item and on the HUD.</summary>
    private static readonly Color[] Originals = [new("8fe3a8"), new("ffb454"), new("1b6b38"), new("8a4b00"), Hud.HudK.SpyColour, Hud.HudK.MercColour];

    internal static readonly (string Name, Action<SceneTree> Open)[] Pages =
    [
        ("menu", t => FrontEnd.ShowMainMenu(t)),
        ("play", t => FrontEnd.ShowServerBrowser(t)),
        ("create", t => FrontEnd.ShowHost(t, fromSessions: true)),
        ("armoury", t => FrontEnd.ShowArmoury(t)),
        ("career", t => FrontEnd.Show(t, new StatsScreen { PreviewMatches = HistoryLightSmoke.Matches() })),
        ("achievements", t => FrontEnd.ShowAchievements(t)),
        ("history", t => FrontEnd.Show(t, new DemosScreen { StartWithHistory = true, PreviewHistory = HistoryLightSmoke.Matches(), PreviewLocal = [] })),
        ("results", t => FrontEnd.ShowResults(t, ResultsLightSmoke.PlainResult()).SkipBanner()),
        ("account", t => FrontEnd.Show(t, AccountLightSmoke.Account("signed-in"))),
        ("news", t => FrontEnd.Show(t, new DashboardDetailsScreen())),
        ("help", t => FrontEnd.Show(t, new HelpFeedbackScreen())),
        ("options", t => FrontEnd.ShowOptions(t)),
        ("training", t => FrontEnd.Show(t, new TutorialsScreen())),
        ("tips", t => FrontEnd.Show(t, new TipsScreen())),
        ("gadgets", t => FrontEnd.Show(t, new GadgetDetailsScreen())),
        ("hud", t => FrontEnd.Show(t, new HudLegendScreen())),
        ("visit", t => FrontEnd.Show(t, new VisitMapScreen())),
        ("demos", t => FrontEnd.ShowDemos(t)),
        ("maps", t => FrontEnd.ShowContent(t)),
        ("address", t => FrontEnd.Show(t, new JoinWithIpScreen())),
        ("loading", t => FrontEnd.Show(t, new LoadingScreen { Map = "AQU03", Merc = true })),
    ];

    private readonly List<string> _problems = [];
    private readonly HashSet<string> _nameless = [];
    private UiLook _before;
    private int _page, _size, _frames;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        SceneTree tree = context.Tree;
        if (_frames++ == 0)
        {
            if (_page == 0 && _size == 0) _before = UiStyle.Look;
            UiStyle.Look = UiLook.Light;
            if (DisplayServer.GetName() != "headless") DisplayServer.WindowSetSize(Sizes[_size]);
            tree.Root.Size = Sizes[_size];
            AccessibilityView.Apply(new AccessibilitySettings { TeamColours = AccessibilitySettings.BlueOrange, TextSize = 150 });
            MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
            Pages[_page].Open(tree);
        }

        if (_frames < 10) return SmokeResult.Running;
        Check(tree);
        MenuPage.Shot(tree.Root, $"light-access-{Pages[_page].Name}-{Sizes[_size].X}x{Sizes[_size].Y}");
        _frames = 0;
        if (++_page < Pages.Length) return SmokeResult.Running;
        _page = 0;
        if (++_size < Sizes.Length) return SmokeResult.Running;

        UiStyle.Look = _before;
        AccessibilityView.Apply(new AccessibilitySettings());
        MenuDashboardService.Get(tree).SetPreview(null);
        _problems.AddRange(_nameless.Select(n => "no name for a screen reader: " + n));
        return _problems.Count == 0
            ? SmokeResult.Pass($"{Pages.Length} pages at {Sizes.Length} window sizes with blue and orange sides and the largest text")
            : SmokeResult.Fail($"{_problems.Count}: " + string.Join("; ", _problems.Take(20)));
    }

    private void Check(SceneTree tree)
    {
        string where = $"{Pages[_page].Name} {Sizes[_size].X}x{Sizes[_size].Y}: ";
        var page = (Control)tree.CurrentScene;
        Vector2 room = tree.Root.GetVisibleRect().Size;
        // How large the page is drawn, against how large it is drawn at 100%.
        float plain = Math.Max(1f, Math.Min(Sizes[_size].X / 1600f, Sizes[_size].Y / 900f));
        float most = Math.Min(Sizes[_size].X / 1152f, Sizes[_size].Y / 648f);
        float wanted = Math.Max(plain, Math.Min(plain * 1.5f, most));
        float drawn = page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.GetGlobalTransform().Scale.X).DefaultIfEmpty().Max() * tree.Root.ContentScaleFactor;
        if (MathF.Abs(drawn - wanted) > 0.02f) _problems.Add($"{where}the page is drawn {drawn:0.00} times as large, not {wanted:0.00}");
        // A map's name on its tile and long invented names may end in an ellipsis. Everything else has to fit.
        string[] tiles = [.. page.FindChildren("*", nameof(Control), true, false).OfType<LightMapTile>().SelectMany(t => t.FindChildren("*", nameof(Label), true, false).OfType<Label>()).Select(l => $"'{l.Text}'")];
        _problems.AddRange(LayoutCheck.BoundsProblems(page, room).Concat(LayoutCheck.Problems(page, room.X)).Where(p => !p.Contains("long", StringComparison.Ordinal) && !tiles.Any(p.Contains)).Select(p => where + p));
        foreach (Control control in page.FindChildren("*", nameof(Control), true, false).OfType<Control>().Where(c => c.IsVisibleInTree()))
        {
            if (control is Label { Text.Length: > 0 } label && Originals.Any(o => Near(label.GetThemeColor("font_color"), o)))
                _problems.Add($"{where}'{label.Text}' keeps an original side colour");
            if (control.FocusMode == Control.FocusModeEnum.None || control is ScrollBar or ScrollContainer) continue;
            bool named = control.AccessibilityName.Length > 0 || control is Button { Text.Length: > 0 } and not OptionButton || AccessibilityRuntime.NameOf(control).Length > 0;
            if (!named) _nameless.Add($"{Pages[_page].Name}/{control.Name} ({control.GetType().Name})");
        }
    }

    private static bool Near(Color a, Color b) => MathF.Abs(a.R - b.R) + MathF.Abs(a.G - b.G) + MathF.Abs(a.B - b.B) < 0.02f;
}
