using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.UI;

namespace OpenScctGame.Options;

public partial class OptionsMenu
{
    private readonly Dictionary<string, (int Category, string Search)> _settingsBrowsing = new();

    private static VSeparator SettingsColumnDivider(string name)
    {
        var divider = new VSeparator { Name = name, MouseFilter = MouseFilterEnum.Ignore };
        divider.AddThemeStyleboxOverride("separator", new StyleBoxLine { Color = UiStyle.MenuFocus with { A = .3f }, Thickness = 1, Vertical = true });
        return divider;
    }

    private static MarginContainer SettingsSectionHeading(string name, string title, bool first)
    {
        var section = new MarginContainer { Name = name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        section.AddThemeConstantOverride("margin_top", first ? 2 : 8);
        section.AddThemeConstantOverride("margin_bottom", 4);
        var heading = new HBoxContainer();
        heading.AddThemeConstantOverride("separation", 10);
        heading.AddChild(new Label { Text = title, Modulate = UiStyle.MenuFocus });
        var rule = new HSeparator { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        rule.AddThemeStyleboxOverride("separator", new StyleBoxLine { Color = UiStyle.MenuFocus with { A = .3f }, Thickness = 1 });
        heading.AddChild(rule);
        section.AddChild(heading);
        return section;
    }

    /// <summary>Add an entire custom editor as one searchable entry in the current category.</summary>
    private static void SettingsPanel(GridContainer grid, string key, string label, string description, Control content)
    {
        content.SetMeta("options_panel", true);
        content.SetMeta("options_key", key);
        content.SetMeta("options_label", label);
        content.SetMeta("options_description", description);
        grid.AddChild(content);
    }

    /// <summary>Give existing controls a common browser while retaining their draft callbacks and live state.</summary>
    private Control CreateSettingsEditor(string name, GridContainer source, string? stateKey = null, Control? toolbarAction = null)
    {
        string identity = stateKey ?? name;
        var entries = new List<(int Category, string Key, string Label, string Description, Control[] Cells, bool Panel)>();
        var categories = new List<string>();
        string description = "";
        int group = -1;
        Node[] children = source.GetChildren().ToArray();
        for (int index = 0; index < children.Length;)
        {
            Node child = children[index];
            if (child.HasMeta("options_section"))
            {
                categories.Add(child.GetChild<Label>(0).Text);
                group = categories.Count - 1;
                description = child.GetChildren().OfType<Label>().Skip(1).FirstOrDefault()?.Text ?? "";
                index++;
                continue;
            }
            if (group < 0) { categories.Add("General"); group = 0; }
            if (child is Control panel && child.HasMeta("options_panel"))
            {
                source.RemoveChild(child);
                entries.Add((group, panel.GetMeta("options_key").AsString(), panel.GetMeta("options_label").AsString(),
                    panel.GetMeta("options_description").AsString(), [panel], true));
                index++;
                continue;
            }
            var cells = children.Skip(index).Take(3).Cast<Control>().ToArray();
            if (cells.Length != 3 || cells[0] is not Label heading)
                throw new InvalidOperationException("Incomplete settings row in " + identity);
            foreach (Control cell in cells) source.RemoveChild(cell);
            string key = _controls.FirstOrDefault(pair => pair.Value == cells[1]).Key ?? cells[1].Name.ToString();
            if (key.Length == 0 || key.StartsWith('@')) key = identity + "." + index;
            string help = cells[1].TooltipText;
            if (help.Length == 0) help = description.Length > 0 ? description : heading.Text + ". Changes take effect when you Apply or Save & Close.";
            entries.Add((group, key, heading.Text, help, cells, false));
            index += 3;
        }
        _settingsGrids.Remove(source);
        source.Free();
        return LightSettingsPage(name, identity, categories, entries, toolbarAction);
    }
}
