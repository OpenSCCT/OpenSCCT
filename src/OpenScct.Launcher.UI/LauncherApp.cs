using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace OpenScct.Launcher.UI;

/// <summary>The app around the window: the theme, and the window once the system is ready.</summary>
public class LauncherApp : Application
{
    private readonly Func<Window>? _window;

    /// <param name="window">Makes the window. Null when the caller makes its own, such as the tool that takes the pictures.</param>
    public LauncherApp(Func<Window>? window = null) => _window = window;

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme { DensityStyle = DensityStyle.Normal });
        // The theme supplies the lists, the search field, the menus and the scroll bars. These values give them our look.
        // Menus and tooltips open outside the window and do not take its font.
        Set(Look.Saira, "ContentControlThemeFontFamily");
        Set(new CornerRadius(0), "ControlCornerRadius", "OverlayCornerRadius");
        Set(Look.Yellow, "SystemControlHighlightAccentBrush");
        Resources["SystemAccentColor"] = Color.Parse("#ffd23f");

        Set(Look.Panel, "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundDisabled");
        Set(Look.PanelSolid, "TextControlBackgroundFocused");
        Set(Look.SearchEdge, "TextControlBorderBrush", "TextControlBorderBrushDisabled");
        Set(Look.Paper, "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused");
        Set(new Thickness(1), "TextControlBorderThemeThickness", "ComboBoxBorderThemeThickness", "ComboBoxDropdownBorderThickness");
        Set(new Thickness(3), "TextControlBorderThemeThicknessFocused");
        Set(Look.Text, "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused");
        Set(Look.Brush("#93a6ab"), "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused");

        Set(Look.Plain, "ComboBoxBackground", "ComboBoxBackgroundUnfocused", "ComboBoxBackgroundDisabled");
        Set(Look.Brush("#3e5665"), "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed");
        Set(Look.Edge, "ComboBoxBorderBrush", "ComboBoxBorderBrushDisabled", "ComboBoxDropDownBorderBrush");
        Set(Look.Paper, "ComboBoxBorderBrushPointerOver", "ComboBoxBorderBrushPressed", "ComboBoxBackgroundBorderBrushFocused");
        Set(Look.Text, "ComboBoxForeground", "ComboBoxForegroundFocused", "ComboBoxForegroundFocusedPressed", "ComboBoxDropDownGlyphForeground",
            "ComboBoxDropDownGlyphForegroundFocused", "ComboBoxDropDownGlyphForegroundFocusedPressed", "ComboBoxItemForeground");
        Set(new Thickness(13, 6, 4, 6), "ComboBoxPadding");
        Set(Look.PanelSolid, "ComboBoxDropDownBackground", "MenuFlyoutPresenterBackground");
        Set(Look.Paper, "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundSelectedPointerOver", "ComboBoxItemBackgroundPressed", "ComboBoxItemBackgroundSelectedPressed",
            "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed");
        Set(Look.Ink, "ComboBoxItemForegroundPointerOver", "ComboBoxItemForegroundSelectedPointerOver", "ComboBoxItemForegroundPressed", "ComboBoxItemForegroundSelectedPressed",
            "MenuFlyoutItemForegroundPointerOver", "MenuFlyoutItemForegroundPressed");
        Set(Look.Plain, "ComboBoxItemBackgroundSelected");
        Set(Look.Text, "ComboBoxItemForegroundSelected", "MenuFlyoutItemForeground");
        Set(Look.Edge, "MenuFlyoutPresenterBorderBrush", "ToolTipBorderBrush");

        Set(Look.Ink, "ToolTipBackground");
        Set(Look.Text, "ToolTipForeground");
        Resources["ToolTipContentThemeFontSize"] = 15.0;
        Resources["ToolTipContentMaxWidth"] = 460.0;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (_window is not null && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = _window();
        base.OnFrameworkInitializationCompleted();
    }

    private void Set(object value, params ReadOnlySpan<string> keys)
    {
        foreach (string key in keys) Resources[key] = value;
    }
}
