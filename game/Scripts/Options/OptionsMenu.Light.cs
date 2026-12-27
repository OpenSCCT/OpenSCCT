using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

/// <summary>
/// Options in the "In the light" look (docs/MENUS.md): the pages at the left, the settings of the chosen one in the middle
/// and what the lit setting does at the right. The pages, their controls and the draft are those of the other look.
/// </summary>
public partial class OptionsMenu
{
    /// <summary>The page of a settings list or of the bindings.</summary>
    private sealed class LightPage
    {
        public required Control Page;
        public required HBoxContainer Toolbar;
        public required LineEdit Search;
        public required BoxContainer Body;
        public required ScrollContainer List;
        public required LightHelp Help;
        public List<LightSetting> Rows = [];
        public List<Label> Sections = [];
        public BindingEditor? Editor;
        public Control? Last;

        /// <summary>Frames until the arrow keys are led along the rows again, once these have their places.</summary>
        public int Relink = 2;
    }

    private static readonly Dictionary<string, string> LightNames = new()
    {
        ["Bindings"] = "Keys and buttons",
        ["Mouse & Aim"] = "Mouse and aim",
        ["Controller Bindings"] = "Controller buttons",
        ["Controller Movement & Aim"] = "Controller tuning",
        ["Controller (Shared)"] = "Controller",
    };

    private readonly Dictionary<Control, LightPage> _lightPages = [];
    private readonly List<(LightButton Button, int Tab, int Section)> _lightRail = [];
    private readonly List<(Control Behind, FocusBehaviorRecursiveEnum Before)> _lightBehind = [];
    private const float LightWidest = 1720f;

    private bool _light, _lightPad, _lightByKey;
    private Control? _lightCanvas;
    private VBoxContainer? _lightMain, _lightRailRows;
    private HBoxContainer? _lightHead, _lightMiddle, _lightActions;
    private ScrollContainer? _lightRailScroll;
    private Label? _lightHeading;
    private LightKeys? _lightKeys;
    private PlayRowSize? _lightSize;
    private (int Tab, int Section) _lightShown = (-1, -1);
    private NodePath? _lightFocus;

    private void BuildLight()
    {
        _light = true;
        _lightPages.Clear();
        _lightRail.Clear();
        _lightSize = null;
        _lightShown = (-1, -1);
        Theme = LightSkin.Theme(compact: false);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base, MouseFilter = MouseFilterEnum.Stop };
        ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(ground);
        _lightCanvas = new Control { Name = "LightCanvas", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_lightCanvas);
        _lightMain = new VBoxContainer { Name = "OptionsMain", AnchorRight = 1f, AnchorBottom = 1f };
        _lightCanvas.AddChild(_lightMain);

