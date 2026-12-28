using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// Slow camera flights through the original maps behind the main menu (docs/MENUS.md "Map flythroughs"). They are short
/// clips the game rendered itself, because loading a map stops every frame until it is done. Nothing is opened until the
/// menu has been on screen for a moment, and a PC that drops frames while a clip plays goes back to the still picture.
/// </summary>
public partial class MenuFlythrough : Control
{
    private const double StartDelay = 1.5, FadeIn = 1.2, FadeOut = 0.9, WindowSeconds = 2.0;

    /// <summary>A window is slow when its frames took this much longer than before the clip, and longer than 1/50 s.</summary>
    private const double SlowFactor = 1.2, SlowFrame = 1.0 / 50.0;

    /// <summary>Slow windows in a row that end the flythroughs for this run.</summary>
    private const int SlowWindows = 2;

    private static string[]? _clips;
    private static int _next;
    private static bool _tooSlow;

    private readonly ColorRect _dark;
    private readonly VideoStreamPlayer _player;
    private double _waited, _clipTime, _windowTime, _restTime;
    private int _windowFrames, _restFrames, _slow, _failed;
    private bool _playing;

    private MenuFlythrough()
    {
        Name = "Flythrough";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Modulate = Colors.Transparent;
        Visible = false;
        _dark = new ColorRect { Name = "Dark", Color = UiLight.Base, MouseFilter = MouseFilterEnum.Ignore };
        _dark.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_dark);
        _player = new VideoStreamPlayer { Name = "Clip", Expand = true, MouseFilter = MouseFilterEnum.Ignore, VolumeDb = -80f };
        _player.Finished += Next;
        AddChild(_player);
        Resized += Cover;
    }

    /// <summary>The one smoke run that tests the clips, in a window nobody looks at.</summary>
    internal static bool InSmoke { get; set; }

    /// <summary>This build has clips and this run may show them (never a smoke run, whose pictures must not change).</summary>
    public static bool Available => (!SettingsStore.Isolated || InSmoke) && DisplayServer.GetName() != "headless" && Clips.Length > 0;

    /// <summary>The player wants them: on in Options, without the accessibility setting for less movement.</summary>
    private static bool On => SettingsStore.Current.MenuFlythroughs && !SettingsStore.Current.Accessibility.ReduceMotion && !_tooSlow;

    /// <summary>The menu shows its own switch. Reduced motion decides alone, so then there is nothing to switch.</summary>
    public static bool HasSwitch => Available && !SettingsStore.Current.Accessibility.ReduceMotion;

    /// <summary>The words of the menu's own switch.</summary>
    public static string SwitchText => On ? "Flythroughs on" : "Flythroughs off";

    /// <summary>A clip is on screen (diagnostics).</summary>
    public bool Playing => _playing;

    public static MenuFlythrough? Create() => Available ? new MenuFlythrough() : null;

    /// <summary>Turns the flythroughs on or off and saves that. Turning them on also tries again on a PC that was too slow.</summary>
    public static void Switch()
    {
        bool on = !SettingsStore.Current.MenuFlythroughs || _tooSlow;
        _tooSlow = false;
        SettingsStore.Current.MenuFlythroughs = on;
        SettingsStore.Persist();
    }

    /// <summary>
    /// The clips in a random order: beside the exe in a release (files of their own, so an update of the game does not
    /// download them again), in the project otherwise.
    /// </summary>
    private static string[] Clips => _clips ??= FindClips();

    private static string[] FindClips()
    {
        string beside = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "flythroughs");
        string folder = Directory.Exists(beside) ? beside : ProjectSettings.GlobalizePath("res://branding/flythroughs");
        try
        {
            string[] found = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.ogv") : [];
            Random.Shared.Shuffle(found);
            return found;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public override void _Process(double delta)
    {
        if (!On)
        {
            Rest(delta);
            return;
        }

        // Nobody watches a menu behind another window, so it costs nothing there.
        bool watched = InSmoke || GetWindow().HasFocus();
        if (_playing) _player.Paused = !watched;
        if (!watched) return;

        if (!_playing)
        {
            // A long frame is the page still starting: it counts neither as waiting nor as the menu's normal speed.
            bool starting = delta > 0.1;
            _waited += starting ? 0.0 : delta;
            // The first half is the page's own start. The second half shows how fast the menu runs without a clip.
            if (_waited > StartDelay * 0.5 && !starting) (_restTime, _restFrames) = (_restTime + delta, _restFrames + 1);
            if (_waited >= StartDelay) Next();
            return;
        }

        _clipTime += delta;
        Visible = true;
        Modulate = Modulate with { A = Mathf.MoveToward(Modulate.A, 1f, (float)(delta / FadeIn)) };
        double left = _player.GetStreamLength() - _player.StreamPosition;
        float shown = (float)Math.Min(_clipTime / FadeIn, left > 0.0 ? left / FadeOut : 1.0);
        _player.Modulate = Colors.White with { A = Mathf.Clamp(shown, 0f, 1f) };
        Watch(delta);
    }

    /// <summary>Ends the flythroughs for this run when the menu runs clearly slower with a clip than without.</summary>
    private void Watch(double delta)
    {
        // Opening a clip is not its running cost.
        if (_clipTime < 0.5) return;
        _windowTime += delta;
        _windowFrames++;
        if (_windowTime < WindowSeconds) return;
        double frame = _windowTime / _windowFrames, rest = _restFrames > 0 ? _restTime / _restFrames : frame;
        (_windowTime, _windowFrames) = (0.0, 0);
        _slow = frame > SlowFrame && frame > rest * SlowFactor ? _slow + 1 : 0;
        if (_slow < SlowWindows) return;
        _tooSlow = true;
        GD.Print($"SVM_MENU flythroughs stopped: {frame * 1000.0:F1} ms a frame, {rest * 1000.0:F1} ms without them");
    }

    private void Rest(double delta)
    {
        if (!Visible)
        {
            if (_playing) StopClip();
            return;
        }

        Modulate = Modulate with { A = Mathf.MoveToward(Modulate.A, 0f, (float)(delta / FadeOut)) };
        if (Modulate.A <= 0f) StopClip();
    }

    private void StopClip()
    {
        _player.Stop();
        _player.Stream = null;
        Visible = _playing = false;
        (_waited, _restTime, _restFrames, _slow) = (0.0, 0.0, 0, 0);
    }

    private void Next()
    {
        string clip = Clips[_next++ % Clips.Length];
        _player.Stream = new VideoStreamTheora { File = clip };
        _player.Modulate = Colors.Transparent;
        _player.Play();
        (_clipTime, _windowTime, _windowFrames) = (0.0, 0.0, 0);
        _playing = _player.IsPlaying();
        if (_playing)
        {
            _failed = 0;
            Cover();
        }
        else if (++_failed >= Clips.Length)
        {
            // No clip can be read: keep the still picture.
            _tooSlow = true;
        }
    }

    /// <summary>The clips are 16:9 and cover the page whatever its shape.</summary>
    private void Cover()
    {
        const float aspect = 16f / 9f;
        float width = Math.Max(Size.X, Size.Y * aspect);
        _player.Size = new Vector2(width, width / aspect);
        _player.Position = (Size - _player.Size) * 0.5f;
    }
}
