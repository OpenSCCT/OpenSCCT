using System;
using System.Globalization;
using Godot;
using OpenScct.Core;
using OpenScct.Net.Discovery;
using OpenScct.Server;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>How much of a session the Play page's list has room for.</summary>
public enum PlayRowSize { Compact, Medium, Wide }

/// <summary>The columns of the Play page's list. The rows and the header share them.</summary>
public static class PlayColumns
{
    public static float Mode(PlayRowSize size) => size switch { PlayRowSize.Wide => 140f, PlayRowSize.Medium => 120f, _ => 0f };

    public static float Side(PlayRowSize size) => size switch { PlayRowSize.Wide => 165f, PlayRowSize.Medium => 108f, _ => 66f };

    public static float Ping(PlayRowSize size) => size switch { PlayRowSize.Wide => 88f, PlayRowSize.Medium => 74f, _ => 58f };

    public static float Status(PlayRowSize size) => size switch { PlayRowSize.Wide => 116f, PlayRowSize.Medium => 100f, _ => 0f };
}

/// <summary>
/// A session in the Play page's list. Moving to it with keys or a controller shows its details and Enter joins it. With
/// the mouse a click shows the details and a double-click joins: a pointer on its way to the details crosses other rows.
/// </summary>
public partial class LightPlayRow : LightButton
{
    private readonly MarginContainer _margin = new() { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };
    private readonly HBoxContainer _line = new() { Name = "Line", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Label _map, _host, _mode, _ping, _status, _places;
    private readonly (HBoxContainer Box, Label Count, SidePips Pips) _spies, _mercs;
    private PlayRowSize _size;
    private SessionItem? _session;
    private bool _hovering, _mouse, _double, _dim;

    public LightPlayRow() : this(static _ => { }, static _ => { }) { }

    public LightPlayRow(Action<LightPlayRow> choose, Action<LightPlayRow> join) : this(choose, join, new Holder()) { }

    private LightPlayRow(Action<LightPlayRow> choose, Action<LightPlayRow> join, Holder holder) : base("SessionRow", () => holder.Row?.Press(choose, join), UiLight.Slate with { A = 0.82f })
    {
        holder.Row = this;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        FocusEntered += () =>
        {
            if (!_hovering) choose(this);
        };
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _line.AddThemeConstantOverride("separation", 0);
        var text = new VBoxContainer
        {
            Name = "Names",
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        text.AddThemeConstantOverride("separation", -2);
        _map = UiLight.Trimmed(UiLight.Label("SessionMap", string.Empty, 21, UiLight.Text));
        _host = UiLight.Trimmed(UiLight.Label("SessionHost", string.Empty, 16, UiLight.Dim));
        // Room between a name that is cut and the next column.
        foreach (Label label in new[] { _map, _host }) label.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginRight = 12f });
        text.AddChild(_map);
        text.AddChild(_host);
        _line.AddChild(text);
        _mode = Cell("SessionMode");
        _spies = Side("Spies");
        _mercs = Side("Mercs");
        _places = Cell("SessionPlaces");
        _ping = Cell("SessionPing");
        _status = Cell("SessionStatus");
        _margin.AddChild(_line);
        AddChild(_margin);
        Relit = Colour;
        Fit(PlayRowSize.Wide);
    }

    /// <summary>The row reached from the press handler, which the base constructor takes before the row exists.</summary>
    private sealed class Holder
    {
        public LightPlayRow? Row { get; set; }
    }

    /// <summary>The session's key in the list.</summary>
    public string Key => _session?.Key ?? string.Empty;

    public SessionItem? Session => _session;

