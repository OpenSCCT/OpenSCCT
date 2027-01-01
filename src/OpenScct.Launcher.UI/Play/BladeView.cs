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
using Avalonia.Threading;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.UI.Film;

namespace OpenScct.Launcher.UI.Play;

/// <summary>One product of the Play page. Closed it is a strip with its name, open it has the buttons.</summary>
internal sealed class BladeView : Panel
{
    private readonly Control _picture;
    private readonly FilmView? _film;
    private readonly Veil _veil;
    private readonly PickButton _pick;
    private readonly ScrollViewer _scroll;
    private readonly Grid _columns = new();
    private readonly StackPanel _content = new() { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _left = new(), _right = new();
    private readonly FitLabel _name = new() { FontWeight = FontWeight.Bold, Largest = 72, Smallest = 30, Line = 1.05 };
    private readonly PushButton _main = Buttons.Yellow();
    private readonly FitLabel _mainText = new() { FontFamily = Look.Condensed, FontWeight = FontWeight.Bold, Largest = 32, Smallest = 20, Line = 1, TextAlignment = TextAlignment.Center };
    private readonly WorkBar _bar = new() { IsVisible = false };
    private readonly Icon _icon = new(Shape.Warning, 18) { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 8, 0), IsVisible = false };
    private readonly Label _heading = new() { FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 3 };
    private readonly Label _detail = new() { FontSize = 16, Foreground = Look.Note, TextWrapping = TextWrapping.Wrap, MaxLines = 7 };
    private readonly StopButton _stop = new() { IsVisible = false, Margin = new Thickness(0, 0, 0, 6) };
    private readonly List<LinkButton> _links = new();
    private readonly PushButton? _filmButton;
    private readonly Border _seam = new() { Background = Look.Ink, Width = 2, HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false };
    private readonly Tween _lit;
    private BladeState _state;
    private bool _open;
    private bool _keepFocus;

    /// <summary>The button that holds the focus while there is neither a main button nor a Cancel to hold it.</summary>
    private Control? _holds;
    private bool _stacked, _compact;
    private double _contentWidth = 800, _openWidth = 860;

    public BladeView(BladeState state, Action<LauncherProduct> pick, Action? flipFilm)
    {
        _state = state;
        ClipToBounds = true;
        bool film = state.Product == LauncherProduct.Game;
        Background = film ? Look.Ink : Look.PanelSolid;
        _picture = state.Product switch
        {
            LauncherProduct.Game => _film = new FilmView(),
            LauncherProduct.Ps2 => new Disc(),
            LauncherProduct.Editor => Loading("library-editor"),
            LauncherProduct.Unreal => Loading("library-unreal"),
            _ => Loading("pc"),
        };
        _picture.IsHitTestVisible = false;
        _veil = new Veil { Film = film, IsHitTestVisible = false };
        _pick = new PickButton { Head = film ? 126 : 76 };
        _pick.Click += (_, _) => pick(_state.Product);
        _lit = new Tween(this, 0, 150, value => { _veil.Lit = value; _pick.FrameOpacity = value; });
        _pick.Painted += () => _lit.To(_pick.IsLit ? 1 : 0);

        _main.Content = _mainText;
        _main.Padding = new Thickness(12, 0);
        _main.HorizontalAlignment = HorizontalAlignment.Stretch;
        _main.Click += (_, _) => _keepFocus = true;
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { _icon, _heading } };
        Grid.SetColumn(_heading, 1);
        AutomationProperties.SetLiveSetting(_heading, AutomationLiveSetting.Polite);
        AutomationProperties.SetHeadingLevel(_name, 1);
        var status = new StackPanel { MinHeight = 46, Children = { heading, _detail } };
        _left.Children.AddRange([_main, _bar, status]);
        _right.Children.Add(_stop);
        _columns.Children.AddRange([_left, _right]);
        _content.Children.AddRange([_name, _columns]);
        _scroll = new ScrollViewer { Content = _content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        Children.AddRange([_picture, _veil, _scroll, _pick]);
        if (flipFilm is not null)
        {
            _filmButton = Buttons.Square(Shape.Pause, "Pause the video");
            _filmButton.Click += (_, _) => flipFilm();
            Children.Add(_filmButton);
        }

        Children.Add(_seam);
        _name.Text = state.Name;
        AutomationProperties.SetName(this, state.Name);
        Show(state, false, 1, false, false);
        Arrange();
    }

    private static Picture Loading(string name)
    {
        var picture = new Picture();
        picture.Load(name);
        return picture;
    }

    public LauncherProduct Product => _state.Product;

    public bool Seam { set => _seam.IsVisible = value; }

    /// <summary>How far the blade is open while it slides, 0 to 1.</summary>
    public double Slide { set => _veil.Open = value; }

