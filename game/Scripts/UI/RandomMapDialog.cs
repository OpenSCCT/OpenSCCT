using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Server;
using OpenScctGame.Audio;

namespace OpenScctGame.UI;

/// <summary>A host-only map draw. The reel reveals the result, and Use map commits it through the lobby.</summary>
public partial class RandomMapDialog : Control
{
    private const int StartIndex = 4, WinnerIndex = 30;
    private const double SpinSeconds = 4.1;

    private readonly MapCatalog? _catalog;
    private readonly (MapPlaylist Playlist, (string Id, string Title)[] Maps)[] _playlists;
    private readonly string _currentMap;
    private readonly string? _preferredPlaylist;
    private readonly Control _returnFocus;
    private readonly Action<string> _useMap;
    private readonly Dictionary<Control, FocusModeEnum> _backgroundFocus = new();
    private Button _roll = null!, _use = null!, _close = null!;
    private AudioStreamPlayer? _tick, _lock;
    private Tween? _animation;
    private string? _winner;
    private bool _rolling;

    public RandomMapDialog(MapCatalog? catalog, IReadOnlyList<(string Id, string Title)> maps, string currentMap,
        string? preferredPlaylist, Control returnFocus, Action<string> useMap)
    {
        Name = "RandomMapDialog";
        _catalog = catalog;
        _currentMap = currentMap;
        _preferredPlaylist = preferredPlaylist;
        _returnFocus = returnFocus;
        _useMap = useMap;

        var available = maps.DistinctBy(map => map.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        var all = new MapPlaylist(MapCatalog.AllMapsPlaylist, "Every map available to this lobby.", default, [], []);
        var filters = catalog?.GetMapFilters() ?? [];
        var playlists = catalog?.GetPlaylists() ?? [];
        _playlists = filters.Prepend(all).Concat(playlists).DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => (p, p.Name == MapCatalog.AllMapsPlaylist ? available :
                available.Where(map => p.Maps.Contains(map.Id, StringComparer.OrdinalIgnoreCase)).ToArray()))
            .ToArray();
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Theme = UiStyle.MenuTheme;
        OpenLight();
    }

    /// <summary>Runs the reel from its first card to the drawn one. Both looks start it here and nowhere else.</summary>
    /// <param name="advance">Brings a card to the middle.</param>
    private void StartReel(Action<float> advance, Action reveal)
    {
        if (Options.AccessibilityView.Current.ReduceMotion)
        {
            advance(WinnerIndex);
            reveal();
            return;
        }

        advance(StartIndex);
        _animation = CreateTween();
        _animation.TweenMethod(Callable.From(advance), (float)StartIndex, (float)WinnerIndex, SpinSeconds)
            .SetTrans(Tween.TransitionType.Quart).SetEase(Tween.EaseType.Out);
        _animation.TweenCallback(Callable.From(reveal));
    }

    private void AddSounds()
    {
        if (DisplayServer.GetName() == "headless" || System.Environment.GetEnvironmentVariable("SVM_AUDIO_MUTE") is "1" or "true") return;
        _tick = AddSound(MenuFeedback.Tone(0.035, 1200, 760), -23);
        _lock = AddSound(MenuFeedback.Tone(0.29, 420, 680), -17);
    }

    private AudioStreamPlayer AddSound(AudioStream stream, float volume)
    {
        var sound = new AudioStreamPlayer { Bus = ReverbBuses.MenuSoundBus, Stream = stream, VolumeDb = volume };
        AddChild(sound);
        return sound;
    }

    private void Accept()
    {
        if (_winner is not { } map || IsQueuedForDeletion()) return;
        Close();
        _useMap(map);
    }

    public void Close()
    {
        _animation?.Kill();
        QueueFree();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            GetViewport().SetInputAsHandled();
            Close();
        }
    }

    public override void _ExitTree()
    {
        foreach (var entry in _backgroundFocus)
            if (IsInstanceValid(entry.Key)) entry.Key.FocusMode = entry.Value;
        if (IsInstanceValid(_returnFocus) && _returnFocus.IsVisibleInTree()) _returnFocus.GrabFocus();
    }
}
