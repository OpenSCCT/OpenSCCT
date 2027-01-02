using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpenScct.Launcher.Shell;
using OpenScct.Project;

namespace OpenScct.Launcher.UI;

/// <summary>The launcher's own version and update, and the website.</summary>
internal sealed class Footer : Grid
{
    private readonly Label _version = new() { FontSize = 15, FontWeight = FontWeight.Medium, Foreground = Look.FooterText, VerticalAlignment = VerticalAlignment.Center };
    private readonly Label _text = new() { FontSize = 15, FontWeight = FontWeight.Medium, Foreground = Look.Text, VerticalAlignment = VerticalAlignment.Center };
    private readonly ActionSlot _action = new() { VerticalAlignment = VerticalAlignment.Center };

    public Footer(Action<string> open)
    {
        Background = Look.Ink;
        Height = 42;
        ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto");
        Margin = new Thickness(0);
        var site = new PushButton(new(null, Look.Text), new(null, Look.White))
        {
            Margin = new Thickness(26, 0, 26, 0), VerticalAlignment = VerticalAlignment.Center,
            FocusAdorner = Look.Ring(),
            Content = new Label { Text = "Website", FontSize = 15, FontWeight = FontWeight.Medium, TextDecorations = TextDecorations.Underline },
        };
        AutomationProperties.SetName(site, "Website");
        AutomationProperties.SetControlTypeOverride(site, AutomationControlType.Hyperlink);
        ToolTip.SetTip(site, "Opens the OpenSCCT website in your browser");
        site.Click += (_, _) => open(ProjectLinks.Website);
        _version.Margin = new Thickness(32, 0, 0, 0);
        _text.HorizontalAlignment = HorizontalAlignment.Right;
        _action.Margin = new Thickness(14, 0, 32, 0);
        SetColumn(site, 1);
        SetColumn(_text, 2);
        SetColumn(_action, 3);
        Children.AddRange([_version, site, _text, _action]);
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
    }

    public void Show(LauncherOwnState state)
    {
        _version.Text = "Launcher " + state.Version;
        _text.Text = state.Text;
        _text.Margin = new Thickness(0, 0, state.Action is null ? 32 : 0, 0);
        _action.Show(state.Action, 32);
    }

    public void Fit(double width)
    {
        double edge = width < 860 ? 20 : 32;
        _version.Margin = new Thickness(edge, 0, 0, 0);
        _action.Margin = new Thickness(14, 0, edge, 0);
    }
}
