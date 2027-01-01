using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenScct.Launcher.Shell;

namespace OpenScct.Launcher.UI.Maps;

/// <summary>
/// The cards in rows. Only the rows on screen exist as controls. The list keeps its place and its focus while the
/// launcher reports progress, and the arrow keys walk over the whole of it.
/// </summary>
internal sealed class MapWall : Panel
{
    private const double Gap = 12, Words = 77.3, Narrowest = 264;
    private readonly Dictionary<string, MapCardView> _shown = new(StringComparer.Ordinal);
    private readonly Stack<MapCardView> _spare = new();
    private readonly MapPictures _pictures;
    private IReadOnlyList<MapCard> _cards = [];
    private string? _current, _marked;
    private int _currentIndex;
    private ScrollViewer? _scroll;
    private int _columns = 1;
    private double _cardWidth = Narrowest, _cardHeight = 220;

    public MapWall(MapPictures pictures)
    {
        _pictures = pictures;
        AutomationProperties.SetName(this, "Maps");
        AutomationProperties.SetControlTypeOverride(this, AutomationControlType.List);
        KeyDown += OnKey;
    }

    public int Count => _cards.Count;

    /// <param name="marked">The map a link asked for, or null.</param>
    /// <param name="reveal">Scroll to that map and put the focus on it.</param>
    /// <returns>False while that map is not in the list yet.</returns>
    public bool Show(IReadOnlyList<MapCard> cards, string? marked = null, bool reveal = false)
    {
        bool focused = IsKeyboardFocusWithin;
        bool resized = cards.Count != _cards.Count;
        _cards = cards;
        _marked = marked;
        int at = IndexOf(reveal ? marked : _current);
        bool found = reveal && at >= 0;
        if (found) Move(at);
        // The map left the list, such as an update that is done. Its neighbour takes its place.
        if (at < 0) Move(Math.Clamp(_currentIndex, 0, Math.Max(0, cards.Count - 1)));
        else _currentIndex = at;
        if (resized) InvalidateMeasure();
        Realise();
        // The layout comes first. Before it there is nothing to scroll to.
        if (found || focused && !IsKeyboardFocusWithin) Dispatcher.UIThread.Post(FocusCurrent, DispatcherPriority.Loaded);
        return found;
    }

