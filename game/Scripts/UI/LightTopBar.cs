using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.Tutorials;

namespace OpenScctGame.UI;

/// <summary>The pages that carry the "In the light" bar, left to right. Q and E (LB and RB) step between them.</summary>
public enum LightTab { Home, Play, Armoury, Career, Learn }

/// <summary>
/// The bar along the top of the "In the light" pages (docs/MENUS.md): the places to go, who is online, the account and
/// Options. It also knows which device the player uses, for the key hints of its page.
/// </summary>
public partial class LightTopBar : PanelContainer
{
    private static LightTopBar? _open;
    private readonly LightTab _current;
    private readonly List<LightButton> _buttons = [];
    private readonly Label _brand, _online, _accountName, _accountLevel;
    private readonly PanelContainer _accountRank;
    private readonly TextureRect _accountIcon;
    private bool _compact;
    private float _width = 1600f;

    public LightTopBar() : this(LightTab.Home, static () => { }) { }

    /// <param name="current">The page's own tab, which only marks where the player is.</param>
    /// <param name="stay">What a press on that tab does.</param>
    public LightTopBar(LightTab current, Action stay)
    {
        ArgumentNullException.ThrowIfNull(stay);
        _current = current;
        Name = "TopBar";
        AnchorRight = 1f;
        var line = new HBoxContainer { Name = "Line" };
        line.AddThemeConstantOverride("separation", 0);
        AddChild(line);
        line.AddChild(new LightMark());
        _brand = UiLight.Label("Brand", " OpenSCCT", 23, UiLight.Text, UiLight.Wide);
        line.AddChild(_brand);
        line.AddChild(new Control { Name = "BrandGap", CustomMinimumSize = new Vector2(16f, 0f), MouseFilter = MouseFilterEnum.Ignore });
        Tab(line, LightTab.Home, "TabHome", "Home", stay);
        Tab(line, LightTab.Play, "TabPlay", "Play", stay);
        Tab(line, LightTab.Armoury, "Armoury", "Armoury", stay);
        Tab(line, LightTab.Career, "StatsPage", "Career", stay);
        Tab(line, LightTab.Learn, "Tutorials", "Learn", stay);
        line.AddChild(new Control { Name = "Gap", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _online = UiLight.Label("PlayersOnline", string.Empty, 18, UiLight.Dim);
        _online.VerticalAlignment = VerticalAlignment.Center;
        line.AddChild(_online);

        AccountButton = Add(line, "Account", string.Empty, () =>
        {
            if (AccountStay is { } stayThere) stayThere();
            else FrontEnd.ShowAccount(GetTree());
        });
        var account = new HBoxContainer { Name = "AccountLine", MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        account.AddThemeConstantOverride("separation", 10);
        account.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _accountName = UiLight.Label("AccountName", string.Empty, 18, UiLight.Text, UiLight.Semi);
        _accountName.ClipText = true;
        _accountName.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _accountLevel = UiLight.Label("AccountLevel", string.Empty, 16, UiLight.Text, UiLight.Semi);
        _accountLevel.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _accountIcon = new TextureRect
        {
            Name = "RankIcon", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(28f, 28f), MouseFilter = MouseFilterEnum.Ignore,
        };
        // The insignia keep their own colours: the dark ground behind them stays while the tab is lit.
        _accountRank = new PanelContainer { Name = "AccountRank", MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _accountRank.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Line, 7f, 2f));
        var mark = new HBoxContainer { Name = "Rank", MouseFilter = MouseFilterEnum.Ignore };
        mark.AddThemeConstantOverride("separation", 6);
        mark.AddChild(_accountIcon);
        mark.AddChild(_accountLevel);
        _accountRank.AddChild(mark);
        account.AddChild(_accountName);
        account.AddChild(_accountRank);
        AccountButton.AddChild(account);
        AccountButton.Relit = lit => _accountName.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
        OptionsButton = Add(line, "Options", "Options", () => FrontEnd.ShowOptions(GetTree()));
    }

    /// <summary>The page's own tab.</summary>
    public LightButton Current { get; private set; } = null!;

    public LightButton AccountButton { get; }

    /// <summary>On the Account page itself: what a press on the account does there.</summary>
    public Action? AccountStay { get; init; }

    public LightButton OptionsButton { get; }

    /// <summary>A controller gave the last input.</summary>
    public bool PadInUse { get; private set; }

    /// <summary>A controller key's name while a controller is in use, else the keyboard's.</summary>
    public string KeyName(string keyboard, string pad) => PadInUse && SettingsStore.Current.Pad.Enabled ? pad : keyboard;

    public override void _EnterTree() => _open = this;

    public override void _ExitTree()
    {
        if (_open == this) _open = null;
    }

    private void Tab(Container line, LightTab tab, string name, string text, Action stay)
    {
        LightButton button = Add(line, name, text, tab == _current ? stay : () => Open(tab));
        if (tab != _current) return;
        button.Mark(LightEdge.Bottom);
        Current = button;
    }

    private LightButton Add(Container line, string name, string text, Action pressed)
    {
        var button = new LightButton(name, pressed) { Text = text };
        _buttons.Add(button);
        line.AddChild(button);
        return button;
    }

    private void Open(LightTab tab)
    {
        if (tab == LightTab.Home) FrontEnd.ShowMainMenu(GetTree());
        else if (tab == LightTab.Armoury) FrontEnd.ShowArmoury(GetTree());
        else if (tab == LightTab.Career) FrontEnd.ShowStats(GetTree());
        else if (tab == LightTab.Learn) TutorialsScreen.Show(GetTree());
        else FrontEnd.ShowServerBrowser(GetTree());
    }

    /// <summary>
    /// Goes to the neighbouring page (the shoulder buttons; Q and E). True when a page with this bar has the focus, also at
    /// the last tab: the press is used up there.
    /// </summary>
    public static bool Step(int direction)
    {
        if (_open is not { } bar || !IsInstanceValid(bar) || !bar.IsVisibleInTree() || bar.IsQueuedForDeletion() ||
            bar.GetViewport().GuiGetFocusOwner() is not { } focus || !bar.GetParent().IsAncestorOf(focus)) return false;
        // A question lies on the page's canvas or over it, the help page over it.
        Node canvas = bar.GetParent();
        foreach (Node box in canvas.GetChildren())
            if (box is ConfirmBox && !box.IsQueuedForDeletion()) return false;
        foreach (Node over in canvas.GetParent().GetChildren())
            if (over != canvas && over is (Control { Visible: true } or CanvasLayer { Visible: true }) && !over.IsQueuedForDeletion()) return false;
        int next = (int)bar._current + direction;
        if (Enum.IsDefined((LightTab)next)) bar.Open((LightTab)next);
        return true;
    }

    public void Fit(bool compact, float edge, float width)
    {
        _compact = compact;
        _width = width;
        OffsetBottom = compact ? 56f : 72f;
        AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, edge));
        _brand.Visible = !compact;
        foreach (LightButton button in _buttons)
        {
            button.Padding = compact ? 12f : 20f;
            button.AddThemeFontSizeOverride("font_size", compact ? 17 : 20);
            button.Relight();
        }

        // The narrowest bar leaves the count out: names and places come first.
        _online.Visible = width >= 900f;
        FitAccount();
    }

