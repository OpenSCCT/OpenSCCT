using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Game.GameFlow;
using OpenScctGame.Online;
using OpenScctGame.Play.Session;
using OpenScctGame.Tutorials;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// The "In the light" Learn pages on every kind of screen from 800x600 to 5120x1440: training, tips, gadgets, the HUD, the
/// keys and Visit a map, also without the menu content. Then every tip, gadget, HUD part and key, the sides, the keys, the
/// mouse, the progress and the start of a visit.
/// </summary>
public sealed class LearnLightSmoke : SmokeTest
{
    public const string TestName = "learn-light";

    private const int SettleFrames = 10;

    private static readonly Vector2I[] Sizes = LightSizes.All;

    /// <summary>A live resize: ultrawide, nearly square and back.</summary>
    private static readonly Vector2I Wide = new(3440, 1440), Square = new(1280, 1024);

    private static readonly (string Name, Func<MenuPage> Create)[] Pages =
    [
        ("training", static () => new TutorialsScreen()),
        ("training-merc", static () => new TutorialMapsScreen { Team = 1 }),
        ("tips", static () => new TipsScreen()),
        ("tips-merc", static () => new TipsScreen { Team = 1, Tip = 5 }),
        ("gadgets", static () => new GadgetDetailsScreen()),
        ("gadgets-merc", static () => new GadgetDetailsScreen { Team = 1, Gadget = 5 }),
        ("hud", static () => new HudLegendScreen { Page = HudLegendPage.SpyHud }),
        ("hud-merc", static () => new HudLegendScreen { Page = HudLegendPage.MercHud }),
        ("keys", static () => new HudLegendScreen { Page = HudLegendPage.Keyboard1 }),
        ("keys-merc", static () => new HudLegendScreen { Page = HudLegendPage.Keyboard2 }),
        ("visit", static () => new VisitMapScreen()),
        ("tips-empty", static () => new TipsScreen { PreviewEmpty = true }),
        ("gadgets-empty", static () => new GadgetDetailsScreen { PreviewEmpty = true }),
        ("hud-empty", static () => new HudLegendScreen { PreviewEmpty = true }),
        ("visit-empty", static () => new VisitMapScreen { PreviewEmpty = true }),
    ];

