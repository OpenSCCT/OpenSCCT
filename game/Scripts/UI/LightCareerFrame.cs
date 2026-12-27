using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// What the career's pages in the "In the light" look share: the bar, the heading with its parts, the keys and the focus.
/// The pages under Learn (<see cref="LightLearn"/>) have the same frame.
/// </summary>
internal sealed class LightCareerFrame
{
    private readonly MenuPage _page;
    private readonly Control _canvas;
    private readonly Action _enter;
    private readonly LightTopBar _bar;
    private readonly VBoxContainer _main;
    private readonly MenuDashboardService _data;
    private readonly IDisposable _watch;
    private Control? _last;
    private bool _pad;

    /// <param name="enter">Gives the focus to the page's first choice.</param>
    public LightCareerFrame(MenuPage page, Control canvas, CareerPart part, Action<CareerPart> open, Action enter, params (string Keyboard, string Pad, string Text)[] keys)
        : this(page, canvas, LightTab.Career, "Career", new LightCareerHead(part, open), () => open(CareerPart.Overview), enter, keys) { }

    /// <param name="place">Comes before the name of the page's main part.</param>
    /// <param name="stay">What a press on the bar's own tab does.</param>
    public LightCareerFrame(MenuPage page, Control canvas, LightTab tab, string place, LightCareerHead head, Action stay, Action enter, (string Keyboard, string Pad, string Text)[] keys)
    {
        _page = page;
        _canvas = canvas;
        _enter = enter;
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base };
        ground.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        canvas.AddChild(ground);
        _bar = new LightTopBar(tab, stay);
        canvas.AddChild(_bar);
        _data = MenuDashboardService.Get(page.GetTree());
        _data.Changed += OnData;
        _watch = _data.Watch();
        OnData();
        _main = new VBoxContainer { Name = place + "Main", AnchorRight = 1f, AnchorBottom = 1f };
        canvas.AddChild(_main);
        Head = head;
        _main.AddChild(Head);
        Keys = new LightKeys(Leave, keys);
        canvas.AddChild(Keys);
    }

    public LightCareerHead Head { get; }

    public LightKeys Keys { get; }

    public PlayRowSize? Size { get; private set; }

    /// <summary>The page stays this wide in the middle of a wider window. Without a value it takes all of it.</summary>
    public float MostWidth { get; init; } = float.PositiveInfinity;

    public void Add(Control body)
    {
        body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _main.AddChild(body);
    }

    /// <summary>The page's own groups for Tab go between the heading and the keys.</summary>
    public Func<IEnumerable<(Control Entry, Control[] Parts)>> Groups { get; set; } = static () => [];

    /// <summary>Fits the frame to the window. True when the page has to fit its own parts too.</summary>
    public bool Fit(Vector2 layout)
    {
        PlayRowSize size = LightSheet.SizeOf(layout);
        bool compact = size == PlayRowSize.Compact;
        float edge = UiLight.Edge(compact, layout);
        _bar.Fit(compact, edge, layout.X);
        float side = Math.Max(edge, (layout.X - MostWidth) * 0.5f);
        _main.OffsetLeft = side;
        _main.OffsetRight = -side;
        if (Size == size) return false;
        Size = size;
        float foot = Keys.Fit(size), gap = compact ? 12f : size == PlayRowSize.Medium ? 18f : 28f;
        _main.OffsetTop = (compact ? 56f : 72f) + gap;
        _main.OffsetBottom = -foot - gap;
        _main.AddThemeConstantOverride("separation", compact ? 8 : size == PlayRowSize.Medium ? 14 : 20);
        Head.Fit(size);
        return true;
    }

    /// <summary>Shows the keys of the device in use and keeps the focus on the page.</summary>
    public void Process()
    {
        Keys.ShowKeys(_pad && SettingsStore.Current.Pad.Enabled);
        if (!_page.IsVisibleInTree() || _page.GetChildren().Concat(_canvas.GetChildren()).Any(c => c is ConfirmBox && !c.IsQueuedForDeletion())) return;
        if (_page.GetViewport().GuiGetFocusOwner() is { } focus && focus.IsVisibleInTree())
        {
            if (_canvas.IsAncestorOf(focus)) _last = focus;
        }
        else if (_last is { } last && GodotObject.IsInstanceValid(last) && last.IsVisibleInTree()) last.GrabFocus();
        else _enter();
    }

    /// <summary>Tab goes from group to group.</summary>
    public void Input(InputEvent input)
    {
        _pad = LightTopBar.FromPad(input, _pad);
        if (!_page.IsVisibleInTree() || input is not InputEventKey { Pressed: true, Keycode: Key.Tab } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        if (_page.GetViewport().GuiGetFocusOwner() is not { } focus || !new Control[] { _main, Keys, _bar }.Any(c => c.IsAncestorOf(focus))) return;
        UiLight.NextGroup(
        [
            (Head.Current, [Head]), .. Groups(), (Keys.BackButton, [Keys]), (_bar.Current, [_bar]),
        ], focus, key.ShiftPressed).GrabFocus();
        _page.GetViewport().SetInputAsHandled();
    }

    public void Escape(InputEvent input)
    {
        if (!_page.IsVisibleInTree() || _page.IsQueuedForDeletion() || input is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        _page.GetViewport().SetInputAsHandled();
        Leave();
    }

    public void Release()
    {
        _data.Changed -= OnData;
        _watch.Dispose();
    }

    private void Leave() => FrontEnd.ShowMainMenu(_page.GetTree());

    private void OnData() => _bar.Show(_data);

    /// <summary>A row that says which progress is shown. A press shows the other.</summary>
    public static LightValueRow ProgressRow(Action changed)
    {
        LightValueRow? row = null;
        row = new LightValueRow("ProgressRow", () =>
        {
            ProgressSourceBar.Offline = !ProgressSourceBar.Offline;
            ShowProgress(row!);
            changed();
        }) { TooltipText = "Online is your account’s progress. Offline is kept on this PC. Select to see the other." };
        ShowProgress(row);
        return row;
    }

    private static void ShowProgress(LightValueRow row) => row.Set("Progress", ProgressSourceBar.Offline ? "Offline" : "Online");

    public static void FitButton(LightButton button, bool compact)
    {
        button.CustomMinimumSize = new Vector2(0f, compact ? 36f : 46f);
        button.Padding = compact ? 10f : 14f;
        button.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
        button.Relight();
    }
}