    public void Show(BladeState state, bool open, int closed, bool leads, bool filmPlaying)
    {
        bool opened = open && !_open;
        if (IsKeyboardFocusWithin) _keepFocus = true;
        else if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not null) _keepFocus = false;
        bool finished = _state.Work is not null && state.Work is null;
        _state = state;
        _open = open;
        _name.Text = state.Name;
        _pick.IsVisible = !open;
        _scroll.IsVisible = open;
        _pick.Show(state.Name, state.ShortStatus, leads, closed == 1);
        _main.Show(state.Main);
        _mainText.Text = state.Main.Text;
        ToolTip.SetTip(_main, state.Main.Detail);
        ShowLinks(state);

        WorkState? work = state.Work;
        _main.IsVisible = work is null;
        _bar.IsVisible = work is not null;
        if (work is null)
        {
            _stop.IsVisible = false;
            _heading.Text = state.Heading;
            _detail.Text = state.Detail;
        }
        else
        {
            _bar.Show(work);
            _stop.Show(work);
            _heading.Text = work.Title;
            _detail.Text = work.Detail;
        }

        Severity severity = work is null ? state.Severity : Severity.Info;
        _detail.IsVisible = _detail.Text is { Length: > 0 };
        _icon.IsVisible = severity != Severity.Info;
        _icon.Ink = severity == Severity.Error ? Look.Error : Look.Yellow;
        _heading.Foreground = severity == Severity.Error ? Look.Error : Look.Text;

        if (finished)
        {
            // A second press on Cancel must not start what stands there afterwards.
            _main.Guard();
            foreach (LinkButton link in _links) link.Guard();
        }

        if (_film is not null && _filmButton is not null)
        {
            _film.Playing = filmPlaying;
            _filmButton.IsVisible = !state.Running;
        }

        if (opened) { _scroll.Offset = default; InvalidateMeasure(); }
        InvalidateArrange();
        if (_keepFocus && open) Dispatcher.UIThread.Post(KeepFocus, DispatcherPriority.Loaded);
    }

    public void ShowFilmButton(bool playing)
    {
        if (_filmButton is null) return;
        string name = playing ? "Pause the video" : "Play the video";
        ((Icon)_filmButton.Content!).Shape = playing ? Shape.Pause : Shape.Play;
        AutomationProperties.SetName(_filmButton, name);
        ToolTip.SetTip(_filmButton, name);
    }

    public bool FilmPlaying { set { if (_film is not null) _film.Playing = value; } }

    public void FocusMain()
    {
        Control? target = _main is { IsVisible: true, IsEnabled: true } ? _main : _stop is { IsVisible: true, IsEnabled: true } ? _stop : _links.FirstOrDefault(l => l.IsEnabled);
        _holds = target is LinkButton ? target : null;
        target?.Focus(NavigationMethod.Tab);
    }

    /// <summary>The focus stays in the blade when the control that had it goes away.</summary>
    private void KeepFocus()
    {
        bool better = _main is { IsVisible: true, IsEnabled: true } || _stop is { IsVisible: true, IsEnabled: true };
        if (IsKeyboardFocusWithin && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } now &&
            !(better && ReferenceEquals(now, _holds))) return;
        if (!_open || !IsEffectivelyVisible) return;
        FocusMain();
    }

    private void ShowLinks(BladeState state)
    {
        IReadOnlyList<UiAction> wanted = state.Links;
        for (int i = 0; i < wanted.Count; i++)
        {
            UiAction action = wanted[i];
            int at = _links.FindIndex(i, l => l.Action?.Text == action.Text);
            LinkButton link;
            if (at < 0)
            {
                link = new LinkButton { Margin = new Thickness(0, 0, 0, 6) };
                _links.Insert(i, link);
                _right.Children.Insert(i + 1, link);
            }
            else
            {
                link = _links[at];
                if (at != i)
                {
                    _links.RemoveAt(at);
                    _links.Insert(i, link);
                    _right.Children.Move(at + 1, i + 1);
                }
            }

            link.Show(action);
            link.Size(Big(state, i), _compact);
        }

        while (_links.Count > wanted.Count)
        {
            _links.RemoveAt(_links.Count - 1);
            _right.Children.RemoveAt(_right.Children.Count - 1);
        }
    }

    /// <summary>A way to play is as tall as the main button, and so is a button that stands alone.</summary>
    private static bool Big(BladeState state, int index) =>
        index == 0 && (state.Links[0].Icon == ActionIcon.Play || state.Links.Count == 1 && state.Work is null);

    /// <summary>Lays the open blade out for its final size, which does not change while it slides.</summary>
    public void Fit(double openWidth, double height)
    {
        double content = Math.Min(800, openWidth - 62);
        bool stacked = content < 640, compact = height < 520;
        if (stacked || compact) content = Math.Min(800, openWidth - 48);
        if (content == _contentWidth && stacked == _stacked && compact == _compact && openWidth == _openWidth) return;
        (_contentWidth, _stacked, _compact, _openWidth) = (content, stacked, compact, openWidth);
        Arrange();
        for (int i = 0; i < _links.Count; i++) _links[i].Size(Big(_state, i), compact);
    }

    private void Arrange()
    {
        double edge = _stacked || _compact ? 24 : 36;
        _content.Width = _contentWidth;
        _content.Margin = new Thickness(edge, 14, 0, edge);
        _name.Largest = _compact ? 48 : 72;
        _name.Margin = new Thickness(0, 0, _compact ? 56 : 0, _compact ? 12 : 26);
        double main = _compact ? 56 : 72;
        _main.Height = _bar.Height = _stop.Height = main;
        _columns.MinHeight = _stacked || _compact ? 0 : 186;
        _columns.ColumnDefinitions = new ColumnDefinitions(_stacked ? "*" : _contentWidth < 700 ? "1.2*,24,*" : "360,36,*");
        _columns.RowDefinitions = new RowDefinitions(_stacked ? "Auto,Auto" : "Auto");
        Grid.SetColumn(_right, _stacked ? 0 : 2);
        Grid.SetRow(_right, _stacked ? 1 : 0);
        _right.Margin = new Thickness(0, _stacked ? 14 : 0, 0, _stacked ? -6 : 0);
        _left.Children[2].Margin = new Thickness(0, _compact ? 8 : 12, 0, 0);
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (Control child in Children)
            child.Measure(ReferenceEquals(child, _scroll) ? new Size(_openWidth, availableSize.Height) : availableSize);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var all = new Rect(finalSize);
        foreach (Control child in Children)
        {
            if (ReferenceEquals(child, _scroll)) child.Arrange(all.WithWidth(_openWidth));
            else if (ReferenceEquals(child, _filmButton)) child.Arrange(_open ? new Rect(finalSize.Width - 62, 18, 44, 44) : new Rect((finalSize.Width - 44) / 2, 70, 44, 44));
            else child.Arrange(all);
        }

        return finalSize;
    }
}

