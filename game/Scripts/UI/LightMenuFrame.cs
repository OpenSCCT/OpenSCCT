using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Godot;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>What the "In the light" frames of Career, Learn and the libraries share: bar, main column, keys, focus and Escape.</summary>
internal abstract class LightMenuFrame
{
    private readonly Control _canvas;
    private readonly Action _enter;
    private readonly MenuDashboardService _data;
    private readonly IDisposable _watch;
    private Control? _last;
    private bool _pad;

    /// <param name="stay">What a press on the bar's current tab does. Null leaves for the main menu.</param>
    /// <param name="enter">Gives the focus to the page's first choice.</param>
    protected LightMenuFrame(MenuPage page, Control canvas, LightTab tab, Action? stay, string main, Action enter, (string Keyboard, string Pad, string Text)[] keys)
    {
        Page = page;
        _canvas = canvas;
        _enter = enter;
        UiLight.AddGround(canvas);
        Bar = new LightTopBar(tab, stay ?? Leave);
        canvas.AddChild(Bar);
        _data = MenuDashboardService.Get(page.GetTree());
        _data.Changed += OnData;
        _watch = _data.Watch();
        OnData();
        Main = new VBoxContainer { Name = main, AnchorRight = 1f, AnchorBottom = 1f };
        canvas.AddChild(Main);
        Keys = new LightKeys(Leave, keys);
        canvas.AddChild(Keys);
    }

    protected MenuPage Page { get; }

    protected LightTopBar Bar { get; }

    protected VBoxContainer Main { get; }

    public LightKeys Keys { get; }

    public PlayRowSize? Size { get; private set; }

    /// <summary>The page's own Tab groups, between the heading and the keys.</summary>
    public Func<IEnumerable<(Control Entry, Control[] Parts)>> Groups { get; set; } = static () => [];

    public void Add(Control body)
    {
        body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        Main.AddChild(body);
    }

    /// <summary>Fits the bar and the width of the main column. Returns the margin beside the page.</summary>
    protected float FitWidth(PlayRowSize size, Vector2 layout)
    {
        bool compact = size == PlayRowSize.Compact;
        float edge = UiLight.Edge(compact, layout);
        Bar.Fit(compact, edge, layout.X);
        Main.OffsetLeft = edge;
        Main.OffsetRight = -edge;
        return edge;
    }

    /// <summary>Fits the keys and the height of the main column.</summary>
    protected void FitHeight(PlayRowSize size)
    {
        Size = size;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        float foot = Keys.Fit(size), gap = compact ? 12f : medium ? 18f : 28f;
        Main.OffsetTop = (compact ? 56f : 72f) + gap;
        Main.OffsetBottom = -foot - gap;
        Main.AddThemeConstantOverride("separation", compact ? 8 : medium ? 14 : 20);
    }

    /// <summary>Shows the keys of the device in use and keeps the focus on the page.</summary>
    public void Process()
    {
        Keys.ShowKeys(_pad && SettingsStore.Current.Pad.Enabled);
        if (!Page.IsVisibleInTree() || Page.GetChildren().Concat(_canvas.GetChildren()).Any(c => c is ConfirmBox && !c.IsQueuedForDeletion())) return;
        if (Page.GetViewport().GuiGetFocusOwner() is { } focus && focus.IsVisibleInTree())
        {
            if (_canvas.IsAncestorOf(focus)) _last = focus;
        }
        else if (_last is { } last && GodotObject.IsInstanceValid(last) && last.IsVisibleInTree()) last.GrabFocus();
        else _enter();
    }

    /// <summary>Notes the device of an input. Gives the key and the item in focus when the press is for this page.</summary>
    protected bool Pressed(InputEvent input, [NotNullWhen(true)] out InputEventKey? key, [NotNullWhen(true)] out Control? focus)
    {
        _pad = LightTopBar.FromPad(input, _pad);
        (key, focus) = (null, null);
        if (!Page.IsVisibleInTree() || input is not InputEventKey { Pressed: true } press || press.IsCommandOrControlPressed() || press.AltPressed) return false;
        if (Page.GetViewport().GuiGetFocusOwner() is not { } owner || !new Control[] { Main, Keys, Bar }.Any(c => c.IsAncestorOf(owner))) return false;
        (key, focus) = (press, owner);
        return true;
    }

    public void Escape(InputEvent input)
    {
        if (UiLight.TakeEscape(Page, input)) Leave();
    }

    public void Release()
    {
        _data.Changed -= OnData;
        _watch.Dispose();
    }

    private void Leave() => FrontEnd.ShowMainMenu(Page.GetTree());

    private void OnData() => Bar.Show(_data);
}
