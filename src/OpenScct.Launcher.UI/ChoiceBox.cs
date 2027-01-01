using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI;

/// <summary>A list of which one entry is chosen. It can say its own name in front of the entry.</summary>
internal sealed class ChoiceBox : ComboBox
{
    private UiChoice? _choice;
    private bool _showing;

    public ChoiceBox(bool named)
    {
        FontSize = 16;
        FontWeight = FontWeight.SemiBold;
        MinHeight = 38;
        VerticalAlignment = VerticalAlignment.Center;
        ItemTemplate = new FuncDataTemplate<string>((text, _) => new Label { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold });
        SelectionBoxItemTemplate = new FuncDataTemplate<string>((text, _) =>
        {
            var entry = new Label { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            if (!named || _choice is null) return entry;
            var row = new DockPanel { Children = { Look.Words(_choice.Name, 15, FontWeight.Medium, Look.Quiet), entry } };
            row.Children[0].Margin = new Thickness(0, 0, 8, 0);
            row.Children[0].VerticalAlignment = VerticalAlignment.Center;
            return row;
        });
        SelectionChanged += (_, _) =>
        {
            if (!_showing && _choice is { } choice && SelectedIndex >= 0 && SelectedIndex != choice.Selected) choice.Select(SelectedIndex);
        };
    }

    protected override Type StyleKeyOverride => typeof(ComboBox);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        // The theme centres a list that is wider than its box.
        if (e.NameScope.Find<Popup>("PART_Popup") is { } list) list.Placement = PlacementMode.BottomEdgeAlignedLeft;
    }

    public void Show(UiChoice choice)
    {
        _showing = true;
        bool same = _choice is not null && _choice.Name == choice.Name && _choice.Options.SequenceEqual(choice.Options);
        _choice = choice;
        if (!same)
        {
            ItemsSource = choice.Options;
            AutomationProperties.SetName(this, choice.Name);
        }

        if (SelectedIndex != choice.Selected) SelectedIndex = choice.Selected;
        _showing = false;
    }
}
