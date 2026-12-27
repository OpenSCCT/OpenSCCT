using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Server.Online;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// Join with IP in the "In the light" look (docs/MENUS.md): one of the ways to join, under the bar's Play. The fields and the
/// join are those of the other look.
/// </summary>
public partial class JoinWithIpScreen
{
    private readonly List<(Label Caption, LineEdit Field)> _fields = [];
    private LightTopBar? _topBar;
    private LightBackdrop? _backdrop;
    private LightKeys? _keys;
    private VBoxContainer? _column;
    private Label? _heading, _about;
    private LightRow? _join;
    private MenuDashboardService? _data;
    private IDisposable? _watch;
    private Vector2? _fitted;
    private bool _light;

    protected override Vector2 ResponsiveReference => _light ? new(1600f, 900f) : base.ResponsiveReference;

    private void BuildLight()
    {
        _light = true;
        BuildCanvas(responsive: true);
        OpenScct.Server.MapCatalog maps = OnlineService.Get(GetTree()).Catalog.Maps;
        _backdrop = new LightBackdrop(MainMenu.BackdropMaps.Select(m => MapImages.Loading(maps, m, merc: false, seed: 0)).FirstOrDefault(p => p is not null));
        PageCanvas.AddChild(_backdrop);
        _topBar = new LightTopBar(LightTab.Play, () => FrontEnd.ShowServerBrowser(GetTree()));
        PageCanvas.AddChild(_topBar);
        _column = new VBoxContainer { Name = "JoinColumn", AnchorBottom = 1f, Alignment = BoxContainer.AlignmentMode.Center };
        PageCanvas.AddChild(_column);
        _heading = UiLight.Label("Heading", "Join by address", 46, UiLight.Text, UiLight.Wide);
        _about = UiLight.Label("About", "For a session that is not in the list", 18, UiLight.Note);
        _about.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _column.AddChild(_heading);
        _column.AddChild(_about);

        (string host, int port) = Split(PresetAddress ?? OnlineSettings.Current.LastAddress);
        Address = Field("Address", "Address", host, "Address or address:port");
        Port = Field("Port", "Port", port.ToString(CultureInfo.InvariantCulture), string.Empty);
        Port.MaxLength = 5;
        Password = Field("Password", "Password", string.Empty, "If the session has one");
        Password.Secret = true;
        Password.MaxLength = LobbySetup.MaxPasswordLength;
        _status = UiLight.Label("Status", string.Empty, 18, UiLight.Text);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.AddThemeStyleboxOverride("normal", UiLight.Fill(UiLight.Line with { A = 0.92f }, 16f, 10f));
        _column.AddChild(_status);
        _join = new LightRow("JoinIp", PressJoin, large: true);
        JoinButton = _join;
        _column.AddChild(_join);
        _keys = new LightKeys(Back, ("Enter", "A", "Select"));
        PageCanvas.AddChild(_keys);
        if (PresetAddress is not null) ShowStatus("Your Discord friend’s session needs a password");
        ShowTarget();
        FitLight();
        _data = MenuDashboardService.Get(GetTree());
        _data.Changed += OnData;
        _watch = _data.Watch();
        OnData();
        (PresetAddress is null ? Address : Password).GrabFocus();

        LineEdit Field(string name, string caption, string text, string hint)
        {
            Label label = UiLight.Label(name + "Caption", caption, 18, UiLight.Text, UiLight.Semi);
            var field = new LineEdit { Name = name, Text = text, PlaceholderText = hint, AccessibilityName = caption, AccessibilityDescription = hint, CaretColumn = text.Length };
            UiLight.StyleField(field);
            // Lit means ready to type, however the focus came here.
            field.FocusEntered += () => Callable.From(() =>
            {
                if (IsInstanceValid(field) && field.HasFocus() && !field.IsEditing())
                {
                    field.Edit();
                    field.CaretColumn = field.Text.Length;
                }
            }).CallDeferred();
            field.TextSubmitted += _ => PressJoin();
            field.TextChanged += _ =>
            {
                ShowStatus(string.Empty);
                ShowTarget();
            };
            _column!.AddChild(label);
            _column.AddChild(field);
            _fields.Add((label, field));
            return field;
        }
    }