        _lightHead = new HBoxContainer { Name = "OptionsHead" };
        _lightMain.AddChild(_lightHead);
        _lightHeading = UiLight.Label("OptionsHeading", "Options", 38, UiLight.Text, UiLight.Wide);
        _lightHead.AddChild(_lightHeading);
        _dirtyLabel = UiLight.Trimmed(UiLight.Label("DraftState", "All changes applied", 17, UiLight.Note));
        _dirtyLabel.HorizontalAlignment = HorizontalAlignment.Right;
        _dirtyLabel.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _lightHead.AddChild(_dirtyLabel);
        _lightActions = new HBoxContainer { Name = "Buttons", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _lightHead.AddChild(_lightActions);
        _lightActions.AddChild(new LightButton("Save", () => Save(), UiLight.Line) { Text = "Apply" });
        _lightActions.AddChild(new LightButton("SaveAndClose", SaveAndClose, UiLight.Line) { Text = "Save and close" });

        _lightMiddle = new HBoxContainer { Name = "OptionsMiddle", SizeFlagsVertical = SizeFlags.ExpandFill };
        _lightMain.AddChild(_lightMiddle);
        _lightRailRows = new VBoxContainer { Name = "PageRows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightRailScroll = new LightScroll("PageList", _lightRailRows);
        _lightMiddle.AddChild(_lightRailScroll);
        _tabs = CreateTabs();
        _tabs.AddChild(LightGeneralPage());
        _tabs.TabsVisible = false;
        _tabs.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _lightMiddle.AddChild(_tabs);
        BuildLightRail();

        _note = UiLight.Label("Note", EnhancedImportStartup.TakeResult() ?? _edit.LoadNote, 17, UiLight.Text, UiLight.Semi);
        _note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _lightMain.AddChild(_note);
        _lightKeys = new LightKeys(Back, ("Enter", "A", "Change"), ("Left / Right", "Left / Right", "Adjust"), ("Tab", "LB / RB", "Next group"));
        _lightCanvas.AddChild(_lightKeys);
        LoadLayout(_bindingSide);
        CoverBehind();
        FitLight();
        ShowLightPage();
    }

    /// <summary>What belongs to all settings together. The other look has it around its pages.</summary>
    private Control LightGeneralPage()
    {
        GridContainer g = Grid("General");
        Section(g, "Player", "The name other players see when you are not signed in.");
        PlayerRow(g);
        Section(g, "All settings");
        Button("Settings of Enhanced", "Import from Enhanced", PickEnhancedInstall, "ImportEnhanced",
            "Takes the settings, profile and key layouts of an Enhanced SCCT Versus install. Choose any folder of that install. Nothing is kept until you apply it.");
        Button("Start again", "Reset all", ConfirmDefaults, "Defaults", "Puts every page and both key layouts back to the first settings. It asks first. Nothing is kept until you apply it.");
        return CreateSettingsEditor("General", g);

        void Button(string label, string text, Action pressed, string name, string help)
        {
            g.AddChild(new Label { Text = label });
            Button button = UiStyle.MenuButton(text, pressed, name);
            button.TooltipText = help;
            g.AddChild(button);
            g.AddChild(new Control());
        }
    }

    // ---- the pages at the left ------------------------------------------------------------------------------

    private void BuildLightRail()
    {
        for (int tab = 0; tab < _tabs!.GetTabCount(); tab++)
        {
            Control page = _tabs.GetTabControl(tab);
            Color? side = page.Name == "Spy" ? UiLight.Spy : page.Name == "Mercenary" ? UiLight.Merc : null;
            Add(page.Name, tab, -1, side);
            if (LightSections(page) is not { } sections) continue;
            sections.TabsVisible = false;
            for (int section = 0; section < sections.GetTabCount(); section++) Add(sections.GetTabControl(section).Name, tab, section, null);
        }

        void Add(string name, int tab, int section, Color? side)
        {
            var button = new LightButton("Page_" + BindingNodeId((section < 0 ? string.Empty : _tabs!.GetTabControl(tab).Name + "_") + name), () => OpenLightPage(tab, section), section < 0 ? UiLight.Slate : UiLight.Base)
            {
                Text = LightNames.GetValueOrDefault(name, name), Alignment = HorizontalAlignment.Left, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            if (side is { } colour)
                button.Relit = lit =>
                {
                    Color word = lit ? colour == UiLight.Spy ? UiLight.SpyLit : UiLight.MercLit : colour;
                    foreach (string state in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" }) button.AddThemeColorOverride(state, word);
                };
            button.Relight();
            _lightRailRows!.AddChild(button);
            _lightRail.Add((button, tab, section));
        }
    }

    private static TabContainer? LightSections(Control page) => page.GetNodeOrNull<TabContainer>("Sections");

    private void OpenLightPage(int tab, int section)
    {
        _tabs!.CurrentTab = tab;
        if (section >= 0) LightSections(_tabs.GetTabControl(tab))!.CurrentTab = section;
        ShowLightPage();
    }

    /// <summary>The rail follows the page that shows, whoever chose it.</summary>
    private void ShowLightPage()
    {
        int tab = _tabs!.CurrentTab, section = LightSections(_tabs.GetTabControl(tab))?.CurrentTab ?? -1;
        if (_lightShown == (tab, section)) return;
        _lightShown = (tab, section);
        foreach ((LightButton button, int of, int part) in _lightRail)
        {
            button.Visible = part < 0 || of == tab;
            button.Mark((of, part) == _lightShown ? LightEdge.Left : LightEdge.None);
        }

        if (CurrentLightPage() is { } page) page.Relink = 2;
    }

    private LightButton LightRailCurrent => _lightRail.First(r => (r.Tab, r.Section) == _lightShown).Button;

    private Control LightShownControl()
    {
        Control page = _tabs!.GetCurrentTabControl();
        return LightSections(page)?.GetCurrentTabControl() ?? page;
    }

    private LightPage? CurrentLightPage()
    {
        Control shown = LightShownControl();
        return _lightPages.Values.FirstOrDefault(p => p.Page == shown || shown.IsAncestorOf(p.Page));
    }

    // ---- focus and keys -------------------------------------------------------------------------------------

    /// <summary>The arrow keys must not reach the page behind an overlay.</summary>
    private void CoverBehind()
    {
        if (!Overlay || _lightBehind.Count > 0 || GetParent() is not Control parent) return;
        foreach (Control behind in parent.GetChildren().OfType<Control>().Where(c => c != this))
        {
            _lightBehind.Add((behind, behind.FocusBehaviorRecursive));
            behind.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        }
    }

    private void ReleaseLight()
    {
        foreach ((Control behind, FocusBehaviorRecursiveEnum before) in _lightBehind)
            if (IsInstanceValid(behind)) behind.FocusBehaviorRecursive = before;
        _lightBehind.Clear();
    }

    private void ProcessLight()
    {
        if (!_light || _lightCanvas is null) return;
        FitLight();
        ShowLightPage();
        _lightKeys!.ShowKeys(_lightPad && SettingsStore.Current.Pad.Enabled);
        if (CurrentLightPage() is { } page)
        {
            foreach (LightSetting row in page.Rows) row.Sync();
            if (page.Editor is { } editor) page.Help.Title.Text = editor.Entries.FirstOrDefault(e => e.Id == editor.View.Selected)?.Label ?? string.Empty;
            if (page.Relink > 0 && --page.Relink == 0) LinkLight(page);
        }

        KeepLightFocus();
    }

    /// <summary>A rebuilt page gives the focus back to what had it.</summary>
    private void KeepLightFocus()
    {
        if (!IsVisibleInTree()) return;
        if (GetViewport().GuiGetFocusOwner() is { } focus)
        {
            if (!_lightCanvas!.IsAncestorOf(focus)) return;
            _lightFocus = _lightCanvas.GetPathTo(focus);
            if (CurrentLightPage() is { } page && page.List.IsAncestorOf(focus)) page.Last = focus;
            return;
        }

        if (_dialogOpen || GetChildren().Any(c => c is Control or Window && c.Name != "Ground" && c != _lightCanvas && !c.IsQueuedForDeletion())) return;
        if (_lightFocus is { } path && _lightCanvas!.GetNodeOrNull(path) is Control last && last.IsVisibleInTree() && last.FocusMode == FocusModeEnum.All) last.GrabFocus();
        else LightRailCurrent.GrabFocus();
    }

    /// <summary>What Up and Down go through on a page, line by line.</summary>
    private static List<Control[]> LightLines(LightPage page)
    {
        if (page.Editor is null) return [.. page.Rows.Where(r => r.Panel.Visible).SelectMany(r => r.Lines())];
        return
        [
            .. page.Editor.Rows.GetChildren().OfType<HBoxContainer>()
                .Select(row => row.GetChildren().OfType<Control>().Where(c => c.FocusMode == FocusModeEnum.All && c.IsVisibleInTree()).ToArray()).Where(line => line.Length > 0),
        ];
    }

    private static Control Closest(Control[] line, Control from) =>
        line.MinBy(c => Math.Abs(c.GetGlobalRect().GetCenter().X - from.GetGlobalRect().GetCenter().X))!;

    private static void LinkLight(LightPage page)
    {
        List<Control[]> lines = LightLines(page);
        for (int i = 0; i < lines.Count; i++)
        {
            foreach (Control control in lines[i])
            {
                control.FocusNeighborTop = control.GetPathTo(i > 0 ? Closest(lines[i - 1], control) : page.Search);
                control.FocusNeighborBottom = control.GetPathTo(i + 1 < lines.Count ? Closest(lines[i + 1], control) : control);
            }
        }

        if (lines.Count == 0) return;
        foreach (Control tool in page.Toolbar.GetChildren().OfType<Control>().Where(c => c.FocusMode == FocusModeEnum.All)) tool.FocusNeighborBottom = tool.GetPathTo(lines[0][0]);
    }

    /// <summary>Where a page's list is entered: what was used there last, else its first row.</summary>
    private Control? LightEntry()
    {
        if (LightShownControl() is HudEditorPanel hud) return hud.LightGroups().First().Entry;
        if (CurrentLightPage() is not { } page) return null;
        if (page.Last is { } last && IsInstanceValid(last) && last.IsVisibleInTree() && last.FocusMode == FocusModeEnum.All) return last;
        Control[]? first = LightLines(page).FirstOrDefault();
        // An action's first key rather than its name.
        return first is null ? page.Search : page.Editor is null ? first[0] : first.FirstOrDefault(c => c.Name.ToString().StartsWith("BindingSlot_", StringComparison.Ordinal)) ?? first[0];
    }

    private IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        yield return (LightRailCurrent, [_lightRailScroll!]);
        if (LightShownControl() is HudEditorPanel hud)
        {
            foreach (var group in hud.LightGroups()) yield return group;
        }
        else if (CurrentLightPage() is { } page)
        {
            yield return (page.Search, [page.Toolbar]);
            if (LightEntry() is { } entry && entry != page.Search) yield return (entry, [page.List]);
        }

        yield return (_lightActions!.GetChild<Control>(0), [_lightActions]);
        yield return (_lightKeys!.BackButton, [_lightKeys]);
    }

    private void LightInput(InputEvent input)
    {
        if (!_light || !IsVisibleInTree() || IsQueuedForDeletion()) return;
        _lightPad = LightTopBar.FromPad(input, _lightPad);
        if (input is InputEventMouse) _lightByKey = false;
        if (input is not InputEventKey { Pressed: true } key) return;
        _lightByKey = true;
        if (key.IsCommandOrControlPressed() || key.AltPressed || GetViewport().GuiGetFocusOwner() is not { } focus || !_lightCanvas!.IsAncestorOf(focus)) return;
        Control? next = key.Keycode switch
        {
            Key.Tab => UiLight.NextGroup(LightGroups(), focus, key.ShiftPressed),
            Key.Right when _lightRailScroll!.IsAncestorOf(focus) => LightEntry(),
            Key.Left when LeavesLightPage(focus) => LightRailCurrent,
            Key.Pagedown => LightPageStep(focus, 1),
            Key.Pageup => LightPageStep(focus, -1),
            _ => null,
        };
        if (next is null) return;
        next.GrabFocus();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>Left goes back to the pages where nothing else on the row takes it.</summary>
    private bool LeavesLightPage(Control focus)
    {
        if (!_tabs!.IsAncestorOf(focus) || focus is Godot.Slider or LineEdit or HudEditorPreview || focus.HasMeta(LightSkin.StepsMeta)) return false;
        return focus.FindValidFocusNeighbor(Side.Left) is not { } next || !_tabs.IsAncestorOf(next) || next.GetGlobalRect().End.X > focus.GetGlobalRect().Position.X + 1f;
    }

    private Control? LightPageStep(Control focus, int direction)
    {
        if (CurrentLightPage() is not { } page || !page.List.IsAncestorOf(focus)) return null;
        List<Control[]> lines = LightLines(page);
        if (lines.Count == 0) return null;
        int at = Math.Max(0, lines.FindIndex(l => l.Contains(focus)));
        float row = Math.Max(1f, page.Rows.Count > 0 ? page.Rows.Where(r => r.Panel.Visible).Average(r => r.Panel.Size.Y) : lines[at][0].Size.Y);
        int step = Math.Max(1, (int)(page.List.Size.Y / (row + 6f)) - 1);
        return Closest(lines[Math.Clamp(at + (direction * step), 0, lines.Count - 1)], focus);
    }

    // ---- sizes ----------------------------------------------------------------------------------------------

    private void FitLight()
    {
        float scale = Math.Max(1f, Math.Min(Size.X / 1600f, Size.Y / 900f));
        Vector2 logical = Size / scale;
        if (_lightCanvas!.Scale.X != scale || _lightSize is null)
        {
            _lightCanvas.Scale = new Vector2(scale, scale);
            _lightCanvas.OversamplingWithScale = OversamplingWithScaleEnum.Disabled;
            _lightCanvas.OversamplingWithScale = OversamplingWithScaleEnum.Enabled;
        }

        if (_lightCanvas.Size != logical) _lightCanvas.Size = logical;
        // On a very wide screen the page stays in the middle, so that a value is never far from its name.
        float spare = Math.Max(0f, (logical.X - LightWidest) / 2f), side = Math.Max(spare, LightSheet.SizeOf(logical) == PlayRowSize.Compact ? 20f : 48f);
        if (_lightMain!.OffsetLeft != side)
        {
            _lightMain.OffsetLeft = side;
            _lightMain.OffsetRight = -side;
            // The keys end where the page ends.
            _lightKeys!.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, side - 9f));
        }

        PlayRowSize size = LightSheet.SizeOf(logical);
        if (_lightSize == size) return;
        _lightSize = size;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        _lightCanvas.Theme = LightSkin.Theme(compact);
        float foot = _lightKeys!.Fit(size), gap = compact ? 10f : medium ? 18f : 30f;
        _lightKeys.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, side - 9f));
        _lightMain.OffsetTop = gap;
        _lightMain.OffsetBottom = -foot - gap;
        _lightMain.AddThemeConstantOverride("separation", compact ? 8 : medium ? 12 : 20);
        _lightMiddle!.AddThemeConstantOverride("separation", compact ? 12 : medium ? 20 : 28);
        _lightHead!.AddThemeConstantOverride("separation", compact ? 12 : 20);
        _lightActions!.AddThemeConstantOverride("separation", compact ? 6 : 10);
        _lightHeading!.AddThemeFontSizeOverride("font_size", compact ? 23 : medium ? 32 : 40);
        foreach (Label words in new[] { _dirtyLabel!, _note! }) words.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
        foreach (LightButton button in _lightActions.GetChildren().OfType<LightButton>())
        {
            LightCareerFrame.FitButton(button, compact);
            button.Padding = compact ? 12f : 20f;
            button.Relight();
        }

        _lightRailScroll!.CustomMinimumSize = new Vector2(compact ? 172f : medium ? 220f : 270f, 0f);
        _lightRailRows!.AddThemeConstantOverride("separation", compact ? 2 : 3);
        foreach ((LightButton button, _, int section) in _lightRail)
        {
            button.CustomMinimumSize = new Vector2(0f, compact ? 30f : medium ? 35f : 44f);
            button.Padding = (compact ? 10f : 14f) + (section < 0 ? 0f : compact ? 10f : 14f);
            button.AddThemeFontSizeOverride("font_size", (compact ? 15 : medium ? 17 : 19) - (section < 0 ? 0 : 1));
            button.Relight();
        }

        foreach (LightPage page in _lightPages.Values) FitLightPage(page, size);
        UpdateBindingEditorLayout();
    }
}
