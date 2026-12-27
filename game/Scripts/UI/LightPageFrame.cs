using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// What a plain "In the light" page is made of (docs/MENUS.md): the ground, the bar where the page has one, a heading with a
/// line beside it, the keys, Tab from group to group, Escape and a focus that never gets lost. Each part the page adds says
/// how it fits a small, middle and large window.
/// </summary>
internal sealed partial class LightPageFrame : Node
{
    /// <summary>The page is never wider than this. On a very wide window it stands in the middle.</summary>
    private const float Widest = 1504f;

    private readonly MenuPage _page;
    private readonly Control _canvas;
    private readonly Action _leave;
    private readonly HBoxContainer _head = new() { Name = "Head" };
    private readonly Label _heading;
    private readonly VBoxContainer _main = new() { Name = "PageMain", AnchorRight = 1f, AnchorBottom = 1f };
    private readonly List<Action<PlayRowSize>> _fits = [];
    private MenuDashboardService? _data;
    private IDisposable? _watch;
    private Control? _last;
    private Vector2 _fitted;
    private bool _pad;

    /// <param name="bar">The bar along the top, or null for a page that opens over another one.</param>
    /// <param name="leave">What Escape and Back do.</param>
    public LightPageFrame(MenuPage page, Control canvas, string heading, LightTopBar? bar, Action leave, params (string Keyboard, string Pad, string Text)[] keys)
    {
        Name = "LightFrame";
        (_page, _canvas, _leave, Bar) = (page, canvas, leave, bar);
        var ground = new ColorRect { Name = "Ground", Color = UiLight.Base, MouseFilter = Control.MouseFilterEnum.Stop };
        ground.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        canvas.AddChild(ground);
        canvas.AddChild(Behind);
        Behind.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        if (bar is not null) canvas.AddChild(bar);
        canvas.AddChild(_main);
        _heading = UiLight.Label("PageHeading", heading, 38, UiLight.Text, UiLight.Wide);
        _heading.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _head.AddChild(_heading);
        Beside = UiLight.Label("HeadNote", string.Empty, 18, UiLight.Text, UiLight.Semi);
        Beside.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Beside.HorizontalAlignment = HorizontalAlignment.Right;
        Beside.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Beside.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _head.AddChild(Beside);
        _main.AddChild(_head);
        Keys = new LightKeys(leave, keys);
        canvas.AddChild(Keys);
    }

    public LightTopBar? Bar { get; }

    public LightKeys Keys { get; }

    /// <summary>Room for a picture behind the page.</summary>
    public Control Behind { get; } = new() { Name = "Behind", MouseFilter = Control.MouseFilterEnum.Ignore };

    /// <summary>The line at the right of the heading. Its room is always kept, so words there move nothing.</summary>
    public Label Beside { get; }

    /// <summary>The page's groups for Tab, in order.</summary>
    public Func<IEnumerable<(Control Entry, Control[] Parts)>> Groups { get; set; } = static () => [];

    /// <summary>Gives the focus to the page's first choice.</summary>
    public Action Enter { get; set; } = static () => { };

    public PlayRowSize Size => LightSheet.SizeOf(_canvas.Size);

    public void Add(Control body)
    {
        body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _main.AddChild(body);
    }

    public override void _Ready()
    {
        if (Bar is null) return;
        _data = MenuDashboardService.Get(GetTree());
        _data.Changed += OnData;
        _watch = _data.Watch();
        OnData();
    }

    public override void _ExitTree()
    {
        if (_data is not null) _data.Changed -= OnData;
        _watch?.Dispose();
    }

    private void OnData() => Bar!.Show(_data!);

    // ---- parts that know their sizes --------------------------------------------------------------------------------

    /// <summary>Runs now and again whenever the window becomes small, middle or large.</summary>
    public void Fit(Action<PlayRowSize> fit)
    {
        _fits.Add(fit);
        fit(Size);
    }

    /// <summary>Forgets the parts so far, for a page that builds its content anew.</summary>
    public void Forget() => _fits.Clear();

    public static T Pick<T>(PlayRowSize size, T compact, T medium, T wide) => size switch { PlayRowSize.Compact => compact, PlayRowSize.Medium => medium, _ => wide };

    /// <summary>Words that wrap.</summary>
    public Label Text(Container parent, string name, string text, (int Compact, int Medium, int Wide) size, Color colour, Font? font = null)
    {
        Label label = UiLight.Label(name, text, size.Wide, colour, font);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        parent.AddChild(label);
        Fit(s => label.AddThemeFontSizeOverride("font_size", Pick(s, size.Compact, size.Medium, size.Wide)));
        return label;
    }

    public Label Caption(Container parent, string text) => Text(parent, "Caption", text, (16, 19, 21), UiLight.Text, UiLight.Bold);

    public Label Note(Container parent, string name, string text) => Text(parent, name, text, (14, 15, 17), UiLight.Note);

