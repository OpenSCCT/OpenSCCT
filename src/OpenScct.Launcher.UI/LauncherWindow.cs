using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenScct.Launcher.Shell;
using OpenScct.Launcher.UI.Maps;
using OpenScct.Launcher.UI.News;
using OpenScct.Launcher.UI.Play;
using OpenScct.Launcher.UI.Settings;

namespace OpenScct.Launcher.UI;

/// <summary>
/// The launcher's window. It draws the launcher's state and calls its actions, and decides nothing itself. At each
/// change only the controls that differ are touched.
/// </summary>
public sealed class LauncherWindow : Window
{
    private readonly ILauncher _launcher;
    private readonly AvaloniaPlatform _platform;
    private readonly TitleBar _title;
    private readonly Footer _footer;
    private readonly PlayPage _play;
    private readonly MapsPage _maps;
    private readonly NewsPage _news = new();
    private readonly SettingsPage _settings = new();
    private readonly Panel _backdrop;
    private readonly Picture _scenery = new();
    private readonly MessageStrip _notice = new(new Thickness(32, 10));
    private readonly QuestionView _question = new();
    private readonly Grid _root;
    private IInputElement? _before;
    private LauncherPage? _page;
    private bool _started, _closing;

    /// <summary>With less movement asked for, the film waits until the player starts it here.</summary>
    private bool _filmHeld;

    public LauncherWindow(ILauncher launcher, AvaloniaPlatform platform, LauncherAssets? assets = null)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(platform);
        _launcher = launcher;
        _platform = platform;
        platform.Window = this;
        Motion.Refresh();
        _filmHeld = Motion.Reduced;
        Motion.Changed += OnMotion;

        Title = "OpenSCCT Launcher";
        using (Stream? icon = Art.Open("icon.ico")) if (icon is not null) Icon = new WindowIcon(icon);
        Width = 1180;
        Height = 740;
        MinWidth = 720;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Look.Ink;
        Foreground = Look.Text;
        FontFamily = Look.Saira;
        FontSize = 16;
        RequestedThemeVariant = ThemeVariant.Dark;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = Look.TitleHeight;
        WindowDecorationsTheme = Frame();

        _title = new TitleBar(launcher.ShowPage, this);
        _footer = new Footer(platform.OpenLink);
        _play = new PlayPage(launcher.SelectProduct, FlipFilm);
        _maps = new MapsPage(launcher, assets?.MapPicture);
        _backdrop = new Panel
        {
            IsHitTestVisible = false,
            Children =
            {
                _scenery,
                new Border
                {
                    Background = new LinearGradientBrush
                    {
                        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                        GradientStops = { new GradientStop(Color.Parse("#e60d1519"), 0), new GradientStop(Color.Parse("#8c0d1519"), 1) },
                    },
                },
            },
        };
        _root = new Grid { RowDefinitions = new RowDefinitions($"{Look.TitleHeight},*,Auto,Auto"), Children = { _backdrop, _play, _maps, _news, _settings, _notice, _footer, _question, _title } };
        Grid.SetRowSpan(_backdrop, 4);
        foreach (Control page in new Control[] { _play, _maps, _news, _settings }) Grid.SetRow(page, 1);
        Grid.SetRow(_notice, 2);
        Grid.SetRow(_footer, 3);
        // The question leaves the title bar free, so that the window can still be moved and minimised.
        Grid.SetRow(_question, 1);
        Grid.SetRowSpan(_question, 3);
        Content = _root;

