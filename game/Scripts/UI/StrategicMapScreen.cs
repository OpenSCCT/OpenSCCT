using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Provenance;

namespace OpenScctGame.UI;

/// <summary>The positions of the local player (null without a pawn) and the team mates.</summary>
public readonly record struct StrategicMapLive(StrategicMapPosition? You, IReadOnlyList<StrategicMapPosition> Mates)
{
    public static readonly StrategicMapLive Nobody = new(null, Array.Empty<StrategicMapPosition>());
}

/// <summary>
/// The Strategic map page (<c>GUI.StrategicMap</c>, spec/hud/strategic-map.md; docs/MENUS.md). In a match
/// <see cref="Live"/> is set and the players show. From the Lobby Room it is a plain overview.
/// </summary>
public partial class StrategicMapScreen : MenuPage
{
    [Provenance(ProvenanceKind.Decoded, "GUI.StrategicMap defaults TitlePage")]
    public const string PageTitle = "Strategic map";

    [Provenance(ProvenanceKind.Decoded, "GUI.StrategicMap defaults ButtonUp, ButtonDown captions")]
    public const string UpCaption = "Up", DownCaption = "Down";

    public const string NoPictureText = "No map picture";

    private readonly StrategicMapModel _model;
    private StrategicMapView? _view;
    private double _timer;

    public StrategicMapScreen(StrategicMapData data)
    {
        Name = "StrategicMap";
        _model = new StrategicMapModel(data ?? StrategicMapData.Empty);
    }

    /// <summary>The current positions, asked every half second. Null in the lobby, which has no markers.</summary>
    public Func<StrategicMapLive>? Live { get; init; }

    /// <summary>Whether Escape and the right mouse button close the page. In a match the menu does that.</summary>
    public bool OwnKeys { get; init; }

    public StrategicMapModel Model => _model;

    /// <summary>Raised by Back and, with <see cref="OwnKeys"/>, by Escape.</summary>
    public event Action? Closed;

    [PortOf("def:GUI.StrategicMap", Spec = "spec/hud/strategic-map.md#rules")]
    public override void _Ready()
    {
        BuildLight();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight();
        _timer += delta;
        if (_timer < StrategicMapModel.TimerSeconds)
        {
            return;
        }

        _timer -= StrategicMapModel.TimerSeconds;
        StrategicMapLive live = Now();
        _model.Tick(live.You, live.Mates);
        _seen = live;
        Refresh();
    }

    public override void _Input(InputEvent @event)
    {
        LightInput(@event);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!OwnKeys)
        {
            return;
        }

        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } or InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
        {
            GetViewport().SetInputAsHandled();
            Close();
        }
    }

    private void Close() => Closed?.Invoke();

    /// <summary>The live positions. Without a source, or when it throws, there are no markers.</summary>
    private StrategicMapLive Now()
    {
        if (Live is null)
        {
            return StrategicMapLive.Nobody;
        }

        try
        {
            StrategicMapLive live = Live();
            return live.Mates is null ? live with { Mates = Array.Empty<StrategicMapPosition>() } : live;
        }
        catch (Exception e) when (e is NullReferenceException or InvalidOperationException or ObjectDisposedException)
        {
            return StrategicMapLive.Nobody;
        }
    }

    private void Refresh()
    {
        RefreshLight();
    }
}

/// <summary>The map's markers: a view cone for the player and dots for team mates.</summary>
public partial class StrategicMapView : Control
{
    // GUI.StrategicMap defaults: the picture is 256 units square, the "you are here" marker 20 and a mate 32.
    private const float PictureUnits = 256f, YouUnits = 20f, MateUnits = 32f;

    [Provenance(ProvenanceKind.Decoded, "GUI.StrategicMap defaults ShowSpotColor, HideSpotColor, ShowTeamMateColor, HideTeamMateColor")]
    private static readonly Color ShowSpot = Rgb(255, 255, 255), HideSpot = Rgb(49, 63, 49), ShowMate = Rgb(254, 183, 75), HideMate = Rgb(99, 60, 1);

    private static readonly Dictionary<string, Texture2D?> Pictures = new(StringComparer.OrdinalIgnoreCase);

    private readonly StrategicMapModel _model;

    /// <summary>Draws only the markers, for the light look, where <see cref="LightPlan"/> draws the picture.</summary>
    public bool Light { get; init; }

    /// <summary>The team mates' colour in the light look.</summary>
    public Color MateColour { get; init; }