    private void OnData() => _topBar?.Show(_data!);

    public override void _ExitTree()
    {
        if (_data is not null) _data.Changed -= OnData;
        _watch?.Dispose();
        _watch = null;
    }

    private void Back()
    {
        if (FromSessions) FrontEnd.ShowServerBrowser(GetTree());
        else FrontEnd.ShowMainMenu(GetTree());
    }

    /// <summary>Says where the large button goes. A port in the address goes before the port field.</summary>
    private void ShowTarget()
    {
        string typed = Address!.Text.Trim();
        (string host, int port) = Split(typed);
        bool own = host.Length != typed.Length;
        _fields[1].Caption.Text = own ? "Port (the address has its own)" : "Port";
        string shown = own ? port.ToString(CultureInfo.InvariantCulture) : Port!.Text.Trim();
        _join!.Set("Join", host.Length == 0 ? "Enter an address first" : host + (shown.Length > 0 ? ":" + shown : string.Empty));
    }

    private void PressJoin()
    {
        ShowStatus(string.Empty);
        Join();
        FitLight();
        // Still here: the page says why. The focus goes to what has to change.
        if (_status is { Text.Length: > 0 } && !IsQueuedForDeletion()) (_status.Text.Contains("port", StringComparison.Ordinal) ? Port! : Address!).GrabFocus();
    }

    private void FitLight()
    {
        PlayRowSize size = LightSheet.SizeOf(LayoutSize);
        bool compact = size == PlayRowSize.Compact;
        float edge = UiLight.Edge(compact, LayoutSize);
        _topBar!.Fit(compact, edge, LayoutSize.X);
        _status!.Visible = _status.Text.Length > 0;
        if (_fitted == LayoutSize) return;
        _fitted = LayoutSize;
        _backdrop!.Compact = compact;
        float foot = _keys!.Fit(size);
        _column!.OffsetLeft = edge + (compact ? 0f : 26f);
        _column.OffsetRight = _column.OffsetLeft + (compact ? 440f : 560f);
        _column.OffsetTop = _topBar.OffsetBottom + 12f;
        _column.OffsetBottom = -foot - 12f;
        _column.AddThemeConstantOverride("separation", compact ? 6 : 10);
        UiLight.Style(_heading!, compact ? 30 : size == PlayRowSize.Medium ? 40 : 46, UiLight.Text, UiLight.Wide);
        foreach (Label label in new[] { _about!, _status }.Concat(_fields.Select(f => f.Caption))) label.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
        foreach ((Label caption, LineEdit field) in _fields)
        {
            // The caption stands closer to its own field than to the one above.
            caption.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginTop = compact || LayoutSize.Y < 840f ? 0f : 10f });
            field.CustomMinimumSize = new Vector2(0f, compact ? 40f : 50f);
            field.AddThemeFontSizeOverride("font_size", compact ? 17 : 20);
        }

        _join!.Fit(compact, tight: false);
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (!_light) return;
        FitLight();
        _keys!.ShowKeys(_topBar!.PadInUse && SettingsStore.Current.Pad.Enabled);
        if (IsVisibleInTree() && GetViewport().GuiGetFocusOwner() is null) Address!.GrabFocus();
    }

    /// <summary>
    /// Escape goes back also out of a field that is being typed in. A field keeps Up and Down for its caret, so they are
    /// taken here: they move between the fields.
    /// </summary>
    public override void _Input(InputEvent @event)
    {
        if (!_light || !IsVisibleInTree() || IsQueuedForDeletion()) return;
        int at = _fields.FindIndex(f => f.Field.HasFocus());
        bool down = @event.IsActionPressed("ui_down");
        if (at >= 0 && (down || (at > 0 && @event.IsActionPressed("ui_up"))))
        {
            Control next = !down ? _fields[at - 1].Field : at + 1 < _fields.Count ? _fields[at + 1].Field : _join!;
            GetViewport().SetInputAsHandled();
            next.GrabFocus();
            return;
        }

        if (@event is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) return;
        GetViewport().SetInputAsHandled();
        Back();
    }
}
