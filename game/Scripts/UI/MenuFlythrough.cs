using System;
using System.Linq;
using Godot;
using OpenScctGame.Options;
using OpenScctGame.Render;

namespace OpenScctGame.UI;

/// <summary>
/// Slow camera flights through one of the original maps behind the main menu (docs/MENUS.md "Map flythroughs"), drawn by
/// the game itself. The map is built a little every frame once the menu has been on screen for a moment, under the still
/// picture. A PC that drops frames gets a smaller picture first and then the still one.
/// </summary>
public partial class MenuFlythrough : Control
{
    private const double StartDelay = 1.5, FadeIn = 1.5, FadeOut = 0.9, WindowSeconds = 2.0;

    /// <summary>A window is slow when its frames took this much longer than before the map, and longer than 1/50 s.</summary>
    private const double SlowFactor = 1.2, SlowFrame = 1.0 / 50.0;

    /// <summary>Slow windows in a row that make the picture smaller, and at the smallest end the flythroughs for this run.</summary>
    private const int SlowWindows = 2;

    /// <summary>The picture's size against the window's, from the first try to the last.</summary>
    private static readonly float[] Scales = [1f, 0.75f, 0.5f];

    /// <summary>The largest picture drawn: a 4K window gets it enlarged.</summary>
    private const float MostPixels = 2560f * 1440f;

    private static string[]? _maps;
    private static int _next, _scale;
    private static bool _tooSlow;
    private static MenuFlythrough? _current;

    private readonly TextureRect _picture;
    private MenuFlythroughMap? _map;
    private double _waited, _shownTime, _flightTime, _windowTime, _restTime;
    private int _windowFrames, _restFrames, _slow, _flight, _failed;
    private bool _cut;

