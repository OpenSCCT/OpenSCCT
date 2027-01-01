using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI.Settings;

/// <summary>Switches, lists and buttons in two columns, or in one when the window is narrow.</summary>
internal sealed class SettingsPage : ScrollViewer
{
    private readonly Label _title = new() { Text = "Settings", FontSize = 40, FontWeight = FontWeight.Bold };
    private readonly StackPanel _left = new() { Spacing = 22 }, _right = new() { Spacing = 22 };
    private readonly Grid _columns = new() { Margin = new Thickness(0, 20, 0, 0) };
    private readonly Border _page;
    private readonly Dictionary<string, SettingView> _rows = new(StringComparer.Ordinal);
    private string _shape = "";

    public SettingsPage()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        AutomationProperties.SetHeadingLevel(_title, 1);
        _columns.Children.AddRange([_left, _right]);
        _page = new Border { Child = new LeftBox(1400) { Children = { new StackPanel { Children = { _title, _columns } } } } };
        Content = _page;
        Fit(1180);
        SizeChanged += (_, e) => { _page.Padding = Pages.Padding(e.NewSize); Fit(e.NewSize.Width); };
    }

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public void Show(IReadOnlyList<SettingsSection> sections)
    {
        // Rows are built again only when rows came or went. Otherwise each row takes its new value.
        string shape = string.Join('\n', sections.Select(s => $"{s.Column}/{s.Title}/{s.Note}:" + string.Join('|', s.Rows.Select(Key))));
        if (shape != _shape)
        {
            _shape = shape;
            string? focused = _rows.FirstOrDefault(r => r.Value.IsKeyboardFocusWithin).Key;
            var old = new Dictionary<string, SettingView>(_rows);
            _rows.Clear();
            foreach (StackPanel column in new[] { _left, _right })
            {
                foreach (StackPanel section in column.Children.OfType<StackPanel>()) section.Children.Clear();
                column.Children.Clear();
            }

            foreach (SettingsSection section in sections)
            {
                var heading = Look.Words(section.Title, 20, FontWeight.SemiBold);
                heading.Margin = new Thickness(0, 0, 0, 10);
                AutomationProperties.SetHeadingLevel(heading, 2);
                var stack = new StackPanel { Children = { heading } };
                foreach (SettingRow row in section.Rows)
                {
                    string key = Unique(section, row, _rows.ContainsKey);
                    SettingView view = old.GetValueOrDefault(key) ?? SettingView.For(row);
                    _rows[key] = view;
                    stack.Children.Add(view);
                }

                if (section.Note is { Length: > 0 } text)
                {
                    Label note = Look.Words(text, 16, colour: Look.Note);
                    note.TextWrapping = TextWrapping.Wrap;
                    note.Margin = new Thickness(0, 8, 0, 0);
                    stack.Children.Add(note);
                }

                (section.Column == 0 ? _left : _right).Children.Add(stack);
            }

            if (focused is not null && _rows.TryGetValue(focused, out SettingView? back))
                Avalonia.Threading.Dispatcher.UIThread.Post(back.TakeFocus, Avalonia.Threading.DispatcherPriority.Loaded);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (SettingsSection section in sections)
        {
            foreach (SettingRow row in section.Rows)
            {
                string key = Unique(section, row, seen.Contains);
                seen.Add(key);
                _rows[key].Show(row);
            }
        }
    }

    /// <summary>Two rows may have the same name, such as two folders to open.</summary>
    private static string Unique(SettingsSection section, SettingRow row, Func<string, bool> taken)
    {
        string first = section.Title + "/" + Key(row), key = first;
        for (int i = 2; taken(key); i++) key = first + "#" + i;
        return key;
    }

    private static string Key(SettingRow row) => row.GetType().Name + "/" + row.Name;

    private void Fit(double width)
    {
        bool one = width < 860;
        _columns.ColumnDefinitions = new ColumnDefinitions(one ? "*" : "*,36,*");
        _columns.RowDefinitions = new RowDefinitions(one ? "Auto,Auto" : "Auto");
        Grid.SetColumn(_right, one ? 0 : 2);
        Grid.SetRow(_right, one ? 1 : 0);
        _right.Margin = new Thickness(0, one ? 22 : 0, 0, 0);
    }
}

/// <summary>One row: a name, a line about it, and the control.</summary>
internal sealed class SettingView : Decorator
{
    private readonly Label _name = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly Label _about = new() { FontSize = 15, FontWeight = FontWeight.Medium, Foreground = Look.Quiet, TextWrapping = TextWrapping.Wrap };
    private readonly Control _control;
    private readonly Grid _grid = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
    private readonly Label _verb = new() { FontSize = 15, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    private readonly Icon _icon = new(Shape.Open);

    private SettingView(SettingRow row)
    {
        Margin = new Thickness(0, 0, 0, 4);
        var words = new StackPanel { Children = { _name, _about }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 24, 8) };
        _grid.Children.Add(words);
        switch (row)
        {
            case ActionRow:
                PushButton button = Buttons.Plain();
                button.Padding = new Thickness(23, 0);
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Quiet(_about, Look.LinkNote, Look.OnPaperQuiet);
                button.Quiet(_verb, Look.LinkNote, Look.OnPaperQuiet);
                var end = new StackPanel { Orientation = Orientation.Horizontal, Children = { _verb, _icon } };
                Grid.SetColumn(end, 1);
                _grid.Children.Add(end);
                button.Content = _grid;
                Child = _control = button;
                break;
            default:
                _control = row is ToggleRow ? new Switch() : new ChoiceBox(false) { MinWidth = 150, MaxWidth = 260 };
                Grid.SetColumn(_control, 1);
                _grid.Children.Add(_control);
                Child = new Border { Background = Look.Panel, Padding = new Thickness(24, 0), Child = _grid };
                break;
        }
    }

    public static SettingView For(SettingRow row) => new(row);

    public void TakeFocus() => _control.Focus(NavigationMethod.Tab);

    public void Show(SettingRow row)
    {
        _name.Text = row.Name;
        _about.Text = row.About;
        _about.IsVisible = row.About is { Length: > 0 };
        _grid.MinHeight = (_about.IsVisible ? 76 : 58) - (row is ActionRow ? 2 : 0);
        switch (row)
        {
            case ToggleRow toggle:
                ((Switch)_control).Show(toggle);
                break;
            case ChoiceRow choice:
                ((ChoiceBox)_control).Show(choice.Choice);
                AutomationProperties.SetName(_control, row.Name);
                break;
            case ActionRow action:
                ((PushButton)_control).Show(action.Action);
                AutomationProperties.SetName(_control, row.Name);
                if (row.About is not null) AutomationProperties.SetHelpText(_control, row.About);
                _verb.Text = action.Action.Detail is { Length: > 0 } detail ? detail : action.Action.Text == row.Name ? "" : action.Action.Text;
                _verb.IsVisible = _verb.Text.Length > 0;
                _icon.Shape = action.Action.Icon == ActionIcon.None ? Shape.Open : Icon.For(action.Action.Icon);
                break;
        }
    }
}