    private readonly List<string> _problems = [];
    private UiLook _before;
    private int _page, _size, _frames, _stage, _at, _step;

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
                TutorialProfile.Current.MarkTutoAsDone(0, 0);
                TutorialProfile.Current.MarkTutoAsDone(1, 0);
                return Go(1);
            case 1:
                if (_frames == 1) Open(tree, _page, Sizes[_size]);
                if (_frames < SettleFrames) return SmokeResult.Running;
                CheckPage(tree, $"{Sizes[_size].X}x{Sizes[_size].Y} {Pages[_page].Name}: ", Sizes[_size]);
                MenuPage.Shot(tree.Root, $"learn-light-{Pages[_page].Name}-{Sizes[_size].X}x{Sizes[_size].Y}");
                if (++_page < Pages.Length) return Go(1);
                _page = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                return Resized(tree);
            case 3:
                return Everything(tree);
            case 4:
                return Keys(tree);
            default:
                return Start(tree);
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
        LightLearn.Team = 0;
        MenuDashboardService.Get(tree).SetPreview(null);
        return _problems.Count == 0
            ? SmokeResult.Pass($"{Pages.Length} pages at {Sizes.Length} window sizes and resized, every tip, gadget, HUD part and key, the sides, keys, mouse and a visit")
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(16)));
    }

    private static void Open(SceneTree tree, int page, Vector2I size)
    {
        Resize(tree, size);
        MenuDashboardService.Get(tree).SetPreview(MenuLightSmoke.Preview("waiting"));
        FrontEnd.Show(tree, Pages[page].Create());
    }

    private void CheckPage(SceneTree tree, string where, Vector2I size)
    {
        Node page = tree.CurrentScene!;
        Expect(Lit(page) == 1, where + $"{Lit(page)} items are lit");
        Expect(tree.Root.GuiGetFocusOwner() is { } focus && page.IsAncestorOf(focus), where + "nothing on the page has the focus");
        foreach (string name in new[] { "TopBar", "LearnTraining", "LearnTips", "LearnGadgets", "LearnHud", "LearnVisit", "PanelTitle", "Back" }) Expect(Shown(page, name), where + "missing " + name);
        _problems.AddRange(LayoutCheck.BoundsProblems(page, size).Select(p => where + p));
        string[] titles = [.. page.FindChildren("Map_*", nameof(Button), true, false).OfType<LightMapTile>().Select(t => $"'{t.Title}'")];
        _problems.AddRange(LayoutCheck.Problems(page, size.X).Where(p => !titles.Any(t => p.StartsWith(t, StringComparison.Ordinal))).Select(p => where + p));
        var main = (Control)page.FindChild("LearnMain", true, false);
        Expect(main.GetCombinedMinimumSize().X <= main.Size.X + 1f && main.GetCombinedMinimumSize().Y <= main.Size.Y + 1f,
            where + $"the page needs {main.GetCombinedMinimumSize()} and has {main.Size}");
        Rect2 room = main.GetGlobalRect();
        Expect(Mathf.Abs(room.Position.X + room.End.X - size.X) < 3f, where + "the page is not in the middle");
        _problems.AddRange(Cut(page).Select(p => where + p));
        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree() && l.AutowrapMode != TextServer.AutowrapMode.Off && l.GetLineCount() > 1))
            Expect((float)label.GetTotalCharacterCount() / label.GetLineCount() <= 92f, where + $"'{label.Text}' has lines of {label.GetTotalCharacterCount() / label.GetLineCount()} letters");
    }

    /// <summary>Every page follows the window from ultrawide to nearly square and back.</summary>
    private SmokeResult Resized(SceneTree tree)
    {
        if (_frames == 1) Open(tree, _page, Wide);
        if (_frames == SettleFrames) Resize(tree, Square);
        if (_frames == SettleFrames * 2)
        {
            CheckPage(tree, Pages[_page].Name + " made narrow: ", Square);
            Resize(tree, Wide);
        }

        if (_frames < SettleFrames * 3) return SmokeResult.Running;
        CheckPage(tree, Pages[_page].Name + " made wide again: ", Wide);
        if (++_page < Pages.Length) return Go(2);
        _page = 0;
        return Go(3);
    }

    /// <summary>Each item of each page is shown in turn at three sizes: its words fit, it has a picture and it is the only lit one.</summary>
    private SmokeResult Everything(SceneTree tree)
    {
        Vector2I[] sizes = [Sizes[0], Sizes[2], Sizes[6]];
        if (_frames == 1)
        {
            Open(tree, _page, sizes[_size % sizes.Length]);
            _at = 0;
        }

        if (_frames < SettleFrames) return SmokeResult.Running;
        Node page = tree.CurrentScene!;
        string where = $"{sizes[_size % sizes.Length].X}x{sizes[_size % sizes.Length].Y} {Pages[_page].Name}: ";
        LightButton[] items = Items(page);
        if (_at > 0)
        {
            LightButton item = items[_at - 1];
            string title = PanelTitle(page), text = Panel(page).Text;
            Expect(item.HasFocus() && title == item.AccessibilityName, where + $"{item.Name} shows '{title}'");
            Expect(text.Length > 20 && !text.Contains('\\', StringComparison.Ordinal), where + $"{title} says '{text}'");
            Expect(Pages[_page].Name.StartsWith("keys", StringComparison.Ordinal) || Panel(page).FindChild("Picture", true, false) is LightFigure { Picture: not null }, where + title + " has no picture");
            var main = (Control)page.FindChild("LearnMain", true, false);
            Expect(main.GetCombinedMinimumSize().Y <= main.Size.Y + 1f, where + $"{title} needs {main.GetCombinedMinimumSize().Y} and has {main.Size.Y}");
            _problems.AddRange(Cut(page).Select(p => where + p));
            if (_size % sizes.Length == 1 && !Pages[_page].Name.StartsWith("training", StringComparison.Ordinal)) MenuPage.Shot(tree.Root, $"learn-light-each-{Pages[_page].Name}-{_at:00}");
        }

        if (_at < items.Length)
        {
            items[_at++].GrabFocus();
            return SmokeResult.Running;
        }

        int wanted = Pages[_page].Name switch { "training" or "training-merc" => 10, "tips" or "tips-merc" => 9, "gadgets" or "gadgets-merc" => 8, "hud" => 11, "hud-merc" => 14, _ => 20 };
        Expect(items.Length >= wanted, where + $"{items.Length} of {wanted} items");
        do _page++;
        while (Pages[_page].Name.StartsWith("visit", StringComparison.Ordinal) && _page < Pages.Length - 1);
        if (!Pages[_page].Name.EndsWith("-empty", StringComparison.Ordinal)) return Go(3);
        _page = 0;
        return ++_size < Sizes.Length + sizes.Length ? Go(3) : Go(4);
    }

    private SmokeResult Keys(SceneTree tree)
    {
        if (_frames == 1 && _step == 0) Open(tree, 0, Sizes[6]);
        if (_frames < SettleFrames) return SmokeResult.Running;
        Action<SceneTree>[] steps = [OnTraining, OnTips, OnGadgets, OnHud, OnKeys];
        steps[_step](tree);
        return Go(++_step < steps.Length ? 4 : 5);
    }

    private void OnTraining(SceneTree tree)
    {
        Node page = tree.CurrentScene!;
        // Two lessons are done, so the third one waits.
        Expect(Focus(tree) == "Map_" + TutorialMaps.Of(0)[2], "training opened on " + Focus(tree));
        Expect(Words(page).Any(w => w.StartsWith("2 of 4 done", StringComparison.Ordinal)), "the progress is wrong");
        Expect(Words(page).Count(w => w == "Done") >= 2, "the done lessons do not say so");
        Tabs(tree, "Back", "Tutorials", "LearnTraining", "Map_" + TutorialMaps.Of(0)[2]);
        Press(tree, Key.Down);
        Expect(Focus(tree).StartsWith("Map_TME", StringComparison.Ordinal), "Down did not go to the mercenaries: " + Focus(tree));
        for (int i = 0; i < 3 && !Focus(tree).StartsWith("Lesson_", StringComparison.Ordinal); i++) Press(tree, Key.Right);
        Expect(Focus(tree).StartsWith("Lesson_", StringComparison.Ordinal), "Right did not go to the drills: " + Focus(tree));
        if (!TutorialPlay.CanPlay(tree, "TestRange"))
        {
            Press(tree, Key.Enter);
            Expect(tree.CurrentScene is ContentScreen, "a drill without its map did not lead to the content");
            Open(tree, 0, Sizes[6]);
        }

        Press(tree.CurrentScene!, "LearnTips");
    }

    private void OnTips(SceneTree tree)
    {
        Node page = tree.CurrentScene!;
        Expect(page is TipsScreen && Focus(tree) == "Tip0", "Tips did not open");
        Tabs(tree, "Back", "Tutorials", "LearnTips", "Side_0", "Tip0");
        Press(tree, Key.Down);
        Expect(PanelTitle(page) == Title(page, "Tip1"), "Down did not show the next tip");
        for (int i = 0; i < 8; i++) Press(tree, Key.Enter);
        Expect(Focus(tree) == "Tip0", "Enter did not go through the tips and back to the first: " + Focus(tree));
        var third = (Control)page.FindChild("Tip2", true, false);
        Click(tree, third);
        Expect(Focus(tree) == "Tip2" && PanelTitle(page) == Title(page, "Tip2"), "a click did not show the tip: " + Focus(tree));
        Press(page, "Side_1");
        Expect(((Label)page.FindChild("Kicker", true, false)).Text.StartsWith("Mercenary tip 1", StringComparison.Ordinal), "the mercenaries’ tips did not show");

        Press(page, "LearnGadgets");
    }

    private void OnGadgets(SceneTree tree)
    {
        Node page = tree.CurrentScene!;
        Expect(page is GadgetDetailsScreen && ((Label)page.FindChild("Kicker", true, false)).Text == "Mercenary gadget", "Gadgets did not keep the side");
        ((Control)page.FindChild("Gadget0", true, false)).GrabFocus();
        Press(tree, Key.Down);
        Expect(Focus(tree) == "Gadget4", "Down did not go to the second row: " + Focus(tree));
        Press(page, "Side_0");
        ((Control)page.FindChild("Gadget" + OpenScct.Game.Equipment.SpyCloak.LegacyGadgetOption, true, false)).GrabFocus();
        Expect(PanelTitle(page) == "Cloak" && Panel(page).Text.Contains("uses no gadget slot", StringComparison.Ordinal), "Cloak is not explained");
        Press(page, "LearnHud");
    }

    private void OnHud(SceneTree tree)
    {
        Node page = tree.CurrentScene!;
        Expect(page is HudLegendScreen { Page: HudLegendPage.SpyHud }, "the HUD did not open");
        Press(tree, Key.Down);
        Expect(((LightFigure)Panel(page).FindChild("Picture", true, false)).Part is not null, "no part of the HUD is picked out");
        Press(page, "Page_3");
        page = tree.CurrentScene!;
        Expect(page is HudLegendScreen { Page: HudLegendPage.Keyboard2 }, "the mercenaries’ keys did not open");
        Press(page, "Page_2");
    }

    private void OnKeys(SceneTree tree)
    {
        Node page = tree.CurrentScene!;
        var keyboard = (LightKeyboard)page.FindChild("Keyboard", true, false);
        Expect(keyboard.Shown.Order().SequenceEqual(["A", "D", "S", "W"]), "Move shows " + string.Join(' ', keyboard.Shown));
        foreach (LightButton line in Items(page))
        {
            line.GrabFocus();
            Expect(keyboard.Shown.All(LightKeyboard.Has), line.AccessibilityName + " has a key the keyboard does not draw");
        }

        // Learn is the last tab. The bar's own tab leads to its first part.
        Press(tree, Key.E);
        Expect(tree.CurrentScene == page, "E left the last page");
        Press(page, "Tutorials");
        Expect(tree.CurrentScene is TutorialsScreen, "the tab did not lead to Training");
        Press(tree, Key.Q);
        Expect(tree.CurrentScene is StatsScreen, "Q did not go back to Career");
        Press(tree, Key.E);
        Expect(tree.CurrentScene is TutorialsScreen, "E did not go on to Learn");
        Press(tree, Key.Escape);
        Expect(tree.CurrentScene is MainMenu, "Escape did not go back to the main menu");
    }

    /// <summary>Another map and side, then the visit itself.</summary>
    private SmokeResult Start(SceneTree tree)
    {
        if (_frames == 1) Open(tree, 10, Sizes[6]);
        if (_frames < SettleFrames) return SmokeResult.Running;
        if (tree.CurrentScene is VisitMapScreen visit)
        {
            if (_frames > SettleFrames) return _frames < 120 ? SmokeResult.Running : Finish(tree, "Start visit did nothing");
            LightMapTile[] tiles = [.. visit.FindChildren("Map_*", nameof(Button), true, false).OfType<LightMapTile>()];
            string? before = visit.Choice.Map;
            LightMapTile other = tiles.First(t => t.Map != before);
            other.GrabFocus();
            Expect(visit.Choice.Map == before, "moving over a map chose it");
            Press(tree, Key.Enter);
            Expect(visit.Choice.Map == other.Map && PanelTitle(visit) == other.Title, "Enter did not choose the map");
            Press(tree, Key.Enter);
            Expect(Focus(tree) == "Launch", "a second Enter did not go on to Start visit");
            Press(visit, "Side_1");
            Expect(visit.Choice.Side == PlaySide.Merc, "the side did not change");
            Press(visit, "Side_0");
            Press(tree, Key.Enter);
            return SmokeResult.Running;
        }

        Expect(tree.CurrentScene is LoadingScreen or OpenScctGame.Play.PlayRoot, "Start visit opened " + tree.CurrentScene?.GetType().Name);
        if (tree.CurrentScene is LoadingScreen) FrontEnd.ShowMainMenu(tree);
        return Finish(tree);
    }

    private SmokeResult Finish(SceneTree tree, string problem)
    {
        _problems.Add(problem);
        return Finish(tree);
    }

    private void Tabs(SceneTree tree, params string[] wanted)
    {
        var visited = new List<string>();
        foreach (string _ in wanted)
        {
            Press(tree, Key.Tab);
            visited.Add(Focus(tree));
        }

        Expect(visited.SequenceEqual(wanted), "Tab went " + string.Join(", ", visited));
    }

    /// <summary>What can be looked at: lessons, tips, gadgets, parts of the HUD or keys.</summary>
    private static LightButton[] Items(Node page) =>
    [
        .. page.FindChildren("*", nameof(Button), true, false).OfType<LightButton>().Where(b => b.IsVisibleInTree() &&
            (b is LightLearnTile || (b is LightValueRow && (b.Name.ToString().StartsWith("Tip", StringComparison.Ordinal) || b.Name.ToString().StartsWith("Line", StringComparison.Ordinal))))),
    ];

    private static LightLearnPanel Panel(Node page) => page.FindChildren("*", nameof(PanelContainer), true, false).OfType<LightLearnPanel>().First();

    private static string PanelTitle(Node page) => Panel(page).Title;

    private static string Title(Node page, string name) => ((LightButton)page.FindChild(name, true, false)).AccessibilityName;

    private static void Click(SceneTree tree, Control on)
    {
        Vector2 at = on.GetGlobalTransformWithCanvas() * (on.Size / 2f);
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at };
            tree.Root.PushInput(e);
        }
    }

    private static IEnumerable<string> Cut(Node page)
    {
        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree() && l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming))
        {
            float needs = label.GetThemeFont("font").GetStringSize(label.Text, HorizontalAlignment.Left, -1f, label.GetThemeFontSize("font_size")).X;
            // A long map name may end in an ellipsis on a small tile. Its tooltip has all of it.
            if (needs > label.Size.X + 1f && label.FindParent("Map_*") is not LightMapTile) yield return $"'{label.Text}' is cut";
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