    public void FocusCurrent()
    {
        if (_cards.Count == 0) return;
        Reveal(_currentIndex);
        if (_current is not null && _shown.TryGetValue(_current, out MapCardView? card)) card.TakeFocus(NavigationMethod.Directional);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scroll = this.FindAncestorOfType<ScrollViewer>();
        if (_scroll is not null) _scroll.ScrollChanged += OnScroll;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_scroll is not null) _scroll.ScrollChanged -= OnScroll;
        _scroll = null;
    }

    private void OnScroll(object? sender, ScrollChangedEventArgs e) => Realise();

    private int IndexOf(string? code)
    {
        if (code is null) return -1;
        // A link may spell the code in its own way.
        if (_currentIndex < _cards.Count && _cards[_currentIndex].Code.Equals(code, StringComparison.OrdinalIgnoreCase)) return _currentIndex;
        for (int i = 0; i < _cards.Count; i++) if (_cards[i].Code.Equals(code, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private void Move(int index)
    {
        _currentIndex = index;
        _current = index >= 0 && index < _cards.Count ? _cards[index].Code : null;
    }

    private (int First, int Last) Visible()
    {
        double row = _cardHeight + Gap;
        double top = 0, height = 1200;
        if (_scroll is not null)
        {
            top = _scroll.Offset.Y - (this.TranslatePoint(default, (Visual?)_scroll.Presenter?.Child ?? this)?.Y ?? 0);
            if (_scroll.Viewport.Height > 0) height = _scroll.Viewport.Height;
        }

        // One row more on each side, so that a turn of the wheel finds its pictures ready.
        int first = Math.Max(0, (int)Math.Floor(top / row) - 1) * _columns;
        int last = Math.Min(_cards.Count, ((int)Math.Floor((top + height) / row) + 2) * _columns);
        return (first, last);
    }

    /// <summary>Makes, reuses and updates the cards in sight.</summary>
    private void Realise()
    {
        (int first, int last) = Visible();
        var wanted = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = first; i < last; i++) wanted[_cards[i].Code] = i;
        // The current card stays while it is out of sight, so that the focus has somewhere to be.
        if (_current is not null && IsKeyboardFocusWithin && _currentIndex < _cards.Count) wanted[_current] = _currentIndex;
        foreach (string code in _shown.Keys.Where(c => !wanted.ContainsKey(c)).ToList())
        {
            MapCardView gone = _shown[code];
            _shown.Remove(code);
            gone.IsVisible = false;
            _spare.Push(gone);
        }

        bool moved = false;
        foreach ((string code, int index) in wanted)
        {
            if (!_shown.TryGetValue(code, out MapCardView? view))
            {
                if (!_spare.TryPop(out view))
                {
                    view = new MapCardView(_pictures);
                    view.GotFocus += (sender, _) => { Move(((MapCardView)sender!).Index); Stops(); };
                    Children.Add(view);
                }

                view.IsVisible = true;
                _shown[code] = view;
                moved = true;
            }

            moved |= view.Index != index;
            view.Show(_cards[index], index, _cards.Count, _marked is not null && _marked.Equals(code, StringComparison.OrdinalIgnoreCase));
        }

        Stops();
        if (moved) InvalidateArrange();
    }

    /// <summary>The Tab key stops once in the list. The arrow keys go from card to card.</summary>
    private void Stops()
    {
        bool any = false;
        foreach ((string code, MapCardView view) in _shown) any |= view.IsTabStop = code == _current;
        if (!any && _shown.Count > 0) _shown.Values.MinBy(v => v.Index)!.IsTabStop = true;
    }

    private Rect Place(int index) => new(index % _columns * (_cardWidth + Gap), index / _columns * (_cardHeight + Gap), _cardWidth, _cardHeight);

    private void Lay(double width)
    {
        if (double.IsInfinity(width) || width <= 0) return;
        _columns = Math.Max(1, (int)((width + Gap) / (Narrowest + Gap)));
        _cardWidth = (width - Gap * (_columns - 1)) / _columns;
        _cardHeight = Math.Round(_cardWidth * 8 / 15) + Words;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        int columns = _columns;
        Lay(availableSize.Width);
        if (columns != _columns) Dispatcher.UIThread.Post(Realise, DispatcherPriority.Render);
        foreach (MapCardView card in _shown.Values) card.Measure(new Size(_cardWidth, _cardHeight));
        int rows = (_cards.Count + _columns - 1) / _columns;
        return new Size(0, Math.Max(0, rows * (_cardHeight + Gap) - Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (MapCardView card in _shown.Values)
        {
            if (!card.IsMeasureValid) card.Measure(new Size(_cardWidth, _cardHeight));
            card.Arrange(Place(card.Index));
        }

        return finalSize;
    }

    private void Reveal(int index)
    {
        if (_scroll is null) return;
        Rect place = Place(index);
        double above = this.TranslatePoint(default, (Visual?)_scroll.Presenter?.Child ?? this)?.Y ?? 0;
        double top = above + place.Top - 8, bottom = above + place.Bottom + 8, offset = _scroll.Offset.Y;
        if (top < offset) offset = index < _columns ? 0 : top;
        else if (bottom > offset + _scroll.Viewport.Height) offset = bottom - _scroll.Viewport.Height;
        _scroll.Offset = _scroll.Offset.WithY(Math.Max(0, offset));
        Realise();
        UpdateLayout();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (_cards.Count == 0 || e.Handled || e.KeyModifiers != KeyModifiers.None) return;
        int rows = Math.Max(1, (int)((_scroll?.Viewport.Height ?? 400) / (_cardHeight + Gap)));
        int last = _cards.Count - 1, at = _currentIndex;
        int next = e.Key switch
        {
            Key.Left => at - 1,
            Key.Right => at + 1,
            Key.Up => at - _columns,
            Key.Down => at + _columns > last && at / _columns < last / _columns ? last : at + _columns,
            Key.PageUp => Math.Max(at % _columns, at - rows * _columns),
            Key.PageDown => Math.Min(last, at + rows * _columns),
            Key.Home => 0,
            Key.End => last,
            _ => -2,
        };
        if (next == -2) return;
        // Up from the first row goes back to the filters.
        if (next < 0 && e.Key == Key.Up) return;
        e.Handled = true;
        if (next < 0 || next > last || next == at) return;
        Move(next);
        FocusCurrent();
    }
}
