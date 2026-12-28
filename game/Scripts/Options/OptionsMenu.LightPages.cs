using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using OpenScctGame.Controls;
using OpenScctGame.Play.Session;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

// The settings lists, the bindings and the questions of the "In the light" Options. The controls, their callbacks and what
// a search or a category shows come from OptionsMenu.SettingsBrowser.cs and OptionsMenu.Bindings.cs.
public partial class OptionsMenu
{
    private const float LightMoreWidth = 38f;

    [GeneratedRegex(", (and|or|so|but|then|yet) ")]
    private static partial Regex CommaAndWord();

    /// <summary>A setting's words with this look's names for the pages.</summary>
    private static string LightWords(string text)
    {
        foreach ((string from, string to) in new[]
                 {
                     ("Spy or Mercenary → Controller", "Controller buttons and Controller tuning of each role"), ("Controller Movement & Aim", "Controller tuning"),
                     ("Controller Bindings", "Controller buttons"), ("Controller (Shared)", "Controller"), ("role Bindings sections", "Keys and buttons pages of each role"),
                     ("Use Preview to inspect changes against light and dark backgrounds.", "The picture shows it on a dark and on a light ground."),
                     ("Save & Close", "Save and close"), (" & ", " and "), ("Push To Talk", "Push to talk"), ("Mute Microphone", "Mute microphone"), ("Voice tab", "Voice page"), (" → ", ", "),
                 }) text = text.Replace(from, to, StringComparison.Ordinal);
        return CommaAndWord().Replace(text, " $1 ");
    }

    // ---- settings -------------------------------------------------------------------------------------------

    private Control LightSettingsPage(string name, string identity, List<string> categories,
        List<(int Category, string Key, string Label, string Description, Control[] Cells, bool Panel)> entries, Control? toolbarAction)
    {
        var state = _settingsBrowsing.GetValueOrDefault(identity, (Category: -1, Search: ""));
        int selected = Math.Clamp(state.Category, -1, categories.Count - 1);
        string[] groups = [.. categories.Select(LightWords)];
        var root = new VBoxContainer { Name = name, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        root.SetMeta("settings_browser", true);
        root.SetMeta("settings_page", identity);
        var toolbar = new HBoxContainer { Name = "SettingsToolbar" };
        LineEdit search = LightSearch("SettingsSearch", "Find a setting", state.Search);
        toolbar.AddChild(search);
        var category = new OptionButton { Name = "SettingsCategory", FitToLongestItem = false, ClipText = true, Visible = categories.Count > 1 };
        category.AccessibilityName = "Category";
        category.AddItem("All settings");
        foreach (string group in groups) category.AddItem(group);
        LightSkin.Item(category, UiLight.Slate);
        LightSkin.Steps(category);
        toolbar.AddChild(category);
        if (toolbarAction is Button action)
        {
            LightSkin.Item(action, UiLight.Slate);
            toolbar.AddChild(action);
        }

        root.AddChild(toolbar);
        var rows = new VBoxContainer { Name = "SettingsRows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var page = new LightPage
        {
            Page = root, Toolbar = toolbar, Search = search, Body = new BoxContainer { Name = "SettingsBody", SizeFlagsVertical = SizeFlags.ExpandFill },
            List = new LightScroll("SettingsList", rows) { SizeFlagsHorizontal = SizeFlags.ExpandFill },
            // The crosshair is always in sight while it is changed.
            Help = new LightHelp { Picture = identity == "Crosshair" ? new CrosshairPreview(() => _edit.Crosshair) { Name = "Preview" } : null },
        };
        _lightPages[root] = page;
        page.Body.AddChild(page.List);
        page.Body.AddChild(page.Help);
        root.AddChild(page.Body);
        var headings = new Dictionary<int, Label>();
        foreach (var entry in entries)
        {
            if (!headings.ContainsKey(entry.Category))
            {
                Label heading = UiLight.Label("SettingsSection_" + entry.Category, groups[entry.Category], 20, UiLight.Text, UiLight.Bold);
                heading.VerticalAlignment = VerticalAlignment.Bottom;
                headings.Add(entry.Category, heading);
                page.Sections.Add(heading);
                rows.AddChild(heading);
            }

            LightSetting row = LightSettingRow(entry.Key, LightWords(entry.Label), entry.Cells, entry.Panel);
            string help = LightWords(entry.Description);
            row.Lit += () =>
            {
                page.Help.Show(row.Title, help);
                if (_lightByKey) page.List.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, row.Panel);
            };
            row.Help = help;
            page.Rows.Add(row);
            rows.AddChild(row.Panel);
        }

        Label empty = UiLight.Label("SettingsEmpty", "No settings match your search.", 17, UiLight.Note);
        rows.AddChild(empty);
        search.TextChanged += _ => Filter();
        category.ItemSelected += index =>
        {
            selected = (int)index - 1;
            search.Text = "";
            Filter();
        };
        Filter();
        return root;

        void Filter()
        {
            string query = search.Text.Trim();
            _settingsBrowsing[identity] = (selected, search.Text);
            category.Select(query.Length > 0 ? 0 : selected + 1);
            var shown = new HashSet<int>();
            int first = -1;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                bool visible = query.Length == 0 ? selected < 0 || entry.Category == selected :
                    (page.Rows[i].Title + " " + entry.Label + " " + entry.Key + " " + entry.Description + " " + categories[entry.Category] + " " + groups[entry.Category]).Contains(query, StringComparison.OrdinalIgnoreCase);
                page.Rows[i].Panel.Visible = visible;
                if (!visible) continue;
                shown.Add(entry.Category);
                if (first < 0) first = i;
            }

            foreach ((int group, Label heading) in headings) heading.Visible = shown.Contains(group);
            empty.Visible = first < 0;
            page.List.ScrollVertical = 0;
            page.Relink = 2;
            if (first >= 0) page.Help.Show(page.Rows[first].Title, LightWords(entries[first].Description));
            else page.Help.Show("Find a setting", "Search for a setting’s name or choose a category.");
        }
    }