    /// <summary>The players online and the account.</summary>
    public void Show(MenuDashboardService data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _online.Text = data.Games.Unavailable ? "Offline " : data.Status is { Unavailable: false, Value.PlayersOnline: { } count }
            ? string.Create(CultureInfo.InvariantCulture, $"{count:N0} online ") : string.Empty;
        AccountInfo? account = data.SignedIn ? data.Account : null;
        PlayerRank rank = RankBadge.OfAccount(account);
        _accountName.Text = !data.SignedIn ? "Sign in" : account?.Name is { Length: > 0 } name ? name : "Signed in";
        _accountLevel.Text = rank.IsNone ? string.Empty : RankBadge.Text(rank);
        _accountIcon.Texture = RankIcons.For(rank, 56);
        _accountRank.Visible = !rank.IsNone;
        AccountButton.TooltipText = rank.IsNone ? _accountName.Text : _accountName.Text + "\n" + RankBadge.Describe(rank);
        AccountButton.AccessibilityName = _accountName.Text;
        FitAccount();
    }

    /// <summary>The account button takes its size from the name and rank it holds, up to a limit.</summary>
    private void FitAccount()
    {
        int size = _compact ? 16 : 18;
        _accountName.AddThemeFontSizeOverride("font_size", size);
        float name = _accountName.GetThemeFont("font").GetStringSize(_accountName.Text, HorizontalAlignment.Left, -1f, size).X + 2f;
        _accountName.CustomMinimumSize = new Vector2(Math.Min(name, _compact ? 130f : _width < 1500f ? 160f : 260f), 0f);
        float level = _accountRank.Visible ? _accountRank.GetCombinedMinimumSize().X + 10f : 0f;
        AccountButton.CustomMinimumSize = new Vector2(_accountName.CustomMinimumSize.X + level + (_compact ? 24f : 40f), 0f);
    }

    public override void _Input(InputEvent @event) => PadInUse = FromPad(@event, PadInUse);

    /// <summary>Whether a controller is in use after an input. A menu key the controller made does not count as the keyboard.</summary>
    internal static bool FromPad(InputEvent e, bool before) => e switch
    {
        InputEventJoypadButton or InputEventJoypadMotion { AxisValue: > 0.5f or < -0.5f } => true,
        InputEventMouseMotion or InputEventMouseButton => false,
        InputEventKey when !PadMenus.ButtonPressedNear(Time.GetTicksMsec()) => false,
        _ => before,
    };

    /// <summary>Q and E. A text field that is being typed in takes them first.</summary>
    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Q or Key.E } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        Viewport view = GetViewport();
        // Letters belong to a text field while it has the focus.
        if (view.GuiGetFocusOwner() is LineEdit) return;
        if (Step(key.Keycode == Key.Q ? -1 : 1)) view.SetInputAsHandled();
    }
}