/// <summary>The whole of a closed blade: an arrow, its name from bottom to top, and a frame under the pointer.</summary>
internal sealed class PickButton : PushButton
{
    private static readonly Skin Clear = new(null, Look.Text);
    private readonly Border _frame = new() { BorderBrush = Look.Paper, BorderThickness = new Thickness(3), Margin = new Thickness(5, 5, 7, 7), Opacity = 0, IsHitTestVisible = false };
    private readonly Border _arrowBox = new() { Width = 44, Height = 44, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 0, 0) };
    private readonly Icon _arrow = new(Shape.Open) { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Label _name = new() { FontWeight = FontWeight.SemiBold, Line = 1.25 };
    private readonly Label _status = new() { FontWeight = FontWeight.Medium };
    private readonly LayoutTransformControl _turned;
    private bool _single;

    public PickButton() : base(Clear, Clear)
    {
        LightOnFocus = true;
        FocusAdorner = null;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Quiet(_status, Look.Quiet, Look.Text);
        _arrowBox.Child = _arrow;
        _turned = new LayoutTransformControl
        {
            LayoutTransform = new RotateTransform(-90), Child = new StackPanel { Children = { _name, _status } },
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 26),
        };
        Content = new Panel { Children = { _turned, _arrowBox, _frame } };
        Painted += Light;
        Light();
    }

    /// <summary>The height the square buttons take above the name.</summary>
    public double Head { get; init; }

    public double FrameOpacity { set => _frame.Opacity = value; }

    public void Show(string name, string status, bool leads, bool single)
    {
        _single = single;
        _name.Text = name;
        _status.Text = status;
        _arrow.Shape = leads ? Shape.Open : Shape.Back;
        string say = $"{name}, {status}";
        if (AutomationProperties.GetName(this) != say) AutomationProperties.SetName(this, say);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        bool large = _single && availableSize.Height >= 520 && availableSize.Width >= 130;
        _name.FontSize = large ? 30 : 22;
        _status.FontSize = large ? 18 : 15;
        _status.Line = _name.LineHeight / _status.FontSize;
        double room = double.IsInfinity(availableSize.Height) ? 500 : Math.Max(60, availableSize.Height - 26 - Head);
        _name.MaxWidth = _status.MaxWidth = room;
        return base.MeasureOverride(availableSize);
    }

    private void Light()
    {
        _arrowBox.Background = IsLit ? Look.Paper : Look.Plain;
        _arrowBox.BorderBrush = IsLit ? Look.Paper : Look.Edge;
        _arrow.Ink = IsLit ? Look.Ink : Look.Text;
        _status.Foreground = IsLit ? Look.Text : Look.Quiet;
    }
}