    private static LineEdit LightSearch(string name, string hint, string text)
    {
        var search = new LineEdit { Name = name, PlaceholderText = hint, AccessibilityName = hint, ClearButtonEnabled = true, Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        UiLight.StyleField(search);
        return search;
    }

    private LightSetting LightSettingRow(string key, string text, Control[] cells, bool whole)
    {
        var panel = new PanelContainer { Name = "Setting_" + Safe(key), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.SetMeta("options_setting", key);
        Label label = whole ? new Label() : (Label)cells[0];
        label.Name = "SettingLabel";
        label.Text = text;
        label.CustomMinimumSize = Vector2.Zero;
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var row = new BoxContainer { Name = "SettingRow", Vertical = whole, MouseFilter = MouseFilterEnum.Pass };
        row.AddThemeConstantOverride("separation", whole ? 6 : 14);
        if (label.HasMeta("options_summary"))
        {
            // What a row does, when its name alone does not say it.
            var words = new VBoxContainer { Name = "SettingWords", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            words.AddThemeConstantOverride("separation", 0);
            words.AddChild(label);
            var summary = new Label { Name = "SettingSummary", Text = label.GetMeta("options_summary").AsString(), AutowrapMode = TextServer.AutowrapMode.WordSmart };
            summary.AddThemeFontSizeOverride("font_size", 14);
            words.AddChild(summary);
            row.AddChild(words);
        }
        else row.AddChild(label);

        // A size of one's own is typed under the list of sizes.
        bool under = !whole && cells[2] is LineEdit;
        var input = new BoxContainer { Name = "SettingInput", Vertical = under, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.15f, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        input.AddThemeConstantOverride("separation", under ? 4 : 10);
        foreach (Control control in whole ? cells : cells.Skip(1))
        {
            // The room a row keeps free at its end.
            if (control.GetType() == typeof(Control))
            {
                control.Free();
                continue;
            }

            bool main = whole || control == cells[1];
            control.CustomMinimumSize = new Vector2(control switch { SpinBox => 88f, _ when control.Name == "MicState" => 104f, Label when !main => 52f, _ => 0f }, control is NotchedSlider ? 24f : control is ColorPickerButton ? 28f : control is ProgressBar ? 14f : 0f);
            control.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            control.SizeFlagsHorizontal = main || under ? SizeFlags.ExpandFill : SizeFlags.ShrinkEnd;
            if (control is Label readout)
            {
                readout.AutowrapMode = main ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
                if (!main) readout.HorizontalAlignment = HorizontalAlignment.Right;
            }

            if (control is Button button and not CheckBox and not ColorPickerButton) button.ClipText = main;
            // The words are beside the settings already.
            if (main) control.TooltipText = "";
            input.AddChild(control);
        }

        row.AddChild(input);
        panel.AddChild(row);
        return new LightSetting(panel, label, pressable: !whole);
    }

    private void FitLightPage(LightPage page, PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        page.Page.AddThemeConstantOverride("separation", compact ? 8 : 12);
        page.Toolbar.AddThemeConstantOverride("separation", compact ? 6 : 10);
        float tall = compact ? 34f : medium ? 42f : 48f;
        foreach (Control tool in page.Toolbar.GetChildren().OfType<Control>())
            tool.CustomMinimumSize = new Vector2(tool is OptionButton ? compact ? 150f : 200f : tool is Button ? compact ? 76f : 100f : 0f, tall);
        page.Body.Vertical = compact;
        page.Body.AddThemeConstantOverride("separation", compact ? 8 : medium ? 20 : 28);
        page.Help.Fit(size);
        Container rows = page.Editor?.Rows ?? page.Rows.FirstOrDefault()?.Panel.GetParent<Container>() ?? page.Body;
        rows.AddThemeConstantOverride("separation", compact ? 3 : 5);
        foreach (LightSetting row in page.Rows)
        {
            row.Fit(compact);
            row.Panel.CustomMinimumSize = new Vector2(0f, compact ? 38f : medium ? 46f : 54f);
        }

        for (int i = 0; i < page.Sections.Count; i++)
        {
            page.Sections[i].AddThemeFontSizeOverride("font_size", compact ? 16 : 20);
            page.Sections[i].CustomMinimumSize = new Vector2(0f, i == 0 ? 0f : compact ? 30f : 42f);
        }

        if (page.Editor is not null) FitLightBindings(page.Editor);
        page.Relink = 2;
    }

    // ---- bindings -------------------------------------------------------------------------------------------

    /// <summary>The page's own words go beside the list, where the other pages have theirs.</summary>
    private void LightBindingPage(BindingEditor editor)
    {
        VBoxContainer root = editor.Page;
        var body = root.GetNode<HBoxContainer>("BindingBody");
        UiLight.StyleField(editor.Search);
        editor.Search.AccessibilityName = "Find an action or a key";
        editor.CompactCategory.AccessibilityName = "Category";
        editor.Filter.AccessibilityName = "Which actions";
        foreach (Button tool in root.GetNode("BindingToolbar").GetChildren().OfType<Button>())
        {
            LightSkin.Item(tool, UiLight.Slate);
            if (tool is OptionButton list) LightSkin.Steps(list);
        }

        UiLight.StyleScroll(editor.Scroll);
        var help = new LightHelp();
        help.Text.Hide();
        Node details = editor.Description.GetParent();
        foreach (Label words in new[] { editor.Description, editor.Context })
        {
            details.RemoveChild(words);
            LightSkin.Words(words, words == editor.Description ? UiLight.Note : UiLight.Text);
            words.MaxLinesVisible = -1;
            words.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
            help.Words.AddChild(words);
        }

        foreach (Node old in root.GetChildren().Where(c => c is HSeparator || c == details).ToArray()) old.Free();
        var both = new BoxContainer { Name = "SettingsBody", SizeFlagsVertical = SizeFlags.ExpandFill };
        root.RemoveChild(body);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        both.AddChild(body);
        both.AddChild(help);
        root.AddChild(both);
        foreach (Label heading in editor.HeadingTail.GetParent().GetChildren().OfType<Label>()) LightSkin.Words(heading, UiLight.Dim);
        _lightPages[root] = new LightPage
        {
            Page = root, Toolbar = root.GetNode<HBoxContainer>("BindingToolbar"), Search = editor.Search, Body = both, List = editor.Scroll, Help = help, Editor = editor,
        };
    }

    private void LightBindingRows(BindingEditor editor)
    {
        foreach (Control row in editor.Rows.GetChildren().OfType<Control>())
        {
            if (row is Label none) LightSkin.Words(none, UiLight.Note);
            if (row is MarginContainer section)
            {
                foreach (Label heading in section.FindChildren("*", nameof(Label), true, false).OfType<Label>()) LightSkin.Words(heading, UiLight.Text, UiLight.Bold);
                foreach (HSeparator rule in section.FindChildren("*", nameof(HSeparator), true, false).OfType<HSeparator>()) rule.Hide();
            }

            if (row is not HBoxContainer) continue;
            row.AddThemeConstantOverride("separation", 4);
            string action = row.GetChild<Button>(0).Text;
            int keys = 0;
            foreach (Button part in row.GetChildren().OfType<Button>())
            {
                bool slot = part.Name.ToString().StartsWith("BindingSlot_", StringComparison.Ordinal);
                if (slot) part.AccessibilityName = $"{action}, {(keys++ == 0 ? "primary" : "alternate")}: {(part.Text is "-" ? "none" : part.Text)}";
                else if (part is OptionButton) part.AccessibilityName = action + ", behavior";
                else if (part is MenuButton) part.AccessibilityName = action + ", more keys";
                part.TooltipText = slot ? "Right-click for actions. Delete clears the input under the pointer." : "";
                if (part is not OptionButton and not MenuButton)
                {
                    // A long action or a combination of buttons takes a second line.
                    part.ClipText = false;
                    part.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    part.AddThemeConstantOverride("line_spacing", -4);
                }

                LightSkin.Item(part, slot ? UiLight.Ink : UiLight.Slate, part is OptionButton or MenuButton || slot ? 6f : 10f);
            }
        }

        if (_sharingLabels.TryGetValue(editor.Side, out Label? sharing))
        {
            LightSkin.Words(sharing, UiLight.Note);
            if (sharing.Text.Length > 0) sharing.Text = "Both roles use these keys.";
        }

        if (_lightPages.TryGetValue(editor.Page, out LightPage? page)) page.Relink = 2;
        FitLightBindings(editor);
    }

    private void FitLightBindings(BindingEditor editor)
    {
        bool compact = _lightSize is null or PlayRowSize.Compact;
        bool wide = _lightSize == PlayRowSize.Wide;
        float tall = compact ? 32f : wide ? 46f : 38f, behaviour = compact ? 92f : wide ? 128f : 100f, slot = compact ? 98f : wide ? 150f : 112f;
        foreach (HBoxContainer row in editor.Rows.GetChildren().OfType<HBoxContainer>())
        {
            // The action, how it acts, its two keys and the menu for more.
            Control[] parts = [.. row.GetChildren().OfType<Control>()];
            for (int i = 0; i < parts.Length; i++)
                parts[i].CustomMinimumSize = new Vector2(i == 0 ? 0f : i == 1 ? behaviour : i == parts.Length - 1 ? LightMoreWidth : slot, tall);
            parts[0].AddThemeFontSizeOverride("font_size", compact ? 14 : wide ? 18 : 16);
        }

        HBoxContainer heading = editor.HeadingTail.GetParent<HBoxContainer>();
        heading.AddThemeConstantOverride("separation", 4);
        foreach (Label label in heading.GetChildren().OfType<Label>().Skip(1)) label.CustomMinimumSize = new Vector2(label.Name == "BindingBehaviorHeading" ? behaviour : slot, 0f);
    }

    // ---- questions ------------------------------------------------------------------------------------------

    private void LightCapture(Control overlay, Control centre, PanelContainer panel)
    {
        overlay.GetChild<ColorRect>(0).Color = UiLight.Ink with { A = 0.86f };
        panel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate, 28f, 24f));
        Label[] words = [.. panel.FindChildren("*", nameof(Label), true, false).OfType<Label>()];
        for (int i = 0; i < words.Length; i++)
        {
            bool strong = i == 0 || words[i].Name == "BindingCaptureStatus";
            LightSkin.Words(words[i], strong ? UiLight.Text : UiLight.Note, strong ? UiLight.Bold : null);
            if (i == 0) words[i].AddThemeFontSizeOverride("font_size", 23);
        }

        foreach (Button button in panel.FindChildren("*", nameof(Button), true, false).OfType<Button>().Where(b => b is not CheckBox)) LightSkin.Item(button, UiLight.Line, 14f);
        LightQuestion.KeepSize(overlay, centre);
    }

    private void OpenLightConflict(string title, string existing, Action replace, Action? swap, Action? share, PlaySide side, bool pad, string actionId, string newInput)
    {
        _dialogOpen = true;
        IDisposable suppression = BindingInput.SuspendCapture();
        LightQuestion? question = null;
        bool finished = false;
        var answers = new List<(string, string, Action)> { ("Cancel", "Cancel", () => Finish(null)) };
        if (share is not null) answers.Add(("Share", "Share key", () => Finish(share)));
        if (swap is not null) answers.Add(("Swap", "Swap", () => Finish(swap)));
        answers.Add(("Replace", "Replace", () => Finish(replace)));
        question = new LightQuestion("BindingConflict", title, existing + "\n\nReplace reassigns this input." + (share is null ? "" : " Share keeps its current actions.") +
            (swap is null ? "" : " Swap exchanges the selected binding."), [.. answers]);
        question.TreeExiting += () =>
        {
            if (finished) return;
            finished = true;
            _dialogOpen = false;
            suppression.Dispose();
        };
        AddChild(question);

        void Finish(Action? change)
        {
            if (finished) return;
            finished = true;
            change?.Invoke();
            _dialogOpen = false;
            suppression.Dispose();
            RemoveChild(question!);
            question!.QueueFree();
            RebuildKeys();
            if ((pad ? _padBindingEditors : _bindingEditors).TryGetValue(side, out BindingEditor? editor)) RestoreBindingFocus(editor, actionId, newInput);
        }
    }
}
