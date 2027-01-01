using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI;

/// <summary>The name, the pages and the buttons of the window. The rest of it drags the window.</summary>
internal sealed class TitleBar : Grid
{
    private static readonly Skin CaptionSkin = new(null, Look.Text), CaptionLit = new(Look.CaptionHover, Look.Text);
    private readonly Dictionary<LauncherPage, PushButton> _tabs = new();
    private readonly Dictionary<LauncherPage, Border> _marks = new();
    private readonly PushButton _maximise;
    private readonly StackPanel _caption = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _brand;
    private readonly Label _name = new() { Text = "OpenSCCT", FontSize = 20, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };

    public TitleBar(Action<LauncherPage> show, Window window)
    {
        Height = Look.TitleHeight;
        Background = Look.Ink;
        ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto");
        WindowDecorationProperties.SetElementRole(this, WindowDecorationsElementRole.TitleBar);

        _brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(32, 0, 18, 0), IsHitTestVisible = false, Children = { new Icon(Shape.Logo, 26), _name } };
        Children.Add(_brand);

        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach ((LauncherPage page, string text) in new[] { (LauncherPage.Play, "Play"), (LauncherPage.Maps, "Maps"), (LauncherPage.News, "What’s new"), (LauncherPage.Settings, "Settings") })
        {
            var label = new Label { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0) };
            var mark = new Border { Height = 3, Background = Look.Paper, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false };
            var tab = new PushButton(new(null, Look.Text), new(Look.TabHover, Look.Text))
            {
                Height = Look.TitleHeight, Content = new Panel { Children = { label, mark } }, FocusAdorner = Look.InnerRing(), LightWhenChosen = false, Chosen = false,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            };
            AutomationProperties.SetName(tab, text);
            AutomationProperties.SetControlTypeOverride(tab, AutomationControlType.TabItem);
            WindowDecorationProperties.SetElementRole(tab, WindowDecorationsElementRole.User);
            tab.Click += (_, _) => show(page);
            _tabs[page] = tab;
            _marks[page] = mark;
            tabs.Children.Add(tab);
        }

        SetColumn(tabs, 1);
        Children.Add(tabs);

        PushButton minimise = Caption(Shape.Minimise, "Minimise", WindowDecorationsElementRole.MinimizeButton, () => window.WindowState = WindowState.Minimized);
        _maximise = Caption(Shape.Maximise, "Maximise", WindowDecorationsElementRole.MaximizeButton, () => Flip(window));
        PushButton close = Caption(Shape.Close, "Close", WindowDecorationsElementRole.CloseButton, window.Close);
        close.Lit = new(Look.Brush("#c42b1c"), Look.White);
        close.Down = new(Look.Brush("#a62518"), Look.White);
        _caption.Children.AddRange([minimise, _maximise, close]);
        SetColumn(_caption, 3);
        Children.Add(_caption);
        DoubleTapped += (_, e) =>
        {
            // Windows does this itself. Elsewhere the press may come here when the desktop does not take it.
            if (!OperatingSystem.IsWindows() && ReferenceEquals(e.Source, this)) Flip(window);
        };
    }

    public bool CaptionVisible
    {
        get => _caption.IsVisible;
        set => _caption.IsVisible = value;
    }

    public IEnumerable<PushButton> Tabs => _tabs.Values;

    public void FocusTab(LauncherPage page) => _tabs[page].Focus(NavigationMethod.Tab);

    public void Show(LauncherPage page)
    {
        foreach ((LauncherPage key, PushButton tab) in _tabs)
        {
            _marks[key].IsVisible = key == page;
            // The chosen page keeps its colours and has a line under it.
            tab.Chosen = key == page;
        }
    }

    public void ShowState(WindowState state)
    {
        bool full = state == WindowState.Maximized;
        ((Icon)_maximise.Content!).Shape = full ? Shape.Restore : Shape.Maximise;
        AutomationProperties.SetName(_maximise, full ? "Restore" : "Maximise");
    }

    /// <summary>A small window has smaller margins.</summary>
    public void Fit(double width)
    {
        _brand.Margin = new Thickness(width < 860 ? 20 : 32, 0, width < 860 ? 8 : 18, 0);
    }

    private static void Flip(Window window) =>
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private static PushButton Caption(Shape shape, string name, WindowDecorationsElementRole role, Action click)
    {
        var button = new PushButton(CaptionSkin, CaptionLit)
        {
            Width = 46, Height = Look.TitleHeight, Content = new Icon(shape, 12), HorizontalContentAlignment = HorizontalAlignment.Center,
            FocusAdorner = Look.InnerRing(), Cursor = Cursor.Default,
        };
        AutomationProperties.SetName(button, name);
        WindowDecorationProperties.SetElementRole(button, role);
        button.Click += (_, _) => click();
        return button;
    }
}