    public LightButton Button(Container parent, string name, string text, Action pressed, Color? rest = null)
    {
        var button = new LightButton(name, pressed, rest ?? UiLight.Slate) { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        parent.AddChild(button);
        Fit(s => LightCareerFrame.FitButton(button, s == PlayRowSize.Compact));
        return button;
    }

    public void Gap(Container of, int compact, int medium, int wide)
    {
        string[] names = of is GridContainer ? ["h_separation", "v_separation"] : ["separation"];
        Fit(s =>
        {
            foreach (string name in names) of.AddThemeConstantOverride(name, Pick(s, compact, medium, wide));
        });
    }

    public VBoxContainer Panel(Container parent, string name)
    {
        var panel = new PanelContainer { Name = name };
        parent.AddChild(panel);
        var column = new VBoxContainer { Name = "Column" };
        panel.AddChild(column);
        Fit(s => panel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate, Pick(s, 12f, 18f, 26f), Pick(s, 8f, 12f, 18f))));
        Gap(column, 4, 6, 8);
        return column;
    }

    /// <summary>Holds words to lines of about ninety letters, however wide the page is.</summary>
    public MarginContainer Measured(Control words, int compact, int medium, int wide)
    {
        var margin = new MarginContainer { Name = "Measure", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        margin.AddChild(words);
        margin.Resized += Hold;
        Fit(_ => Hold());
        return margin;

        void Hold()
        {
            int spare = Math.Max(0, (int)margin.Size.X - Pick(Size, compact, medium, wide));
            if (margin.GetThemeConstant("margin_right") != spare) margin.AddThemeConstantOverride("margin_right", spare);
        }
    }

    // ---- layout, focus and keys -------------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        FitPage();
        Keys.ShowKeys(_pad && SettingsStore.Current.Pad.Enabled);
        if (!_page.IsVisibleInTree() || _page.IsQueuedForDeletion() || Asking) return;
        if (_page.GetViewport().GuiGetFocusOwner() is { } focus && focus.IsVisibleInTree())
        {
            if (_canvas.IsAncestorOf(focus)) _last = focus;
        }
        else if (_last is { } last && IsInstanceValid(last) && last.IsVisibleInTree()) last.GrabFocus();
        else Enter();
    }

    private bool Asking => _page.GetChildren().Concat(_canvas.GetChildren()).Any(c => c is ConfirmBox && !c.IsQueuedForDeletion());

    public void FitPage()
    {
        if (_fitted == _canvas.Size) return;
        bool changed = _fitted == Vector2.Zero || LightSheet.SizeOf(_fitted) != Size;
        _fitted = _canvas.Size;
        PlayRowSize size = Size;
        bool compact = size == PlayRowSize.Compact;
        float edge = compact ? 20f : 48f, top = Bar is null ? 0f : compact ? 56f : 72f;
        Bar?.Fit(compact, edge, _fitted.X);
        float aside = Math.Max(edge, (_fitted.X - Widest) / 2f);
        _main.OffsetLeft = aside;
        _main.OffsetRight = -aside;
        if (!changed) return;
        float foot = Keys.Fit(size), gap = Pick(size, 12f, 18f, 28f);
        _main.OffsetTop = top + gap;
        _main.OffsetBottom = -foot - gap;
        _main.AddThemeConstantOverride("separation", Pick(size, 8, 14, 20));
        _head.AddThemeConstantOverride("separation", compact ? 16 : 32);
        _head.CustomMinimumSize = new Vector2(0f, Pick(size, 38f, 50f, 54f));
        _heading.AddThemeFontSizeOverride("font_size", Pick(size, 23, 32, 40));
        Beside.AddThemeFontSizeOverride("font_size", Pick(size, 14, 16, 18));
        Beside.AddThemeConstantOverride("line_spacing", -3);
        foreach (Action<PlayRowSize> fit in _fits.ToArray()) fit(size);
    }

    public override void _Input(InputEvent @event)
    {
        _pad = LightTopBar.FromPad(@event, _pad);
        if (!_page.IsVisibleInTree() || _page.IsQueuedForDeletion() || @event is not InputEventKey { Pressed: true, Keycode: Key.Tab } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        if (_page.GetViewport().GuiGetFocusOwner() is not { } focus || !_canvas.IsAncestorOf(focus)) return;
        IEnumerable<(Control, Control[])> bar = Bar is null ? [] : [(Bar.FindChildren("*", nameof(Godot.Button), true, false).OfType<LightButton>().First(), [Bar])];
        UiLight.NextGroup([.. Groups(), (Keys.BackButton, [Keys]), .. bar], focus, key.ShiftPressed).GrabFocus();
        _page.GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (!_page.IsVisibleInTree() || _page.IsQueuedForDeletion() || Asking || @event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        _page.GetViewport().SetInputAsHandled();
        _leave();
    }
}
