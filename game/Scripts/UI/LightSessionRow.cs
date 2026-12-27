using System;
using System.Globalization;
using Godot;
using OpenScct.Net.Discovery;
using OpenScct.Core;
using OpenScct.Server;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>A session that waits for players, as the "In the light" main menu lists it: the map, the mode and each side's places.</summary>
public partial class LightSessionRow : LightButton
{
    private readonly MarginContainer _margin = new() { Name = "Margin", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Control _picture;
    private readonly TextureRect _image;
    private readonly Label _map, _facts, _places;
    private readonly VBoxContainer _sides;
    private readonly (Label Name, Label Count, SidePips Pips) _spies, _mercs;
    private (SessionSide Spies, SessionSide Mercs)? _shown;
    private readonly HBoxContainer _line;
    private bool _compact;

    public LightSessionRow() : this("Session", static _ => { }) { }

    public LightSessionRow(string name, Action<ServerEntry> join) : this(name, join, new Holder()) { }

    private LightSessionRow(string name, Action<ServerEntry> join, Holder holder)
        : base(name, () => { if (holder.Row?.Session is { } s) join(s); }, UiLight.Panel)
    {
        holder.Row = this;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _line = line;
        _picture = new ColorRect
        {
            Name = "Picture",
            Color = UiLight.Slate,
            CustomMinimumSize = new Vector2(112f, 76f),
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _image = new TextureRect
        {
            Name = "Image",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _image.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _picture.AddChild(_image);
        line.AddChild(_picture);
        var text = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        text.AddThemeConstantOverride("separation", 0);
        _map = UiLight.Trimmed(UiLight.Label("SessionMap", string.Empty, 21, UiLight.Text));
        _facts = UiLight.Trimmed(UiLight.Label("SessionFacts", string.Empty, 16, UiLight.Dim));
        text.AddChild(_map);
        text.AddChild(_facts);
        line.AddChild(text);
        _sides = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        _spies = Side("Spies");
        _mercs = Side("Mercs");
        line.AddChild(_sides);
        _places = UiLight.Label("SessionPlaces", string.Empty, 16, UiLight.Note);
        _places.SizeFlagsVertical = SizeFlags.Fill;
        _places.VerticalAlignment = VerticalAlignment.Center;
        line.AddChild(_places);
        _margin.AddChild(line);
        AddChild(_margin);
        Relit = Colour;
        Fit(compact: false);
    }

    /// <summary>The row reached from the press handler, which the base constructor takes before the row exists.</summary>
    private sealed class Holder
    {
        public LightSessionRow? Row { get; set; }
    }

    public ServerEntry? Session { get; private set; }

    public void Show(ServerEntry session, MapCatalog maps, int pingMs)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(maps);
        if (Session?.Map != session.Map) _image.Texture = MapImages.Wide(maps, session.Map);
        Session = session;
        Target(session.Id);
        _map.Text = MapTitles.Of(maps, session.Map) is { Length: > 0 } map ? MenuSessions.Spoken(map) : session.Name;
        string facts = LobbySetup.ModeName((EGameMode)(byte)session.Mode);
        if (session.Phase is not SessionPhase.Lobby) facts += ", in progress";
        if (pingMs >= 0) facts += string.Create(CultureInfo.InvariantCulture, $", {pingMs} ms");
        _facts.Text = facts;
        _shown = MenuSessions.Sides(session);
        _sides.Visible = _shown is not null;
        _places.Visible = _shown is null;
        _places.Text = string.Create(CultureInfo.InvariantCulture, $"{session.Players} of {session.MaxPlayers} players");
        TooltipText = session.Name;
        AccessibilityName = $"{_map.Text}, {facts}, {MenuSessions.Needs(session)}";
        Relight();
    }

    public void Fit(bool compact)
    {
        _compact = compact;
        CustomMinimumSize = new Vector2(0f, compact ? 66f : 96f);
        _picture.Visible = !compact;
        _line.AddThemeConstantOverride("separation", compact ? 10 : 18);
        _margin.AddThemeConstantOverride("margin_left", compact ? 14 : 10);
        _margin.AddThemeConstantOverride("margin_right", compact ? 14 : 18);
        _margin.AddThemeConstantOverride("margin_top", compact ? 4 : 10);
        _margin.AddThemeConstantOverride("margin_bottom", compact ? 4 : 10);
        Relight();
    }

    private (Label Name, Label Count, SidePips Pips) Side(string name)
    {
        var line = new HBoxContainer { Name = name, MouseFilter = MouseFilterEnum.Ignore };
        line.AddThemeConstantOverride("separation", 12);
        Label label = UiLight.Label("Side", name, 15, UiLight.Text);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Label count = UiLight.Label("Count", string.Empty, 15, UiLight.Text);
        var pips = new SidePips { Name = "Pips", SizeFlagsVertical = SizeFlags.ShrinkCenter };
        line.AddChild(label);
        line.AddChild(count);
        line.AddChild(pips);
        _sides.AddChild(line);
        return (label, count, pips);
    }

    private void Colour(bool lit)
    {
        if (_places is null) return;
        UiLight.Style(_map, _compact ? 18 : 21, lit ? UiLight.Ink : UiLight.Text, UiLight.Semi);
        UiLight.Style(_facts, _compact ? 15 : 16, lit ? UiLight.Ink : UiLight.Dim);
        UiLight.Style(_places, 16, lit ? UiLight.Ink : UiLight.Note);
        if (_shown is not { } sides) return;
        Colour(_spies, sides.Spies, lit ? UiLight.SpyLit : UiLight.Spy);
        Colour(_mercs, sides.Mercs, lit ? UiLight.MercLit : UiLight.Merc);
    }

    private void Colour((Label Name, Label Count, SidePips Pips) line, SessionSide side, Color colour)
    {
        UiLight.Style(line.Name, 15, colour);
        UiLight.Style(line.Count, 15, colour, UiLight.Semi);
        bool many = side.Places > SidePips.MostPips;
        line.Count.Visible = many;
        line.Pips.Visible = !many;
        line.Count.Text = string.Create(CultureInfo.InvariantCulture, $"{side.Players} of {side.Places}");
        line.Pips.Square = _compact ? 10f : 13f;
        line.Pips.Show(side, colour);
    }
}