        launcher.Changed += Redraw;
        Redraw();
        SizeChanged += (_, e) => Fit(e.NewSize.Width);
        Fit(Width);
        Opened += OnOpened;
        Activated += (_, _) => { Motion.Refresh(); if (_started) launcher.Activated(); };
        Closing += OnClosing;
        Closed += (_, _) => { launcher.Changed -= Redraw; Motion.Changed -= OnMotion; };
        AddHandler(KeyDownEvent, (_, _) => FocusMoves.ByKeyboard = true, RoutingStrategies.Tunnel, true);
        AddHandler(PointerPressedEvent, (_, _) => FocusMoves.ByKeyboard = false, RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, OnPreviewKey, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Bubble);
        AddHandler(GotFocusEvent, OnFocus, RoutingStrategies.Bubble, true);
    }

    /// <summary>The first frame is on screen and the launcher has begun to look around.</summary>
    internal event Action? Started;

    protected override Type StyleKeyOverride => typeof(Window);

    internal LauncherPage? GetPage() => _page;

    /// <summary>For the pictures, which are taken without movement but show the film as it usually is.</summary>
    internal void ReleaseFilm()
    {
        _filmHeld = false;
        ShowFilm();
    }

    /// <summary>Closes without asking the launcher again.</summary>
    internal void CloseNow()
    {
        _closing = true;
        Close();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_root is null) return;
        if (change.Property == WindowStateProperty)
        {
            _title.ShowState(WindowState);
            ShowFilm();
        }

        if (change.Property == WindowStateProperty || change.Property == OffScreenMarginProperty || change.Property == WindowDecorationMarginProperty ||
            change.Property == IsExtendedIntoWindowDecorationsProperty)
            Edges();
    }

    /// <summary>
    /// The system keeps the frame and the shadow. Our bar takes the place of its title bar. On a desktop that insists on
    /// its own title bar, ours keeps the pages and leaves out the three buttons.
    /// </summary>
    private void Edges()
    {
        bool own = IsExtendedIntoWindowDecorations || OperatingSystem.IsWindows();
        _title.CaptionVisible = own;
        Thickness frame = WindowDecorationMargin, off = OffScreenMargin;
        _root.Margin = own
            ? new Thickness(frame.Left + off.Left, off.Top + (OperatingSystem.IsWindows() ? 0 : frame.Left), frame.Right + off.Right, frame.Bottom + off.Bottom)
            : default;
    }

    /// <summary>No title bar and no buttons from the theme. On Linux a few pixels of frame take the resizing.</summary>
    private static ControlTheme Frame() => new(typeof(WindowDrawnDecorations))
    {
        Setters =
        {
            new Setter(WindowDrawnDecorations.TemplateProperty, new NoDecorations()),
            new Setter(WindowDrawnDecorations.DefaultTitleBarHeightProperty, Look.TitleHeight),
            new Setter(WindowDrawnDecorations.DefaultFrameThicknessProperty, new Thickness(OperatingSystem.IsWindows() ? 0 : 5)),
            new Setter(WindowDrawnDecorations.DefaultShadowThicknessProperty, default(Thickness)),
        },
    };

    private void OnOpened(object? sender, EventArgs e)
    {
        Edges();
        // The second frame starts after the first one is on screen.
        RequestAnimationFrame(_ => RequestAnimationFrame(_ => Dispatcher.UIThread.Post(() =>
        {
            if (_started) return;
            _started = true;
            _launcher.Start();
            Started?.Invoke();
            if (_scenery.Source is null) _scenery.Load("backdrop");
        }, DispatcherPriority.Background)));
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing) return;
        // The system shuts down and does not wait for an answer.
        if (e.CloseReason == WindowCloseReason.OSShutdown) _launcher.SystemClosing();
        else if (!_launcher.RequestClose()) e.Cancel = true;
    }

    private void Redraw()
    {
        LauncherState state = _launcher.State;
        bool moved = _page != state.Page;
        bool focusInPage = moved && FocusedIn(_play, _maps, _news, _settings);
        _page = state.Page;
        _title.Show(state.Page);
        _play.IsVisible = state.Page == LauncherPage.Play;
        _maps.IsVisible = state.Page == LauncherPage.Maps;
        _news.IsVisible = state.Page == LauncherPage.News;
        _settings.IsVisible = state.Page == LauncherPage.Settings;
        _backdrop.IsVisible = state.Page != LauncherPage.Play;
        if (_backdrop.IsVisible && _scenery.Source is null) _scenery.Source = Art.Load("backdrop");
        // A hidden page waits for its turn. It gets the whole state when it is shown.
        switch (state.Page)
        {
            case LauncherPage.Play: _play.Show(state); break;
            case LauncherPage.Maps: _maps.Show(state.Maps); break;
            case LauncherPage.News: _news.Show(state.News); break;
            case LauncherPage.Settings: _settings.Show(state.Settings); break;
        }

        ShowFilm();
        _footer.Show(state.Launcher);
        bool noticeFocus = _notice.HasFocus;
        _notice.Show(state.Notice);
        if (noticeFocus && state.Notice is null || focusInPage) FocusPage();
        Ask(state.Question);
    }

    private void Ask(QuestionState? question)
    {
        if (question is not null && !_question.Asking) _before = FocusManager?.GetFocusedElement();
        bool over = _question.Show(question);
        foreach (PushButton tab in _title.Tabs) tab.IsHitTestVisible = question is null;
        if (!over) return;
        IInputElement? back = _before;
        _before = null;
        Dispatcher.UIThread.Post(() =>
        {
            if (_question.Asking) return;
            if (back is Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } control && control.IsAttachedToVisualTree()) control.TakeFocus();
            else FocusPage();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The keyboard goes on from the start of the page, not from the start of the window.</summary>
    private void FocusPage() => Dispatcher.UIThread.Post(() =>
    {
        if (_question.Asking) return;
        if (_page == LauncherPage.Play) _play.FocusMain();
        else if (_page is { } page) _title.FocusTab(page);
    }, DispatcherPriority.Loaded);

    private bool FocusedIn(params ReadOnlySpan<Control> parents)
    {
        foreach (Control parent in parents) if (parent.IsKeyboardFocusWithin) return true;
        return false;
    }

    private void OnFocus(object? sender, FocusChangedEventArgs e)
    {
        if (!_question.Asking || e.Source is not Visual source || _question.IsVisualAncestorOf(source)) return;
        // Popups of the question's own lists are not in this window.
        if (_root.IsVisualAncestorOf(source)) Dispatcher.UIThread.Post(_question.Hold, DispatcherPriority.Input);
    }

    private void OnPreviewKey(object? sender, KeyEventArgs e)
    {
        if (!_question.Asking) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _question.Escape();
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _question.Asking) return;
        if (e.KeyModifiers == KeyModifiers.Control)
        {
            LauncherPage? page = e.Key switch { Key.D1 or Key.NumPad1 => LauncherPage.Play, Key.D2 or Key.NumPad2 => LauncherPage.Maps, Key.D3 or Key.NumPad3 => LauncherPage.News, Key.D4 or Key.NumPad4 => LauncherPage.Settings, _ => null };
            if (page is { } target) { _launcher.ShowPage(target); e.Handled = true; }
            else if (e.Key == Key.F && _page == LauncherPage.Maps) { _maps.FocusSearch(); e.Handled = true; }
            return;
        }

        if (e.KeyModifiers != KeyModifiers.None || _page switch { LauncherPage.News => _news, LauncherPage.Settings => (ScrollViewer)_settings, _ => null } is not { } scroll) return;
        // Notes have nothing to focus, so the page listens wherever the focus is.
        e.Handled = true;
        switch (e.Key)
        {
            case Key.PageDown: scroll.PageDown(); break;
            case Key.PageUp: scroll.PageUp(); break;
            case Key.Home: scroll.ScrollToHome(); break;
            case Key.End: scroll.ScrollToEnd(); break;
            case Key.Down: scroll.LineDown(); break;
            case Key.Up: scroll.LineUp(); break;
            default: e.Handled = false; break;
        }
    }

    private void OnMotion()
    {
        if (Motion.Reduced) _filmHeld = true;
        ShowFilm();
    }

    private void FlipFilm()
    {
        bool play = _filmHeld || !_launcher.State.FilmPlaying;
        _filmHeld = false;
        _launcher.SetFilmPlaying(play);
        ShowFilm();
    }

    private void ShowFilm()
    {
        LauncherState state = _launcher.State;
        bool chosen = state.FilmPlaying && !_filmHeld, running = false;
        foreach (BladeState blade in state.Blades) running |= blade.Running;
        _play.ShowFilm(chosen && !running && state.Page == LauncherPage.Play && WindowState != WindowState.Minimized, chosen);
    }

    private void Fit(double width)
    {
        _title.Fit(width);
        _footer.Fit(width);
        _notice.Padding = new Thickness(width < 860 ? 20 : 32, 10);
    }

    /// <summary>Without this the theme draws its own title and buttons over ours.</summary>
    private sealed class NoDecorations : IWindowDrawnDecorationsTemplate
    {
        public TemplateResult<WindowDrawnDecorationsContent> Build() => new(new WindowDrawnDecorationsContent(), new NameScope());

        object? ITemplate.Build() => Build();
    }
}
