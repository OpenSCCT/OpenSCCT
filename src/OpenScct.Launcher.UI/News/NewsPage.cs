using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI.News;

/// <summary>What changed in each version of each product.</summary>
internal sealed class NewsPage : ScrollViewer
{
    private readonly Label _title = new() { Text = "What’s new", FontSize = 40, FontWeight = FontWeight.Bold };
    private readonly WrapPanel _tabs = new() { ItemSpacing = 6, LineSpacing = 6 };
    private readonly Dictionary<LauncherProduct, (PushButton Chip, NewsTab Tab)> _chips = new();
    private readonly ActionSlot _releases = new() { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
    private readonly MessageStrip _message = new(new Thickness(24, 12)) { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 20) };
    private readonly StackPanel _loading;
    private readonly WorkBar _bar = new() { Height = 5, Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _entries = new() { Spacing = 26 };
    private readonly Border _page;
    private IReadOnlyList<NewsEntry> _shown = [];
    private LauncherProduct? _selected;

    public NewsPage()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        AutomationProperties.SetHeadingLevel(_title, 1);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 20, 0, 26), Children = { _tabs, _releases } };
        Grid.SetColumn(_releases, 1);
        _loading = new StackPanel { Spacing = 10, IsVisible = false, Children = { Look.Words("Loading the notes", 16), _bar } };
        _page = new Border { Child = new StackPanel { Children = { _title, new LeftBox(760) { Children = { head } }, _message, _loading, _entries } } };
        Content = _page;
        SizeChanged += (_, e) => _page.Padding = Pages.Padding(e.NewSize);
    }

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public void Show(NewsState state)
    {
        foreach (NewsTab tab in state.Tabs)
        {
            if (!_chips.TryGetValue(tab.Product, out (PushButton Chip, NewsTab Tab) known))
            {
                LauncherProduct product = tab.Product;
                known.Chip = Buttons.Chip(tab.Name, () => _chips[product].Tab.Select());
                _tabs.Children.Insert(Math.Min(_tabs.Children.Count, state.Tabs.ToList().IndexOf(tab)), known.Chip);
            }

            _chips[tab.Product] = (known.Chip, tab);
            Buttons.SetText(known.Chip, tab.Name);
            known.Chip.Chosen = tab.Selected;
        }

        foreach (LauncherProduct gone in _chips.Keys.Where(p => state.Tabs.All(t => t.Product != p)).ToList())
        {
            _tabs.Children.Remove(_chips[gone].Chip);
            _chips.Remove(gone);
        }

        _releases.Show(state.AllReleases, 38);
        _message.Show(state.Message);
        _loading.IsVisible = state.Loading && state.Entries.Count == 0;
        if (_loading.IsVisible) _bar.Show(new WorkState("Loading the notes", "", null, null));
        LauncherProduct? selected = state.Tabs.FirstOrDefault(t => t.Selected)?.Product;
        if (!Same(_shown, state.Entries))
        {
            _shown = state.Entries;
            _entries.Children.Clear();
            foreach (NewsEntry entry in state.Entries) _entries.Children.Add(Entry(entry));
        }

        if (selected != _selected)
        {
            _selected = selected;
            Offset = default;
        }
    }

    private static bool Same(IReadOnlyList<NewsEntry> a, IReadOnlyList<NewsEntry> b) => ReferenceEquals(a, b) || a.Count == b.Count &&
        a.Zip(b).All(p => p.First.Version == p.Second.Version && p.First.Date == p.Second.Date && p.First.Installed == p.Second.Installed && p.First.Items.SequenceEqual(p.Second.Items));

    private static StackPanel Entry(NewsEntry entry)
    {
        var name = Look.Words("Version " + entry.Version, 20, FontWeight.SemiBold);
        AutomationProperties.SetHeadingLevel(name, 2);
        var head = new WrapPanel { ItemSpacing = 14, Margin = new Thickness(0, 0, 0, 10), Children = { name } };
        string more = string.Join(", ", new[] { entry.Date, entry.Installed ? "installed" : null }.Where(t => t is not null));
        if (more.Length > 0)
        {
            Label note = Look.Words(char.ToUpperInvariant(more[0]) + more[1..], 15, FontWeight.Medium, Look.Quiet);
            note.VerticalAlignment = VerticalAlignment.Bottom;
            note.Margin = new Thickness(0, 0, 0, 2);
            head.Children.Add(note);
        }

        var list = new StackPanel { Spacing = 4 };
        foreach (NewsItem item in entry.Items)
        {
            Label text = Look.Words(item.Text, item.Heading ? 16 : 18, item.Heading ? FontWeight.SemiBold : FontWeight.Normal);
            text.TextWrapping = TextWrapping.Wrap;
            if (item.Heading)
            {
                text.Margin = new Thickness(0, 10, 0, 4);
                AutomationProperties.SetHeadingLevel(text, 3);
                list.Children.Add(text);
            }
            else
            {
                list.Children.Add(new Border { Background = Look.Panel, Padding = new Thickness(24, 14), Child = text });
            }
        }

        var box = new LeftBox(760) { Children = { list } };
        return new StackPanel { Children = { head, box } };
    }
}
