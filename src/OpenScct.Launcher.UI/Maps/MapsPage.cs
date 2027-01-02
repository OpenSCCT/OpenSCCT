using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI.Maps;

/// <summary>The maps with their filters, the search, the lists and the running work.</summary>
internal sealed class MapsPage : Grid
{
    private readonly ILauncher _launcher;
    private readonly Label _title = new() { Text = "Maps", FontSize = 36, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly PushButton _all, _installed, _updates;
    private readonly Grid _head = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
    private readonly StackPanel _sticky = new() { Spacing = 10 };
    private readonly WrapPanel _tools = new() { ItemSpacing = 6, LineSpacing = 6 };
    private readonly TextBox _search = new()
    {
        PlaceholderText = "Search maps", Width = 260, MinHeight = 39, Height = 39, Padding = new Thickness(13, 5), FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly MessageStrip _message = new(new Thickness(14, 10));
    private readonly WorkStrip _work = new();
    private readonly StackPanel _loading;
    private readonly WorkBar _loadingBar = new() { Height = 5 };
    private readonly Label _none = new() { Text = "No map matches.", FontSize = 16, IsVisible = false };
    private readonly MapWall _wall;
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _flow = new();
    private readonly Border _body;
    private readonly List<ChoiceBox> _choices = new();
    private readonly List<ActionSlot> _actions = new();
    private (MapFilter Filter, string Search, string Choices) _last;
    private string? _asked, _marked;
    private bool _narrow, _low, _reveal;

    /// <summary>The search the launcher knows. The box reports a change later, also one that was not typed.</summary>
    private string _told = "";

    public MapsPage(ILauncher launcher, Func<string, Stream?>? pictures)
    {
        _launcher = launcher;
        RowDefinitions = new RowDefinitions("Auto,*");
        AutomationProperties.SetHeadingLevel(_title, 1);
        _all = Buttons.Chip("All", () => launcher.SetMapFilter(MapFilter.All));
        _installed = Buttons.Chip("Installed", () => launcher.SetMapFilter(MapFilter.Installed));
        _updates = Buttons.Chip("Updates", () => launcher.SetMapFilter(MapFilter.Updates));
        _title.Margin = new Thickness(0, 0, 24, 0);
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { _all, _installed, _updates } };
        SetColumn(chips, 1);
        SetColumn(_search, 2);
        _head.Children.AddRange([_title, chips, _search]);
        AutomationProperties.SetName(_search, "Search maps");
        _search.TextChanged += (_, _) =>
        {
            string text = _search.Text ?? "";
            if (text == _told) return;
            _told = text;
            launcher.SetMapSearch(text);
        };
        _search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _search.Text is { Length: > 0 }) { _search.Text = ""; e.Handled = true; }
            else if (e.Key is Key.Down or Key.Enter && _wall!.Count > 0) { _wall.FocusCurrent(); e.Handled = true; }
        };

        _sticky.Children.AddRange([_head, _tools, _message, _work]);
        Children.Add(_sticky);