    public void Show(SessionItem session, MapCatalog maps)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(maps);
        _session = session;
        _dim = session.Block is not (JoinBlock.None or JoinBlock.Full);
        string map = MapTitles.Of(maps, session.Map), name = session.Name.Length > 0 ? session.Name : session.Address;
        _map.Text = map.Length > 0 ? MenuSessions.Spoken(map) : name;
        string mode = LobbySetup.ModeName((EGameMode)(byte)session.Mode);
        _mode.Text = mode;
        string status = StatusOf(session);
        _status.Text = status;
        // The small list has no column for the mode and the state: they follow the name, with what needs attention first.
        string note = session.Password ? "Password, " : string.Empty;
        _host.Text = _size == PlayRowSize.Compact ? note + (status is "In lobby" or "Password" ? mode : status) + ", " + name : name;
        _ping.Text = session.PingMs >= 0 ? string.Create(CultureInfo.InvariantCulture, $"{session.PingMs} ms") : "–";
        _places.Text = _size == PlayRowSize.Compact
            ? string.Create(CultureInfo.InvariantCulture, $"{session.Players} of {session.MaxPlayers}")
            : string.Create(CultureInfo.InvariantCulture, $"{session.Players} of {session.MaxPlayers} players");
        bool known = session.Sides is not null;
        _spies.Box.Visible = _mercs.Box.Visible = known;
        _places.Visible = !known;
        TooltipText = name;
        AccessibilityName = $"{_map.Text}, {name}, {mode}, {session.Players} of {session.MaxPlayers} players, {status}";
        Relight();
    }

    /// <summary>One or two words on what is going on in a session, or what stands in the way.</summary>
    public static string StatusOf(SessionItem session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.Block switch
        {
            JoinBlock.OtherBuild => "Other version",
            JoinBlock.MissingMap => "Map missing",
            JoinBlock.OtherMapVersion => "Other map",
            JoinBlock.SignIn => "Sign in first",
            JoinBlock.Full => "Full",
            _ when session.Password => "Password",
            _ when session.Phase is SessionPhase.Lobby => "In lobby",
            _ => "In a round",
        };
    }

    public void Fit(PlayRowSize size)
    {
        _size = size;
        bool compact = size == PlayRowSize.Compact;
        CustomMinimumSize = new Vector2(0f, compact ? 54f : size == PlayRowSize.Medium ? 66f : 80f);
        int side = compact ? 10 : 14;
        _margin.AddThemeConstantOverride("margin_left", side);
        _margin.AddThemeConstantOverride("margin_right", side);
        _mode.Visible = _status.Visible = !compact;
        Width(_mode, PlayColumns.Mode(size));
        Width(_status, PlayColumns.Status(size));
        Width(_ping, PlayColumns.Ping(size));
        Width(_spies.Box, PlayColumns.Side(size));
        Width(_mercs.Box, PlayColumns.Side(size));
        Width(_places, PlayColumns.Side(size) * 2f);
        Relight();
    }

    protected override void Hovered()
    {
        _hovering = true;
        GrabFocus();
        _hovering = false;
    }

    public override void _GuiInput(InputEvent @event)
    {
        base._GuiInput(@event);
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click)
        {
            _mouse = true;
            _double = click.DoubleClick;
        }
        else if (@event is InputEventKey or InputEventJoypadButton) _mouse = _double = false;
    }

    private void Press(Action<LightPlayRow> choose, Action<LightPlayRow> join)
    {
        bool only = _mouse && !_double;
        _mouse = _double = false;
        choose(this);
        if (!only) join(this);
    }

    private static void Width(Control control, float width) => control.CustomMinimumSize = new Vector2(width, 0f);

    private Label Cell(string name)
    {
        Label label = UiLight.Label(name, string.Empty, 18, UiLight.Text);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.SizeFlagsVertical = SizeFlags.Fill;
        _line.AddChild(label);
        return label;
    }

    private (HBoxContainer Box, Label Count, SidePips Pips) Side(string name)
    {
        var box = new HBoxContainer { Name = name, MouseFilter = MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 10);
        Label count = UiLight.Label("Count", string.Empty, 18, UiLight.Text);
        count.VerticalAlignment = VerticalAlignment.Center;
        count.SizeFlagsVertical = SizeFlags.Fill;
        var pips = new SidePips { Name = "Pips", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        box.AddChild(count);
        box.AddChild(pips);
        _line.AddChild(box);
        return (box, count, pips);
    }

    private void Colour(bool lit)
    {
        // The base constructor lights the button before this class has its labels.
        if (_status is null || _mercs.Pips is null) return;
        bool compact = _size == PlayRowSize.Compact;
        int cell = compact ? 15 : _size == PlayRowSize.Medium ? 16 : 18;
        Color text = lit ? UiLight.Ink : _dim ? UiLight.Dim : UiLight.Text;
        UiLight.Style(_map, compact ? 17 : _size == PlayRowSize.Medium ? 19 : 21, text, UiLight.Semi);
        UiLight.Style(_host, compact ? 14 : 16, lit ? UiLight.Ink : UiLight.Dim);
        foreach (Label label in new[] { _mode, _ping, _status, _places }) UiLight.Style(label, cell, text);
        if (_session?.Sides is not { } sides) return;
        Colour(_spies, sides.Spies, lit ? UiLight.SpyLit : UiLight.Spy, cell);
        Colour(_mercs, sides.Mercs, lit ? UiLight.MercLit : UiLight.Merc, cell);
    }

    private void Colour((HBoxContainer Box, Label Count, SidePips Pips) line, SessionSide side, Color colour, int cell)
    {
        bool pips = side.Places <= (_size == PlayRowSize.Compact ? 4 : SidePips.MostPips);
        UiLight.Style(line.Count, cell, colour);
        line.Count.Visible = !pips || _size == PlayRowSize.Wide;
        line.Pips.Visible = pips;
        line.Count.Text = string.Create(CultureInfo.InvariantCulture, $"{side.Players} of {side.Places}");
        line.Pips.Square = _size == PlayRowSize.Compact ? 10f : 11f;
        line.Pips.Show(side, colour);
    }
}
