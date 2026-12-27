using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// The "In the light" Options: every page from 800×600 to 5120×1440, every setting of the other look with the same choices,
/// then the keys, the mouse, a changed key with its questions, the brightness test and leaving with unsaved changes.
/// </summary>
public sealed class OptionsLightSmoke : SmokeTest
{
    public const string TestName = "options-light";

    private const int SettleFrames = 9;

    private static readonly Vector2I[] Sizes = LightSizes.All;

    private readonly List<string> _problems = [];
    private readonly List<(int Tab, int Section, string Name)> _pages = [];
    private Dictionary<string, string> _settings = [];
    private HashSet<string> _buttons = [];
    private UiLook _before;
    private OptionsMenu? _menu;
    private int _page, _size, _frames, _stage;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SceneTree tree = context.Tree;
        _frames++;
        switch (_stage)
        {
            case 0:
                if (!SettingsStore.Isolated) return SmokeResult.Fail("this check needs isolated settings");
                _before = UiStyle.Look;
                UiStyle.Look = UiLook.Modern;
                _menu = (OptionsMenu)FrontEnd.ShowOptions(tree);
                _settings = Settings(_menu);
                _buttons = Buttons(_menu);
                UiStyle.Look = UiLook.Light;
                Resize(tree, Sizes[0]);
                _menu = (OptionsMenu)FrontEnd.ShowOptions(tree);
                CheckNothingLost(_menu);
                // Whatever pages there are, each has its way in.
                foreach (Control tab in _menu.Tabs!.GetChildren().OfType<Control>())
                    Expect(_menu.FindChildren("Page_*", nameof(Button), true, false).OfType<LightButton>().Any(b => b.Name == "Page_" + string.Concat(tab.Name.ToString().Select(c => char.IsLetterOrDigit(c) ? c : '_'))), "no way to the page " + tab.Name);
                foreach ((Control tab, int i) in _menu.Tabs!.GetChildren().OfType<Control>().Select((t, i) => (t, i)))
                {
                    if (tab.GetNodeOrNull<TabContainer>("Sections") is { } sections)
                        _pages.AddRange(sections.GetChildren().Select((s, part) => (i, part, tab.Name + " " + s.Name)));
                    else _pages.Add((i, -1, tab.Name));
                }

                return Go(1);
            case 1:
                if (_frames == 1)
                {
                    Resize(tree, Sizes[_size]);
                    Show(_pages[_page]);
                }

                if (_frames == SettleFrames - 4)
                {
                    Rail().GrabFocus();
                    Press(tree, Key.Right);
                }

                if (_frames < SettleFrames) return SmokeResult.Running;
                CheckPage(tree, $"{Sizes[_size].X}x{Sizes[_size].Y} {_pages[_page].Name}: ", Sizes[_size]);
                MenuPage.Shot(tree.Root, $"options-light-{Sizes[_size].X}x{Sizes[_size].Y}-{_page:00}");
                if (++_page < _pages.Count) return Go(1);
                _page = 0;
                return ++_size < Sizes.Length ? Go(1) : Go(2);
            case 2:
                // An open page follows the window to a small size and back.
                if (_frames == 1)
                {
                    Resize(tree, new Vector2I(3440, 1440));
                    Show(_pages.First(p => p.Name == "Audio"));
                }

                if (_frames == SettleFrames)
                {
                    Rail().GrabFocus();
                    Press(tree, Key.Right);
                }

                if (_frames == SettleFrames * 2) Resize(tree, new Vector2I(1280, 1024));
                if (_frames == SettleFrames * 3) CheckPage(tree, "made smaller: ", new Vector2I(1280, 1024));
                if (_frames == SettleFrames * 3) Resize(tree, new Vector2I(3440, 1440));
                if (_frames < SettleFrames * 4) return SmokeResult.Running;
                CheckPage(tree, "made larger again: ", new Vector2I(3440, 1440));
                return Go(3);
            case 3:
                return Keys(tree);
            case 4:
                return Bindings(tree);
            default:
                return Leave(tree);
        }
    }

    private SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        return SmokeResult.Running;
    }

    // ---- nothing is lost ------------------------------------------------------------------------------------

    private void CheckNothingLost(OptionsMenu light)
    {
        Dictionary<string, string> now = Settings(light);
        Expect(_settings.Count > 100, $"only {_settings.Count} settings were found in the other look");
        foreach ((string key, string what) in _settings)
        {
            if (!now.TryGetValue(key, out string? there)) _problems.Add("the setting " + key + " is missing");
            else if (there != what) _problems.Add($"{key} was {what} and is {there}");
        }

        // A control that was built but lies on no page is lost too.
        foreach ((string key, Control control) in light.Controls) Expect(control.IsInsideTree() && light.IsAncestorOf(control), key + " is on no page");
        HashSet<string> buttons = Buttons(light);
        foreach (string name in _buttons.Where(n => !buttons.Contains(n))) _problems.Add("the button " + name + " is missing");
    }

    private static Dictionary<string, string> Settings(OptionsMenu menu)
    {
        var found = menu.Controls.ToDictionary(c => c.Key, c => Describe(c.Value));
        foreach (Control row in menu.FindChildren("*", nameof(Control), true, false).OfType<Control>().Where(c => c.HasMeta("options_setting")))
            found.TryAdd("row " + PageOf(row) + " " + row.GetMeta("options_setting").AsString(), "a row");
        return found;
    }

    private static string PageOf(Node row)
    {
        for (Node? n = row; n is not null; n = n.GetParent())
            if (n.HasMeta("settings_page")) return n.GetMeta("settings_page").AsString();
        return string.Empty;
    }

    private static string Describe(Control control) => control switch
    {
        OptionButton list => "a list of " + string.Join(" / ", Enumerable.Range(0, list.ItemCount).Select(list.GetItemText)) + " at " + list.Selected,
        Godot.Range range => string.Create(CultureInfo.InvariantCulture, $"a range {range.MinValue} to {range.MaxValue} by {range.Step} at {range.Value}"),
        LineEdit field => $"a field with {field.Text}, {field.MaxLength} long",
        CheckBox box => "a switch that is " + (box.ButtonPressed ? "on" : "off"),
        Button button => "a button " + button.Text,
        _ => control.GetType().Name,
    };

    private static HashSet<string> Buttons(OptionsMenu menu) =>
        [.. menu.FindChildren("*", nameof(Button), true, false).OfType<Button>().Select(b => b.Name.ToString()).Where(n => !n.StartsWith('@') && !n.StartsWith("Category", StringComparison.Ordinal) && !n.StartsWith("BindingCategory", StringComparison.Ordinal) &&
            // The other look's ways to a category and to the crosshair's picture. Here a list and the picture itself are always in sight.
            !n.StartsWith("SettingsCategory_", StringComparison.Ordinal) && !n.StartsWith("MouseAimCategory", StringComparison.Ordinal) && n != "CrosshairShowPreview")];

    // ---- the pages ------------------------------------------------------------------------------------------

    private void Show((int Tab, int Section, string Name) page)
    {
        _menu!.Tabs!.CurrentTab = page.Tab;
        if (page.Section >= 0) _menu.Tabs.GetCurrentTabControl().GetNode<TabContainer>("Sections").CurrentTab = page.Section;
    }

    private Control Shown()
    {
        Control page = _menu!.Tabs!.GetCurrentTabControl();
        return page.GetNodeOrNull<TabContainer>("Sections")?.GetCurrentTabControl() ?? page;
    }

    private LightButton Rail() => _menu!.FindChildren("Page_*", nameof(Button), true, false).OfType<LightButton>().Where(b => b.IsVisibleInTree())
        .First(b => b.GetThemeStylebox("normal") is StyleBoxFlat { BorderWidthLeft: > 0 } || b.HasFocus());

    private void CheckPage(SceneTree tree, string where, Vector2I size)
    {
        OptionsMenu menu = _menu!;
        Control[] lit = Lit(menu);
        Expect(lit.Length == 1, where + $"{lit.Length} items are lit: " + string.Join(", ", lit.Select(l => l.Name)));
        Expect(tree.Root.GuiGetFocusOwner() is { } focus && Shown().IsAncestorOf(focus), where + "Right did not go into the page, the focus is on " + Focus(tree));
        foreach (string name in new[] { "OptionsHeading", "DraftState", "Save", "SaveAndClose", "Back" }) Expect(Visible(menu, name), where + "missing " + name);
        _problems.AddRange(LayoutCheck.BoundsProblems(menu, size).Concat(LayoutCheck.Problems(menu, size.X)).Select(p => where + p));
        var main = (Control)menu.FindChild("OptionsMain", true, false);
        Vector2 needs = main.GetCombinedMinimumSize();
        Expect(needs.X <= main.Size.X + 1f && needs.Y <= main.Size.Y + 1f, where + $"the page needs {needs} and has {main.Size}");
        Rect2 at = main.GetGlobalRect();
        Expect(Math.Abs(at.Position.X - (size.X - at.End.X)) < 2f, where + "the page is not in the middle");
        foreach (PanelContainer row in menu.FindChildren("Setting_*", nameof(PanelContainer), true, false).OfType<PanelContainer>().Where(r => r.IsVisibleInTree()))
            Expect(row.Size.X is > 280f and < 1250f, where + $"{row.Name} is {row.Size.X} wide");
        foreach (Control silent in menu.FindChildren("*", nameof(Control), true, false).OfType<Control>().Where(c => c.IsVisibleInTree() && c.FocusMode == Control.FocusModeEnum.All && c is not ScrollBar &&
                     c.AccessibilityName.Length == 0 && c is not Button { Text.Length: > 0 })) _problems.Add(where + silent.GetPath() + " has no name for a screen reader");
        _problems.AddRange(Cut(menu).Select(p => where + p));
    }

    private static Control[] Lit(Node page) =>
    [
        .. page.FindChildren("*", nameof(Button), true, false).OfType<Button>().Where(b => b.IsVisibleInTree() && b is not CheckBox && b.GetThemeStylebox(b.ButtonPressed ? "pressed" : "normal") is StyleBoxFlat box && box.BgColor == UiLight.Paper),
        .. page.FindChildren("*", nameof(PanelContainer), true, false).OfType<PanelContainer>().Where(b => b.IsVisibleInTree() && b.GetThemeStylebox("panel") is StyleBoxFlat box && box.BgColor == UiLight.Paper),
        .. page.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().Where(b => b.IsVisibleInTree() && b.HasFocus() && b.GetThemeStylebox("focus") is StyleBoxFlat box && box.BgColor == UiLight.Paper),
    ];

    private static IEnumerable<string> Cut(Node page)
    {
        foreach (Label label in page.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree()))
        {
            float needs = label.GetThemeFont("font").GetStringSize(label.Text, HorizontalAlignment.Left, -1f, label.GetThemeFontSize("font_size")).X;
            if (label.AutowrapMode == TextServer.AutowrapMode.Off && needs > label.Size.X + 1f) yield return $"'{label.Text}' is cut";
            else if (label.MaxLinesVisible > 0 && label.GetLineCount() > label.MaxLinesVisible) yield return $"'{label.Text}' needs {label.GetLineCount()} lines";
            else if (label.AutowrapMode != TextServer.AutowrapMode.Off && label.GetVisibleLineCount() < label.GetLineCount()) yield return $"'{label.Text}' shows {label.GetVisibleLineCount()} of {label.GetLineCount()} lines";
        }

        foreach (Button button in page.FindChildren("*", nameof(Button), true, false).OfType<Button>().Where(b => b.IsVisibleInTree() && b.Text.Length > 0 && b is not ColorPickerButton))
        {
            float room = button.Size.X - button.GetThemeStylebox("normal").GetMinimumSize().X - (button is OptionButton ? 14f : 0f);
            float needs = button.GetThemeFont("font").GetStringSize(button.Text, HorizontalAlignment.Left, -1f, button.GetThemeFontSize("font_size")).X;
            if (button.AutowrapMode == TextServer.AutowrapMode.Off && needs > room + 1f) yield return $"{button.Name} '{button.Text}' is cut by {needs - room:0}";
        }
    }

    // ---- keys and mouse -------------------------------------------------------------------------------------

    private SmokeResult Keys(SceneTree tree)
    {
        OptionsMenu menu = _menu!;
        if (_frames == 1)
        {
            Resize(tree, new Vector2I(1280, 720));
            Show(_pages.First(p => p.Name == "Audio"));
        }

        if (_frames < SettleFrames) return SmokeResult.Running;
        if (_frames == SettleFrames)
        {
            Rail().GrabFocus();
            var visited = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                Press(tree, Key.Tab);
                visited.Add(Focus(tree));
            }

            Expect(visited[0] == "SettingsSearch" && visited[2] == "Save" && visited[3] == "Back" && visited[4] == "Page_Audio", "Tab went " + string.Join(", ", visited));

            // Every row is reached with Down, one after the other.
            Press(tree, Key.Right);
            PanelContainer[] rows = [.. Shown().FindChildren("Setting_*", nameof(PanelContainer), true, false).OfType<PanelContainer>()];
            var seen = new HashSet<PanelContainer>();
            for (int i = 0; i < rows.Length * 3; i++)
            {
                if (LitRow() is { } row) seen.Add(row);
                Press(tree, Key.Down);
            }

            Expect(seen.Count == rows.Length, $"Down reached {seen.Count} of {rows.Length} audio settings");
            Expect(LitRow() == rows[^1], "Down did not stop on the last setting");
            Press(tree, Key.Pageup);
            Expect(LitRow() is { } up && up != rows[^1] && up != rows[^2], "Page Up did not go further than one setting");

            // Left and Right change a slider, Enter goes to its number and back.
            Slider slider = Shown().FindChildren("*", nameof(Slider), true, false).OfType<Slider>().First();
            slider.GrabFocus();
            double was = slider.Value;
            Press(tree, was > slider.MinValue ? Key.Left : Key.Right);
            Expect(slider.Value != was, "Left did not change a slider");

            return SmokeResult.Running;
        }

        if (_frames == SettleFrames + 2)
        {
            Expect(((Label)menu.FindChild("DraftState", true, false)).Text == "Unsaved changes", "a changed setting is not said to be unsaved");
            Show(_pages.First(p => p.Name == "Display"));
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 3) return SmokeResult.Running;
        if (_frames == SettleFrames * 3)
        {
            // Left and Right step a list, a pointer only lights a row and a click on a name uses the row.
            OptionButton list = menu.Controls.Values.OfType<OptionButton>().First(b => Shown().IsAncestorOf(b) && b.IsVisibleInTree() && b.ItemCount > 2 && !b.Disabled);
            list.GrabFocus();
            int at = list.Selected;
            Press(tree, at > 0 ? Key.Left : Key.Right);
            Expect(list.Selected == at + (at > 0 ? -1 : 1), "Left and Right did not step a list");
            Press(tree, at > 0 ? Key.Right : Key.Left);
            Expect(list.Selected == at, "a list did not step back");

            PanelContainer row = Shown().FindChildren("Setting_*", nameof(PanelContainer), true, false).OfType<PanelContainer>()
                .First(r => r.FindChildren("*", nameof(CheckBox), true, false).OfType<CheckBox>().Any(c => !c.Disabled));
            var box = row.FindChildren("*", nameof(CheckBox), true, false).OfType<CheckBox>().First();
            ((ScrollContainer)Shown().FindChild("SettingsList", true, false)).EnsureControlVisible(row);
            _click = (row, box);
            return SmokeResult.Running;
        }

        if (_frames == SettleFrames * 3 + 3)
        {
            (PanelContainer row, CheckBox box) = _click;
            bool on = box.ButtonPressed;
            Vector2 point = row.GetGlobalTransformWithCanvas() * new Vector2(30f, row.Size.Y / 2f);
            using (var moved = new InputEventMouseMotion { Relative = Vector2.One, Position = point, GlobalPosition = point }) tree.Root.PushInput(moved);
            Expect(LitRow() == row && box.ButtonPressed == on, "a pointer over a setting did not only light it");
            Expect(box.Text == (on ? "On" : "Off"), "a switch says " + box.Text);
            Click(tree, point);
            Expect(box.ButtonPressed != on, "a click on a setting's name did not turn it over");
            Press(tree, Key.Enter);
            Expect(box.ButtonPressed == on, "Enter did not turn a switch over");

            var search = (LineEdit)Shown().FindChild("SettingsSearch", true, false);
            search.Text = "no such setting";
            search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
            Expect(Visible(Shown(), "SettingsEmpty"), "a search without a result does not say so");
            search.Text = string.Empty;
            search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
            Expect(!Visible(Shown(), "SettingsEmpty"), "the settings did not come back after a search");

            Shown().FindChildren("*", nameof(Button), true, false).OfType<Button>().First(b => b.Text.StartsWith("Brightness", StringComparison.OrdinalIgnoreCase) || b.Name.ToString().StartsWith("Brightness", StringComparison.Ordinal))
                .EmitSignal(BaseButton.SignalName.Pressed);
            return SmokeResult.Running;
        }

        if (_frames < SettleFrames * 5) return SmokeResult.Running;
        BrightnessTest? test = menu.FindChildren("*", nameof(Control), true, false).OfType<BrightnessTest>().FirstOrDefault() ?? tree.Root.FindChildren("*", nameof(Control), true, false).OfType<BrightnessTest>().FirstOrDefault();
        Expect(test is not null, "the brightness test did not open");
        if (test is not null)
        {
            MenuPage.Shot(tree.Root, "options-light-brightness");
            Expect(tree.Root.GuiGetFocusOwner() is { } focus && test.IsAncestorOf(focus), "the brightness test does not have the focus");
            _problems.AddRange(Cut(test).Select(p => "brightness test: " + p));
            Press(tree, Key.Escape);
            Expect(!GodotObject.IsInstanceValid(test) || test.IsQueuedForDeletion() || !test.IsInsideTree(), "Escape did not close the brightness test");
        }

        return Go(4);
    }

    private (PanelContainer Row, CheckBox Box) _click;

    private PanelContainer? LitRow() => Lit(_menu!).OfType<PanelContainer>().FirstOrDefault();

    // ---- a changed key --------------------------------------------------------------------------------------

    private SmokeResult Bindings(SceneTree tree)
    {
        OptionsMenu menu = _menu!;
        switch (_frames)
        {
            case 1:
                Show(_pages.First(p => p.Name == "Spy Bindings"));
                break;
            case SettleFrames:
                Slot("forward", 0).GrabFocus();
                Press(tree, Key.Enter);
                Expect(menu.Listening == "forward", "Enter on a key did not ask for a new one");
                break;
            case SettleFrames * 2:
                MenuPage.Shot(tree.Root, "options-light-capture");
                _problems.AddRange(LayoutCheck.BoundsProblems(menu, new Vector2I(1280, 720)).Select(p => "new key: " + p));
                Press(tree, Key.F13);
                Expect(menu.Listening is null && Slot("forward", 0).Text == "F13", "the new key was not taken: " + Slot("forward", 0).Text);
                Ask(tree, Key.A);
                break;
            case SettleFrames * 3:
                MenuPage.Shot(tree.Root, "options-light-conflict");
                Expect(Lit(Question()!).Length == 1 && Focus(tree) == "Cancel", "the question about a key in use opened on " + Focus(tree));
                _problems.AddRange(Cut(Question()!).Select(p => "key in use: " + p));
                Press(tree, Key.Escape);
                Expect(Question() is null && Slot("forward", 0).Text == "F13", "Escape did not keep the key");
                Ask(tree, Key.A);
                Press(tree, Key.Right);
                Press(tree, Key.Enter);
                Expect(Question() is null && Slot("forward", 0).Text == "A" && Slot("strafeleft", 0) is null or { Text: "A" }, "Share did not keep both");
                Ask(tree, Key.S);
                Answer("Swap");
                Expect(Slot("forward", 0).Text == "S", "Swap did not take the key");
                Ask(tree, Key.D);
                Answer("Replace");
                Expect(Slot("forward", 0).Text == "D", "Replace did not take the key");
                break;
            case SettleFrames * 4:
                Expect(Focus(tree).StartsWith("BindingSlot_forward", StringComparison.Ordinal), "after the question the focus is on " + Focus(tree));
                Expect(Lit(menu).Length == 1, "after the question " + Lit(menu).Length + " items are lit");
                return Go(5);
        }

        return SmokeResult.Running;

        Button Slot(string action, int slot) => (Button)Shown().FindChild($"BindingSlot_{action}_{slot}", true, false);

        LightQuestion? Question() => menu.GetChildren().OfType<LightQuestion>().FirstOrDefault(q => !q.IsQueuedForDeletion());

        void Ask(SceneTree on, Key key)
        {
            Slot("forward", 0).EmitSignal(BaseButton.SignalName.Pressed);
            Press(on, key);
            Expect(Question() is not null, key + " is in use and nothing was asked");
        }

        void Answer(string name)
        {
            if (Question()?.FindChild(name, true, false) is Button button) button.EmitSignal(BaseButton.SignalName.Pressed);
            else _problems.Add("the question has no " + name);
        }
    }

    // ---- leaving --------------------------------------------------------------------------------------------

    private SmokeResult Leave(SceneTree tree)
    {
        OptionsMenu menu = _menu!;
        switch (_frames)
        {
            case 1:
                Press(tree, Key.Escape);
                Expect(Box() is not null, "Escape with unsaved changes did not ask");
                break;
            case SettleFrames:
                MenuPage.Shot(tree.Root, "options-light-discard");
                Press(tree, Key.Escape);
                Expect(Box() is null && tree.CurrentScene == menu, "Escape on the question left the page");
                break;
            case SettleFrames * 2:
                Expect(tree.Root.GuiGetFocusOwner() is { } focus && menu.IsAncestorOf(focus), "after the question nothing has the focus");
                ((Button)menu.FindChild("Defaults", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
                Expect(Box() is not null, "Reset all did not ask");
                Box()?.YesButton!.EmitSignal(BaseButton.SignalName.Pressed);
                break;
            case SettleFrames * 3:
                Expect(tree.Root.GuiGetFocusOwner() is { } kept && menu.IsAncestorOf(kept) && Lit(menu).Length == 1, "after Reset all nothing is lit");
                ((Button)menu.FindChild("Save", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
                break;
            case SettleFrames * 4:
                Box()?.YesButton!.EmitSignal(BaseButton.SignalName.Pressed);
                break;
            case SettleFrames * 5:
                Expect(((Label)menu.FindChild("DraftState", true, false)).Text == "All changes applied", "Apply left unsaved changes");
                Press(tree, Key.Escape);
                Expect(tree.CurrentScene is MainMenu, "Escape did not go back to the main menu");
                return Overlay(tree);
        }

        return SmokeResult.Running;

        ConfirmBox? Box() => menu.FindChildren("*", nameof(Control), true, false).OfType<ConfirmBox>().FirstOrDefault(b => !b.IsQueuedForDeletion());
    }

    /// <summary>Over another page the keys stay on Options, and the page under it works again afterwards.</summary>
    private SmokeResult Overlay(SceneTree tree)
    {
        var under = new Control { Name = "Under" };
        var button = new Button { Name = "UnderButton" };
        under.AddChild(button);
        var host = new Control();
        host.AddChild(under);
        tree.Root.AddChild(host);
        bool closed = false;
        var over = new OptionsMenu { Overlay = true };
        over.Closed += () =>
        {
            closed = true;
            button.GrabFocus();
        };
        host.AddChild(over);
        Expect(under.FocusBehaviorRecursive == Control.FocusBehaviorRecursiveEnum.Disabled, "the keys reach the page under Options");
        over.Back();
        Expect(button.HasFocus(), "the page under Options does not get the focus back");
        Expect(closed, "Back did not close Options over another page");
        if (GodotObject.IsInstanceValid(over)) over.Free();
        Expect(under.FocusBehaviorRecursive != Control.FocusBehaviorRecursiveEnum.Disabled, "the page under Options stays without keys");
        host.Free();
        UiStyle.Look = _before;
        return _problems.Count == 0
            ? SmokeResult.Pass($"{_pages.Count} pages at {Sizes.Length} window sizes, all {_settings.Count} settings of the other look, keys, mouse, bindings, brightness test and questions")
            : SmokeResult.Fail(string.Join("; ", _problems.Distinct().Take(40)));
    }

    private static bool Visible(Node page, string name) => page.FindChildren(name, string.Empty, true, false).OfType<Control>().Any(c => c.IsVisibleInTree());

    private static string Focus(SceneTree tree) => tree.Root.GuiGetFocusOwner()?.Name.ToString() ?? "nothing";

    private static void Click(SceneTree tree, Vector2 at)
    {
        foreach (bool down in new[] { true, false })
        {
            using var e = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at };
            tree.Root.PushInput(e);
        }
    }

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
