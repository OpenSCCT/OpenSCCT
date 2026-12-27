using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Server;

namespace OpenScctGame.UI;

/// <summary>
/// The Random map window in the "In the light" look (docs/MENUS.md): the playlists at the left and the reel beside them. The
/// draw is the other look's: the session's own map only comes up when there is no other.
/// </summary>
public partial class RandomMapDialog
{
    private const double SpinSeconds = 4.1;

    private readonly List<LightOptionRow> _lightRows = [];
    private LightWindow? _window;
    private LightMapReel? _lightReel;
    private Label? _drawnTitle, _drawnNote;
    private int _group;

    private void OpenLight()
    {
        _window = new LightWindow("Random map", new Vector2(1320f, 600f));
        AddChild(_window);
        var columns = new HBoxContainer { Name = "Columns", SizeFlagsVertical = SizeFlags.ExpandFill };
        _window.Body.AddChild(columns);
        var list = new VBoxContainer { Name = "List", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var scroll = new LightScroll("ListScroll", list);
        columns.AddChild(scroll);
        for (int i = 0; i < _playlists.Length; i++)
        {
            int at = i;
            (MapPlaylist playlist, (string Id, string Title)[] maps) = _playlists[i];
            var row = new LightOptionRow("Playlist" + i, () => PickPlaylist(at));
            row.Set(MapPickerView.PlaylistTitle(playlist), maps.Length.ToString(CultureInfo.InvariantCulture), quiet: maps.Length == 0);
            if (playlist.Description.Length > 0) row.TooltipText += "\n" + playlist.Description;
            row.Disabled = maps.Length == 0;
            row.FocusMode = row.Disabled ? FocusModeEnum.None : FocusModeEnum.All;
            _lightRows.Add(row);
            list.AddChild(row);
            if (maps.Length > 0 && string.Equals(playlist.Name, _preferredPlaylist, StringComparison.OrdinalIgnoreCase)) _group = i;
        }

        var right = new VBoxContainer { Name = "Draw", SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        right.AddThemeConstantOverride("separation", 4);
        columns.AddChild(right);
        _lightReel = new LightMapReel(id => MapImages.Wide(_catalog, id));
        _lightReel.Passed += () => _tick?.Play();
        right.AddChild(_lightReel);
        _drawnTitle = UiLight.Trimmed(UiLight.Label("RandomMapResult", string.Empty, 30, UiLight.Text, UiLight.Bold));
        _drawnNote = UiLight.Trimmed(UiLight.Label("RandomMapNote", string.Empty, 18, UiLight.Note));
        right.AddChild(_drawnTitle);
        right.AddChild(_drawnNote);

        LightButton close = _window.FootButton("CloseRandomMap", "Close", Close);
        _close = close;
        _roll = _window.FootButton("SpinMap", "Spin", SpinLight);
        LightButton use = _window.FootButton("UseRandomMap", "Use map", Accept, main: true);
        use.Target(string.Empty);
        _use = use;
        AddSounds();
        _window.Groups = () => _rolling ? [] : [(_lightRows[_group], [scroll])];
        _window.Home = () => _close;
        _window.Fitted = size =>
        {
            bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
            columns.AddThemeConstantOverride("separation", compact ? 12 : 24);
            scroll.CustomMinimumSize = new Vector2(compact ? 210f : medium ? 280f : 320f, 0f);
            list.AddThemeConstantOverride("separation", compact ? 3 : 5);
            foreach (LightOptionRow row in _lightRows) row.Fit(compact);
            _drawnTitle.AddThemeFontSizeOverride("font_size", compact ? 21 : medium ? 26 : 32);
            _drawnNote.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
            _lightReel.Fit(compact ? 220f : medium ? 330f : 400f);
        };
        PreviewLight();
        _window.Refit();
        (_roll.Disabled ? _close : _roll).GrabFocus();
    }

    private void PickPlaylist(int at)
    {
        if (_rolling) return;
        // A second press goes on to the draw.
        if (at == _group && _winner is null) _roll.GrabFocus();
        _group = at;
        PreviewLight();
    }

    private void PreviewLight()
    {
        _animation?.Kill();
        _winner = null;
        for (int i = 0; i < _lightRows.Count; i++) _lightRows[i].Mark(i == _group ? LightEdge.Left : LightEdge.None);
        (string Id, string Title)[] maps = _playlists[_group].Maps;
        Say(maps.Length == 0 ? "No maps here" : "Ready to spin", maps.Length switch
        {
            0 => "This playlist has no maps available to the lobby.",
            1 => "This playlist has one map.",
            _ when maps.Any(IsCurrent) => string.Create(CultureInfo.InvariantCulture, $"One of {maps.Length - 1} maps comes up. The session's own map does not."),
            _ => string.Create(CultureInfo.InvariantCulture, $"One of {maps.Length} maps comes up."),
        });
        _use.Disabled = true;
        _roll.Disabled = maps.Length == 0;
        _roll.Text = "Spin";
        _lightReel!.Fill(Order(maps, (StartIndex * 2) + 1, -1), -1);
        _lightReel.At = StartIndex;
    }

    private bool IsCurrent((string Id, string Title) map) => string.Equals(map.Id, _currentMap, StringComparison.OrdinalIgnoreCase);

    private void Say(string title, string note)
    {
        _drawnTitle!.Text = _drawnTitle.TooltipText = title;
        _drawnNote!.Text = note;
    }

    /// <summary>The maps on the reel in order, never the same one twice in a row. The winner stands at <see cref="WinnerIndex"/>.</summary>
    private static (string Id, string Title)[] Order((string Id, string Title)[] maps, int count, int winner)
    {
        if (maps.Length == 0) return [];
        var order = new (string, string)[count];
        int next = Random.Shared.Next(maps.Length);
        for (int i = 0; i < count; i++)
        {
            if (winner >= 0 && i == WinnerIndex) next = winner;
            else if (winner >= 0 && i == WinnerIndex - 1 && next == winner) next = Other(next);
            order[i] = maps[next];
            next = Other(next);
        }

        return order;

        int Other(int at) => maps.Length > 1 ? (at + Random.Shared.Next(1, maps.Length)) % maps.Length : at;
    }

    private void SpinLight()
    {
        (string Id, string Title)[] maps = _playlists[_group].Maps;
        if (_rolling || maps.Length == 0) return;
        if (maps.Length > 1) maps = [.. maps.Where(m => !IsCurrent(m))];
        int winner = Random.Shared.Next(maps.Length);
        _animation?.Kill();
        _winner = null;
        _lightReel!.Fill(Order(maps, WinnerIndex + 5, winner), WinnerIndex);
        _lightReel.At = StartIndex;
        _rolling = true;
        _close.GrabFocus();
        _roll.Disabled = _use.Disabled = true;
        foreach (LightOptionRow row in _lightRows) row.FocusMode = FocusModeEnum.None;
        Say("Drawing a map", "Close stops the draw. The session keeps its map.");
        _animation = CreateTween();
        _animation.TweenMethod(Callable.From<float>(at => _lightReel.At = at), (float)StartIndex, (float)WinnerIndex, SpinSeconds)
            .SetTrans(Tween.TransitionType.Quart).SetEase(Tween.EaseType.Out);
        _animation.TweenCallback(Callable.From(() => RevealLight(maps[winner])));
    }

    /// <summary>Goes to the end of the draw at once (tests).</summary>
    internal void FinishSpin() => _animation?.CustomStep(SpinSeconds + 1);

    private void RevealLight((string Id, string Title) map)
    {
        _rolling = false;
        _winner = map.Id;
        foreach (LightOptionRow row in _lightRows) row.FocusMode = row.Disabled ? FocusModeEnum.None : FocusModeEnum.All;
        _roll.Disabled = _use.Disabled = false;
        _roll.Text = "Spin again";
        Say(MenuSessions.Spoken(map.Title), "Use it for the session or spin again.");
        _lightReel!.Reveal();
        _tick?.Stop();
        _lock?.Play();
        // A press meant for something else must not take the map.
        ((LightButton)_use).Target(map.Id);
        _use.GrabFocus();
    }
}

/// <summary>A strip of maps that runs past the middle. The one that was drawn stays bright with the paper line under it.</summary>
public partial class LightMapReel : Control
{
    private const float Gap = 12f, TitleHeight = 46f;

    private readonly Func<string, Texture2D?> _picture;
    private readonly Control _track = new() { Name = "ReelTrack", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Control _over = new() { Name = "ReelOver", MouseFilter = MouseFilterEnum.Ignore };
    private readonly List<PanelContainer> _cards = [];
    private float _at, _width = 260f;
    private int _winner = -1;

    public LightMapReel() : this(static _ => null) { }

    public LightMapReel(Func<string, Texture2D?> picture)
    {
        _picture = picture;
        Name = "MapReel";
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;
        AddChild(_track);
        _over.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _over.Draw += DrawOver;
        AddChild(_over);
        Resized += Place;
    }

    /// <summary>Another card came to the middle.</summary>
    public event Action? Passed;

    /// <summary>The card in the middle, with the part of the way to the next.</summary>
    public float At
    {
        get => _at;
        set
        {
            bool passed = Mathf.RoundToInt(value) != Mathf.RoundToInt(_at);
            _at = value;
            Place();
            if (passed) Passed?.Invoke();
        }
    }

    public void Fill(IReadOnlyList<(string Id, string Title)> maps, int winner)
    {
        ArgumentNullException.ThrowIfNull(maps);
        _winner = winner;
        foreach (PanelContainer old in _cards)
        {
            _track.RemoveChild(old);
            old.QueueFree();
        }

        _cards.Clear();
        foreach ((string id, string title) in maps)
        {
            var card = new PanelContainer { Name = "ReelCard" + _cards.Count, MouseFilter = MouseFilterEnum.Ignore };
            card.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Base, 4f, 4f));
            var column = new VBoxContainer { Name = "Column", MouseFilter = MouseFilterEnum.Ignore };
            column.AddThemeConstantOverride("separation", 0);
            card.AddChild(column);
            column.AddChild(new TextureRect
            {
                Name = "Picture", Texture = _picture(id), SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            });
            Label name = UiLight.Trimmed(UiLight.Label("MapTitle", MenuSessions.Spoken(title), 18, UiLight.Text, UiLight.Semi));
            name.VerticalAlignment = VerticalAlignment.Center;
            name.CustomMinimumSize = new Vector2(0f, TitleHeight - 8f);
            name.AddThemeStyleboxOverride("normal", new StyleBoxEmpty { ContentMarginLeft = 8f, ContentMarginRight = 8f });
            column.AddChild(name);
            _cards.Add(card);
            _track.AddChild(card);
        }

        Fit(_width);
        _over.QueueRedraw();
    }

    public void Fit(float width)
    {
        _width = width;
        float tall = MathF.Floor(width * 0.56f) + TitleHeight;
        for (int i = 0; i < _cards.Count; i++)
        {
            _cards[i].Position = new Vector2(i * (width + Gap), 0f);
            _cards[i].Size = new Vector2(width, tall);
            _cards[i].FindChild("MapTitle", true, false).Call(Control.MethodName.AddThemeFontSizeOverride, "font_size", width < 220f ? 15 : 18);
        }

        CustomMinimumSize = new Vector2(0f, tall + 24f);
        Place();
    }

    /// <summary>Holds the drawn map up against the others.</summary>
    public void Reveal()
    {
        for (int i = 0; i < _cards.Count; i++)
        {
            if (i != _winner)
            {
                _cards[i].Modulate = Colors.White with { A = 0.35f };
                continue;
            }

            StyleBoxFlat box = UiLight.Fill(UiLight.Line, 4f, 4f);
            box.BorderColor = UiLight.Paper;
            box.BorderWidthBottom = 4;
            _cards[i].AddThemeStyleboxOverride("panel", box);
            _cards[i].Name = "WinningMapCard";
        }
    }

    private void Place()
    {
        float tall = MathF.Floor(_width * 0.56f) + TitleHeight;
        _track.Position = new Vector2(((Size.X - _width) * 0.5f) - (_at * (_width + Gap)), MathF.Floor((Size.Y - tall) * 0.5f));
        _over.QueueRedraw();
    }

    private void DrawOver()
    {
        float width = Size.X, height = Size.Y, shade = width * 0.16f, middle = MathF.Round(width * 0.5f), tall = MathF.Floor(_width * 0.56f) + TitleHeight;
        Color edge = UiLight.Slate, clear = UiLight.Slate with { A = 0f };
        _over.DrawPolygon([new(0, 0), new(shade, 0), new(shade, height), new(0, height)], [edge, clear, clear, edge]);
        _over.DrawPolygon([new(width - shade, 0), new(width, 0), new(width, height), new(width - shade, height)], [clear, edge, edge, clear]);
        // Two marks show where the draw stops.
        float top = MathF.Floor((height - tall) * 0.5f);
        _over.DrawRect(new Rect2(middle - 2f, top - 10f, 4f, 8f), UiLight.Note);
        _over.DrawRect(new Rect2(middle - 2f, top + tall + 2f, 4f, 8f), UiLight.Note);
    }
}
