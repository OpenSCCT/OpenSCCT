using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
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
    private readonly StackPanel _entries = new() { Spacing = 34 };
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
        var name = Look.Words("Version " + entry.Version, 24, FontWeight.Bold);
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

        // One panel for a version. Space and bullets show what belongs together.
        var list = new StackPanel();
        NewsItem? before = null;
        foreach (NewsItem item in entry.Items)
        {
            Control line = item.Bullet ? Bullet(item) : Text(item);
            double gap = before is null ? 0 : item.Heading ? 24 : before.Heading ? 8 : item.Bullet && before.Bullet ? 7 : 12;
            line.Margin = new Thickness(0, gap, 0, 0);
            list.Children.Add(line);
            before = item;
        }

        var box = new LeftBox(760) { Children = { new Border { Background = Look.Panel, Padding = new Thickness(26, 22, 26, 24), Child = list } } };
        return new StackPanel { Children = { head, box } };
    }

    private static Label Text(NewsItem item)
    {
        Label text = Look.Words(item.Text, item.Heading ? 19 : 17, item.Heading ? FontWeight.Bold : FontWeight.Normal);
        text.TextWrapping = TextWrapping.Wrap;
        text.Line = item.Heading ? 1.3 : 1.45;
        if (item.Heading) AutomationProperties.SetHeadingLevel(text, 3);
        if (item.Marked is not { } marked) return text;
        // Every second part was between two marks.
        string[] parts = marked.Split("**");
        text.Text = null;
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Length > 0) text.Inlines!.Add(new Run(parts[i]) { FontWeight = i % 2 == 1 ? FontWeight.Bold : FontWeight.Normal });
        AutomationProperties.SetName(text, item.Text);
        return text;
    }

    private static Grid Bullet(NewsItem item)
    {
        Label text = Text(item);
        Grid.SetColumn(text, 1);
        var mark = new Border { Width = 6, Height = 6, Background = Look.Yellow, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 10, 0, 0) };
        return new Grid { ColumnDefinitions = new ColumnDefinitions("22,*"), Children = { mark, text } };
    }
}