    public StrategicMapView(StrategicMapModel model)
    {
        _model = model;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        if (Light)
        {
            DrawLight();
            return;
        }

        var rect = new Rect2(Vector2.Zero, Size);
        DrawStyleBox(UiStyle.ThumbBox(), rect);
        Rect2 inner = rect.Grow(-2f);
        if (Load(_model.Picture) is { } picture)
        {
            DrawTextureRect(picture, inner, false);
        }
        else
        {
            Font font = GetThemeDefaultFont();
            int size = GetThemeDefaultFontSize();
            DrawString(font, new Vector2(inner.Position.X, inner.GetCenter().Y + size * 0.35f), StrategicMapScreen.NoPictureText, HorizontalAlignment.Center, inner.Size.X, size, UiStyle.Dim);
        }

        float scale = inner.Size.X / PictureUnits;
        DrawPlaces(inner, scale);
        if (_model.You is { } you)
        {
            DrawYou(inner, you, YouUnits * scale, _model.Bright ? ShowSpot : HideSpot);
        }

        foreach (StrategicMapMarker? mate in _model.Mates)
        {
            if (mate is { } m)
            {
                DrawMate(inner, m, MateUnits * scale, _model.Bright ? ShowMate : HideMate);
            }
        }
    }

    private void DrawLight()
    {
        var inner = new Rect2(Vector2.Zero, Size);
        foreach (StrategicMapPlace place in _model.Data.Places)
            if (place.Floor == _model.FloorIndex && place.U is >= 0f and <= 1f && place.V is >= 0f and <= 1f)
                LightPlan.DrawNumber(this, new Vector2(place.U, place.V) * Size, place.Number, Mathf.Max(13, (int)(Size.X / 22f)));

        // A dark edge keeps the markers readable on light rooms. They blink as in the original.
        float unit = Size.X / PictureUnits, blink = _model.Bright ? 1f : 0.65f;
        foreach (StrategicMapMarker? mate in _model.Mates)
        {
            if (mate is not { } m) continue;
            Vector2 at = new Vector2(m.U, m.V) * Size;
            DrawCircle(at, unit * 5f, UiLight.Ink, true, -1f, true);
            DrawCircle(at, unit * 3.6f, MateColour with { A = blink }, true, -1f, true);
        }

        if (_model.You is not { } you) return;
        DrawCircle(inner.Position + new Vector2(you.U, you.V) * Size, unit * 5.4f, UiLight.Ink, true, -1f, true);
        DrawYou(inner, you, YouUnits * unit, UiLight.Paper with { A = blink });
    }

    /// <summary>The numbers of the map's places on the shown floor, at the legend's text size.</summary>
    private void DrawPlaces(Rect2 inner, float scale)
    {
        Font font = GetThemeDefaultFont();
        int fontSize = Mathf.Max(10, (int)(14f * scale));
        foreach (StrategicMapPlace place in _model.Data.Places)
        {
            if (place.Floor != _model.FloorIndex || place.U is < 0f or > 1f || place.V is < 0f or > 1f)
            {
                continue;
            }

            string text = place.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Vector2 extent = font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize);
            Vector2 baseline = inner.Position + new Vector2(place.U, place.V) * inner.Size + new Vector2(-extent.X / 2f, extent.Y / 4f);
            DrawStringOutline(font, baseline, text, HorizontalAlignment.Left, -1, fontSize, 3, Colors.Black);
            DrawString(font, baseline, text, HorizontalAlignment.Left, -1, fontSize, ShowSpot);
        }
    }

    private void DrawYou(Rect2 inner, StrategicMapMarker m, float size, Color colour)
    {
        Vector2 at = inner.Position + new Vector2(m.U, m.V) * inner.Size;
        DrawSetTransform(at, m.Angle, Vector2.One);
        // A dot with a view cone in the player's facing direction (0: right).
        float r = size * 0.5f;
        DrawColoredPolygon([new Vector2(0f, 0f), new Vector2(r * 1.6f, -r * 0.9f), new Vector2(r * 1.6f, r * 0.9f)], colour with { A = colour.A * 0.45f });
        DrawCircle(Vector2.Zero, r * 0.45f, colour);

        DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
    }

    private void DrawMate(Rect2 inner, StrategicMapMarker m, float size, Color colour)
    {
        Vector2 at = inner.Position + new Vector2(m.U, m.V) * inner.Size;

        DrawCircle(at, size * 0.16f, colour);
        DrawArc(at, size * 0.26f, 0f, Mathf.Tau, 24, colour, 1.5f);
    }

    internal static Texture2D? Load(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        if (Pictures.TryGetValue(path, out Texture2D? cached))
        {
            return cached;
        }

        var image = new Image();
        Texture2D? texture = image.Load(path) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
        Pictures[path] = texture;
        return texture;
    }

    private static Color Rgb(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f, 1f);
}