    private MenuFlythrough()
    {
        Name = "Flythrough";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Modulate = Colors.Transparent;
        Visible = false;
        var dark = new ColorRect { Name = "Dark", Color = UiLight.Base, MouseFilter = MouseFilterEnum.Ignore };
        dark.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dark);
        _picture = new TextureRect
        {
            Name = "Map", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore, TextureFilter = TextureFilterEnum.Linear,
        };
        _picture.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_picture);
    }

    /// <summary>A smoke run that shows the flythroughs, in a window nobody looks at: its own test, or any with SVM_MENU_MAP set.</summary>
    internal static bool InSmoke { get; set; } = System.Environment.GetEnvironmentVariable("SVM_MENU_MAP") is { Length: > 0 };

    /// <summary>This PC has a map with flights and this run may show it (never a smoke run, whose pictures must not change).</summary>
    public static bool Available => (!SettingsStore.Isolated || InSmoke) && DisplayServer.GetName() != "headless" && Maps.Length > 0;

    /// <summary>The player wants them: on in Options, without the accessibility setting for less movement.</summary>
    private static bool On => SettingsStore.Current.MenuFlythroughs && !SettingsStore.Current.Accessibility.ReduceMotion && !_tooSlow;

    /// <summary>The menu shows its own switch. Reduced motion decides alone, so then there is nothing to switch.</summary>
    public static bool HasSwitch => Available && !SettingsStore.Current.Accessibility.ReduceMotion;

    /// <summary>The words of the menu's own switch.</summary>
    public static string SwitchText => On ? "Flythroughs on" : "Flythroughs off";

    /// <summary>A map is on screen (diagnostics).</summary>
    public bool Playing => _map is { Ready: true };

    /// <summary>A map is being built under the still picture (diagnostics).</summary>
    internal MenuFlythroughMap? Map => _map;

    public static MenuFlythrough? Create() => Available ? new MenuFlythrough() : null;

    /// <summary>Turns the flythroughs on or off and saves that. Turning them on also tries again on a PC that was too slow.</summary>
    public static void Switch()
    {
        bool on = !SettingsStore.Current.MenuFlythroughs || _tooSlow;
        if (_tooSlow) _scale = 0;
        _tooSlow = false;
        SettingsStore.Current.MenuFlythroughs = on;
        SettingsStore.Persist();
    }

    /// <summary>The installed maps that have flights, in a random order for this run.</summary>
    private static string[] Maps => _maps is { Length: > 0 } ? _maps : _maps = FindMaps();

    private static string[] FindMaps()
    {
        string? wanted = System.Environment.GetEnvironmentVariable("SVM_MENU_MAP");
        string[] found = MenuFlights.ByMap.Keys.Where(id => (wanted is not { Length: > 0 } || id == wanted) && MapBuilder.FindMapFolder(id) is not null).ToArray();
        Random.Shared.Shuffle(found);
        return found;
    }

    /// <summary>Frees the menu's map now. A round calls it before it builds its own, while the menu may still be there.</summary>
    public static void Release()
    {
        if (_current is not { } flythrough) return;
        flythrough.Unload();
        flythrough.SetProcess(false);
    }

    public override void _EnterTree() => _current = this;

    public override void _ExitTree()
    {
        Unload();
        if (_current == this) _current = null;
    }

    public override void _Process(double delta)
    {
        if (!On)
        {
            Rest(delta);
            return;
        }

        // Nobody watches a menu behind another window or page, so it costs nothing there.
        bool watched = (InSmoke || GetWindow().HasFocus()) && GetParent<CanvasItem>().IsVisibleInTree();
        _map?.Draw(watched);
        if (!watched) return;

        if (_map is null)
        {
            // A long frame is the page still starting: it counts neither as waiting nor as the menu's normal speed.
            bool starting = delta > 0.1;
            _waited += starting ? 0.0 : delta;
            // The first half is the page's own start. The second half shows how fast the menu runs without a map.
            if (_waited > StartDelay * 0.5 && !starting) (_restTime, _restFrames) = (_restTime + delta, _restFrames + 1);
            if (_waited >= StartDelay) Open();
            return;
        }

        if (!_map.Ready)
        {
            try
            {
                _map.Step();
            }
            catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or System.Text.Json.JsonException or
                System.Collections.Generic.KeyNotFoundException or InvalidOperationException or ArgumentException or FormatException)
            {
                // A map that cannot be read leaves the still picture; the next visit tries another one.
                GD.PushWarning($"The menu could not show {_map.Id}: {e.Message}");
                Unload();
                _tooSlow = ++_failed >= Maps.Length;
                return;
            }

            if (_map.Ready) Begin();
            return;
        }

        Fly(delta);
        Watch(delta);
    }

    private void Open()
    {
        string id = Maps[_next++ % Maps.Length];
        if (MapBuilder.FindMapFolder(id) is { } folder) _map = new MenuFlythroughMap(this, id, folder, MenuFlights.ByMap[id]);
    }

    private void Begin()
    {
        _picture.Texture = _map!.Texture;
        Visible = true;
        (_shownTime, _flightTime, _windowTime, _windowFrames, _slow, _flight, _cut) = (0.0, 0.0, 0.0, 0, 0, 0, true);
    }

    /// <summary>One flight after the other, for as long as the menu is up. The picture dips to dark between two.</summary>
    private void Fly(double delta)
    {
        _shownTime += delta;
        _flightTime += delta;
        Modulate = Modulate with { A = Mathf.MoveToward(Modulate.A, 1f, (float)(delta / FadeIn)) };
        MenuFlight[] flights = MenuFlights.ByMap[_map!.Id];
        MenuFlight flight = flights[_flight];
        if (_flightTime >= flight.Seconds)
        {
            _flight = (_flight + 1) % flights.Length;
            flight = flights[_flight];
            _flightTime = 0.0;
            _cut = true;
        }

        Vector2 window = GetViewportRect().Size * GetWindow().ContentScaleFactor;
        float scale = Scales[_scale] * Math.Min(1f, MathF.Sqrt(MostPixels / Math.Max(1f, window.X * window.Y)));
        _map.Resize(new Vector2I(Math.Max(16, (int)(window.X * scale)), Math.Max(16, (int)(window.Y * scale))));
        _map.Place(flight, (float)(_flightTime / flight.Seconds), delta, _cut);
        _cut = false;
        float shown = (float)Math.Min(_flightTime / FadeIn, (flight.Seconds - _flightTime) / FadeOut);
        _picture.Modulate = Colors.White with { A = Mathf.Clamp(shown, 0f, 1f) };
    }

    /// <summary>Makes the picture smaller, and at last ends the flythroughs for this run, when the menu runs clearly slower with it.</summary>
    private void Watch(double delta)
    {
        // The first picture at full size is not the running cost.
        if (_shownTime < 0.5) return;
        _windowTime += delta;
        _windowFrames++;
        if (_windowTime < WindowSeconds) return;
        double frame = _windowTime / _windowFrames, rest = _restFrames > 0 ? _restTime / _restFrames : frame;
        (_windowTime, _windowFrames) = (0.0, 0);
        _slow = frame > SlowFrame && frame > rest * SlowFactor ? _slow + 1 : 0;
        if (_slow < SlowWindows) return;
        _slow = 0;
        _tooSlow = _scale + 1 >= Scales.Length;
        if (!_tooSlow) _scale++;
        GD.Print($"SVM_MENU flythroughs {(_tooSlow ? "stopped" : $"drawn at {Scales[_scale]:P0}")}: {frame * 1000.0:F1} ms a frame, {rest * 1000.0:F1} ms without them");
    }

    private void Rest(double delta)
    {
        if (Visible) Modulate = Modulate with { A = Mathf.MoveToward(Modulate.A, 0f, (float)(delta / FadeOut)) };
        if (!Visible || Modulate.A <= 0f) Unload();
    }

    private void Unload()
    {
        _picture.Texture = null;
        _map?.Dispose();
        _map = null;
        Visible = false;
        Modulate = Colors.Transparent;
        (_waited, _restTime, _restFrames) = (0.0, 0.0, 0);
    }
}