        var words = Look.Words("Loading the maps", 16);
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        _loading = new StackPanel { Spacing = 10, MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, Children = { words, _loadingBar }, IsVisible = false };
        _loadingBar.Width = 360;
        AutomationProperties.SetLiveSetting(_none, AutomationLiveSetting.Polite);
        _wall = new MapWall(new MapPictures(pictures));
        _flow.Children.AddRange([_loading, _none, _wall]);
        // The padding is inside the scrolled part, so that the focus ring is never cut.
        _body = new Border { Child = _flow };
        _scroll = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        SetRow(_scroll, 1);
        Children.Add(_scroll);
        Fit(new Size(1180, 640));
        SizeChanged += (_, e) => Fit(e.NewSize);
    }

    public void FocusSearch()
    {
        _search.Focus(NavigationMethod.Tab);
        _search.SelectAll();
    }

    public void Show(MapsState state)
    {
        Buttons.SetText(_all, state.Total > 0 ? $"All {state.Total}" : "All");
        _all.Chosen = state.Filter == MapFilter.All;
        _installed.Chosen = state.Filter == MapFilter.Installed;
        _updates.Chosen = state.Filter == MapFilter.Updates;
        ToolTip.SetTip(_installed, Count(state.Installed, "installed"));
        ToolTip.SetTip(_updates, Count(state.Updates, "with an update"));
        if ((!_search.IsFocused || state.Highlight != _asked) && _search.Text != state.Search && !(_search.Text is null && state.Search.Length == 0))
        {
            _told = state.Search;
            _search.Text = state.Search;
        }

        ShowTools(state);
        _message.Show(state.Message);
        _work.Show(state.Work);
        _loading.IsVisible = state.Loading && state.Cards.Count == 0;
        if (_loading.IsVisible) _loadingBar.Show(new WorkState("Loading the maps", "", null, null));
        _none.IsVisible = !state.Loading && state.Cards.Count == 0 && state.Message is null;

        (MapFilter, string, string) now = (state.Filter, state.Search, string.Join(',', state.Choices.Select(c => c.Selected)));
        if (state.Highlight != _asked)
        {
            (_asked, _marked, _reveal) = (state.Highlight, state.Highlight, state.Highlight is not null);
        }
        else if (now != _last)
        {
            // The player looks for something else now.
            (_marked, _reveal) = (null, false);
        }

        if (now != _last)
        {
            _last = now;
            _scroll.Offset = default;
        }

        if (_wall.Show(state.Cards, _marked, _reveal)) _reveal = false;
    }

    private static string Count(int maps, string what) => maps == 1 ? $"1 map {what}" : $"{maps} maps {what}";

    private void ShowTools(MapsState state)
    {
        while (_choices.Count < state.Choices.Count)
        {
            var box = new ChoiceBox(true) { MaxWidth = 300 };
            _tools.Children.Insert(_choices.Count + (_narrow ? 1 : 0), box);
            _choices.Add(box);
        }

        for (int i = 0; i < _choices.Count; i++)
        {
            _choices[i].IsVisible = i < state.Choices.Count;
            if (_choices[i].IsVisible) _choices[i].Show(state.Choices[i]);
        }

        while (_actions.Count < state.Actions.Count)
        {
            var slot = new ActionSlot();
            _actions.Add(slot);
            _tools.Children.Add(slot);
        }

        for (int i = 0; i < _actions.Count; i++) _actions[i].Show(i < state.Actions.Count ? state.Actions[i] : null, 38);
        _tools.IsVisible = _narrow || state.Choices.Count + state.Actions.Count > 0;
    }

    /// <summary>A narrow page has the search beside the lists. A low page scrolls the lists away with the maps.</summary>
    private void Fit(Size size)
    {
        double side = size.Width < 860 ? 20 : 32;
        bool narrow = size.Width < 800, low = size.Height < 520;
        _sticky.Margin = new Thickness(side, low ? 14 : 26, side, 8);
        _body.Padding = new Thickness(side, low ? 8 : 12, side, 32);
        _title.FontSize = low ? 28 : 36;
        if (narrow != _narrow)
        {
            _narrow = narrow;
            if (narrow) { _head.Children.Remove(_search); _tools.Children.Insert(0, _search); }
            else { _tools.Children.Remove(_search); _head.Children.Add(_search); }
            _tools.IsVisible = narrow || _choices.Count + _actions.Count > 0;
        }

        if (low != _low)
        {
            _low = low;
            _tools.Margin = new Thickness(0, 0, 0, low ? 14 : 0);
            if (low) { _sticky.Children.Remove(_tools); _flow.Children.Insert(0, _tools); }
            else { _flow.Children.Remove(_tools); _sticky.Children.Insert(1, _tools); }
        }
    }
}
