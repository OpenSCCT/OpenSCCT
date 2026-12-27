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
    private const float CardWidth = 210, CardHeight = 148, Step = 222;
    private const int StartIndex = 4, WinnerIndex = 30;
    private const double SpinSeconds = 4.1;
    private static readonly Color ReelBackground = new("0b1210");
    private static readonly Color Gold = new("ffd879");
    private static readonly Color[] CardAccents = [new("6e9b70"), new("68a6ae"), new("9c9261"), new("8a807c")];

    private readonly MapCatalog? _catalog;
    private readonly (MapPlaylist Playlist, (string Id, string Title)[] Maps)[] _playlists;
    private readonly string _currentMap;
    private readonly string? _preferredPlaylist;
    private readonly Control _returnFocus;
    private readonly Action<string> _useMap;
    private readonly Dictionary<Control, FocusModeEnum> _backgroundFocus = new();
    private OptionButton _playlist = null!;
    private Control _reel = null!, _track = null!, _reticle = null!;
    private Label _status = null!, _result = null!;
    private Button _roll = null!, _use = null!, _close = null!;
    private AudioStreamPlayer? _tick, _lock;
    private Tween? _animation;
    private string? _winner;
    private float _offset;
    private int _lastTick;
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

    private (string Id, string Title)[] SelectedMaps => _playlists[_playlist.Selected].Maps;

    private Panel? BuildTrack((string Id, string Title)[] maps, int count, int winnerMapIndex = -1)
    {
        foreach (Node oldCard in _track.GetChildren())
        {
            _track.RemoveChild(oldCard);
            oldCard.QueueFree();
        }
        if (maps.Length == 0) return null;

        Panel? winnerCard = null;
        int next = Random.Shared.Next(maps.Length);
        for (int i = 0; i < count; i++)
        {
            if (i == WinnerIndex - 1 && next == winnerMapIndex && maps.Length > 1)
                next = (next + Random.Shared.Next(1, maps.Length)) % maps.Length;
            if (i == WinnerIndex && winnerMapIndex >= 0) next = winnerMapIndex;
            var map = maps[next];
            var card = new Panel
            {
                Name = $"ReelCard{i}", Size = new Vector2(CardWidth, CardHeight), Position = new Vector2(i * Step, 0),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            card.AddThemeStyleboxOverride("panel", CardStyle(CardAccents[i % CardAccents.Length]));
            _track.AddChild(card);
            var picture = new TextureRect
            {
                Texture = MapImages.Wide(_catalog, map.Id), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore,
            };
            card.AddChild(picture);
            picture.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, 4);
            var caption = new ColorRect
            {
                Color = new Color(0.035f, 0.055f, 0.045f, 0.94f), MouseFilter = MouseFilterEnum.Ignore,
                AnchorTop = 1, AnchorRight = 1, AnchorBottom = 1, OffsetTop = -50, OffsetLeft = 4, OffsetRight = -4, OffsetBottom = -4,
            };
            card.AddChild(caption);
            var label = new Label
            {
                Name = "MapTitle", Text = map.Title, VerticalAlignment = VerticalAlignment.Center,
                AutowrapMode = TextServer.AutowrapMode.WordSmart, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                MaxLinesVisible = 2, MouseFilter = MouseFilterEnum.Ignore,
            };
            label.AddThemeFontSizeOverride("font_size", 15);
            caption.AddChild(label);
            label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, 6);
            if (i == WinnerIndex) winnerCard = card;
            if (maps.Length > 1) next = (next + Random.Shared.Next(1, maps.Length)) % maps.Length;
        }
        return winnerCard;
    }

    private static StyleBoxFlat CardStyle(Color accent) => new()
    {
        BgColor = ReelBackground.Lightened(0.08f), BorderColor = accent,
        BorderWidthTop = 4, BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthBottom = 2,
    };

    private void PositionTrack() => _track.Position = new Vector2(
        (_reel.Size.X - CardWidth) * 0.5f - _offset, (_reel.Size.Y - CardHeight) * 0.5f);

    private void Roll()
    {
        if (_rolling || SelectedMaps.Length == 0) return;
        var maps = SelectedMaps;
        if (maps.Length > 1)
            maps = maps.Where(map => !string.Equals(map.Id, _currentMap, StringComparison.OrdinalIgnoreCase)).ToArray();
        int winnerMapIndex = Random.Shared.Next(maps.Length);
        _animation?.Kill();
        _winner = null;
        Panel winnerCard = BuildTrack(maps, WinnerIndex + 5, winnerMapIndex)!;
        _rolling = true;
        _close.GrabFocus();
        _playlist.Disabled = _roll.Disabled = _use.Disabled = true;
        _status.Text = "REEL IN MOTION";
        _result.Text = "Drawing a map…";
        _result.Modulate = UiStyle.MenuText;
        _reticle.QueueRedraw();
        _lastTick = StartIndex;
        StartReel(at => AdvanceReel(at * Step), () => Reveal(maps[winnerMapIndex], winnerCard));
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

    private void AdvanceReel(float offset)
    {
        _offset = offset;
        PositionTrack();
        int tick = Mathf.RoundToInt(offset / Step);
        if (tick != _lastTick) _tick?.Play();
        _lastTick = tick;
    }

    private void Reveal((string Id, string Title) winner, Panel card)
    {
        _rolling = false;
        _winner = winner.Id;
        _playlist.Disabled = _roll.Disabled = _use.Disabled = false;
        _roll.Text = "Spin again";
        _status.Text = "MAP LOCKED";
        _result.Text = winner.Title;
        _result.Modulate = Gold;
        card.Name = "WinningMapCard";
        _reticle.QueueRedraw();
        _tick?.Stop();
        _lock?.Play();
        _use.GrabFocus();

        var style = CardStyle(Gold);
        style.ShadowColor = Gold with { A = 0.7f };
        style.ShadowSize = 14;
        card.AddThemeStyleboxOverride("panel", style);
        card.PivotOffset = card.Size * 0.5f;
        card.Scale = Vector2.One * 1.05f;
        foreach (Panel other in _track.GetChildren().OfType<Panel>())
            if (other != card) other.Modulate = Colors.White with { A = 0.43f };
        _animation = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        _animation.TweenProperty(card, "scale", Vector2.One, 0.5);
        _animation.Parallel().TweenProperty(style, "shadow_color", Gold with { A = 0.26f }, 0.5);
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
