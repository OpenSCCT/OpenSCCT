using System;
using System.Collections.Generic;
using Godot;
using OpenScctGame.UI;

namespace OpenScctGame.Audio;

/// <summary>
/// The front end's sounds: the menu music and the lobby's join sound (docs/AUDIO.md "Front end").
/// <list type="bullet">
/// <item>Music: the original plays a menu level's LevelInfo Song when the level loads, and its menus live on two
/// levels: <c>Entry</c> (the main menu and the pages under it, Song Menu_music1) and <c>Lobby</c> (the lobby room,
/// Song Menu_music2, Enhanced's longer lobby track, enh:audio.lobby_music). The rewrite's menus are Godot pages, so
/// this node plays the same Song for the page on screen: the Lobby's in the lobby, the Entry's on the other menu
/// pages, none on the loading pages, the results and in a round (the round's map plays its own). A change of track
/// fades the old one out over the music's 2 s minimum, as PlayMusic does; the menu music bus carries its volume.</item>
/// <item>Join: Reloaded's lobby plays a notification sound when a player joins (rl:qol.lobby, rl:audio.join). Which
/// sound it plays is not decoded; ours is the menus' message beep (Interface.Menu.bip_message), on the menu sounds bus.</item>
/// </list>
/// A player's own file (<see cref="OwnMenuMusic"/>, the menu_music_file setting) takes the place of both songs. It plays on
/// from page to page. While it loads the menus stay quiet for up to <see cref="OwnMusicPatience"/> seconds. A file that
/// cannot play leaves the songs as they are.
/// The songs come from the converted Entry and Lobby maps (their audio tables and streams, the maps step); without
/// them the menus are silent.
/// </summary>
public partial class FrontEndAudio : Node
{
    public const string NodeName = "FrontEndAudio";

    /// <summary>The menu level of the main menu pages.</summary>
    public const string EntryMap = "Entry";

    /// <summary>The menu level of the lobby.</summary>
    public const string LobbyMap = "Lobby";

    /// <summary>The join notification (our choice: Reloaded's sound is not decoded).</summary>
    public const string JoinSound = "Interface.Menu.bip_message";

    private readonly Dictionary<string, AudioLibrary?> _libraries = new(StringComparer.OrdinalIgnoreCase);
    private AudioStreamPlayer? _music;
    private AudioStreamPlayer? _fading;
    private AudioStreamPlayer? _ui;
    private string? _track;
    private string? _source;
    private bool _quiet;
    private string _ownPath = "";
    private AudioStream? _own;
    private System.Threading.Tasks.Task<OwnMenuMusic.Loaded>? _ownLoad;
    private ulong _ownLoadStarted;
    private static FrontEndAudio? _pending;

    /// <summary>How long the menus wait for the player's own file before the game's music starts (seconds).</summary>
    public const float OwnMusicPatience = 3f;

    /// <summary>The menu level whose music is playing (its Song or the player's own file), or null.</summary>
    public string? Track => _track;

    /// <summary>Whether the player's own file plays now.</summary>
    public bool PlaysOwnFile => _own is not null && _music is { Playing: true } music && music.Stream == _own;

    /// <summary>Plays nothing. A check that muted the Master bus itself turns it off.</summary>
    internal bool Quiet { get => _quiet; set => _quiet = value; }

    /// <summary>The node under the tree's root (made on first use).</summary>
    public static FrontEndAudio Get(SceneTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (tree.Root.GetNodeOrNull<FrontEndAudio>(NodeName) is { } existing)
        {
            return existing;
        }

        // Added once the root is free to take children (a page's _EnterTree runs while the root is busy).
        if (_pending is null || !IsInstanceValid(_pending))
        {
            _pending = new FrontEndAudio { Name = NodeName };
            tree.Root.CallDeferred(Node.MethodName.AddChild, _pending);
        }

        return _pending;
    }

    public override void _Ready()
    {
        // Servers, headless runs and muted test runs play nothing.
        _quiet = DisplayServer.GetName() == "headless" || System.Environment.GetEnvironmentVariable("SVM_AUDIO_MUTE") is "1" or "true";
        _ = new ReverbBuses(null);
        OpenScctGame.Options.SettingsApplier.ApplyAudio(OpenScctGame.Options.SettingsStore.Current);
        _music = new AudioStreamPlayer { Name = "MusicA", Bus = ReverbBuses.MenuMusicBus };
        _fading = new AudioStreamPlayer { Name = "MusicB", Bus = ReverbBuses.MenuMusicBus };
        _ui = new AudioStreamPlayer { Name = "Ui", Bus = ReverbBuses.MenuSoundBus };
        AddChild(_music);
        AddChild(_fading);
        AddChild(_ui);
        OpenScctGame.Options.SettingsStore.Saved += OnSettingsSaved;
    }

    public override void _ExitTree() => OpenScctGame.Options.SettingsStore.Saved -= OnSettingsSaved;

    /// <summary>A save tries a file that did not play again.</summary>
    private void OnSettingsSaved(OpenScctGame.Options.GameSettings settings)
    {
        if (_own is null) ForgetOwn();
    }

    public override void _Process(double delta)
    {
        if (_fading is { Playing: true } fading)
        {
            float db = fading.VolumeDb - (float)delta * 80f / AudioK.MusicMinFadeOut;
            if (db <= -80f)
            {
                fading.Stop();
            }
            else
            {
                fading.VolumeDb = db;
            }
        }

        string? wanted = _quiet ? null : TrackFor(GetTree().CurrentScene);
        if (wanted is null)
        {
            if (_track is not null) Play(null, null);
            return;
        }

        AudioStream? own = OwnMusic(out bool wait);
        if (wait) return;
        string source = own is null ? wanted : "file:" + _ownPath;
        if (!string.Equals(source, _source, StringComparison.OrdinalIgnoreCase)) Play(wanted, own);
        _track = wanted;
    }

    /// <summary>
    /// The player's own music, or null for the game's. <paramref name="wait"/>: it is still loading and the menus keep what
    /// they play now for a moment longer.
    /// </summary>
    private AudioStream? OwnMusic(out bool wait)
    {
        wait = false;
        string path = OpenScctGame.Options.SettingsStore.Current.MenuMusicFile;
        if (path != _ownPath)
        {
            ForgetOwn();
            _ownPath = path;
            if (path.Length > 0)
            {
                _ownLoad = OwnMenuMusic.LoadAsync(path);
                _ownLoadStarted = Time.GetTicksMsec();
            }
        }

        if (_ownLoad is { } load)
        {
            if (!load.IsCompleted)
            {
                wait = Time.GetTicksMsec() - _ownLoadStarted < OwnMusicPatience * 1000f;
                return null;
            }

            _ownLoad = null;
            _own = load.Result.Stream;
            if (_own is null) GD.PushWarning("SVM_AUDIO own menu music: " + load.Result.Problem + " The game's music plays.");
        }

        return _own;
    }

    /// <summary>Lets go of the own file. The next menu frame loads it again when the setting names one.</summary>
    private void ForgetOwn()
    {
        _ownPath = "";
        _own = null;
        _ownLoad = null;
    }

    /// <summary>The menu level whose music goes with <paramref name="scene"/>, or null for silence.</summary>
    public static string? TrackFor(Node? scene) => scene switch
    {
        LobbyRoomScreen or LobbyScreen => LobbyMap,
        ConnectingScreen or LoadingScreen or ResultsScreen => null,
        Control => EntryMap,
        _ => null,
    };

    /// <summary>
    /// Stops the menu music at once. A map load blocks the frames the fade needs, so without this the menu track
    /// keeps playing through the load and over the map's own Song.
    /// </summary>
    public static void Silence(SceneTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (tree.Root.GetNodeOrNull<FrontEndAudio>(NodeName) is not { } audio) return;
        audio._music?.Stop();
        audio._fading?.Stop();
        if (audio._music is not null) audio._music.Stream = null;
        if (audio._fading is not null) audio._fading.Stream = null;
        audio._track = null;
        audio._source = null;
        audio.ForgetOwn();
    }

    /// <summary>Every other player sounding on the music bus (a second copy of the music shows up here in the log).</summary>
    private string OtherMusic()
    {
        var others = new List<string>();
        foreach (Node node in GetTree().Root.FindChildren("*", nameof(AudioStreamPlayer), true, false))
        {
            if (node is AudioStreamPlayer { Playing: true } player && player != _music &&
                (player.Bus == ReverbBuses.MenuMusicBus || player.Bus == ReverbBuses.MusicBus))
            {
                others.Add(player.GetPath() + (player == _fading ? " (fading out)" : string.Empty));
            }
        }

        return others.Count == 0 ? string.Empty : "; also on the music bus: " + string.Join(", ", others);
    }

    /// <summary>The lobby's join notification.</summary>
    public void PlayJoin()
    {
        if (_quiet || _ui is null || Library(EntryMap) is not { } library || library.Find(JoinSound) is not { } sound ||
            library.Stream(sound, loop: false) is not { } stream)
        {
            return;
        }

        _ui.Stream = stream;
        _ui.VolumeDb = Mathf.LinearToDb(Math.Clamp(sound.Volume, AudioK.MinVolume, 1f));
        _ui.Play();
    }

    private void Play(string? track, AudioStream? own)
    {
        _track = track;
        _source = track is null ? null : own is null ? track : "file:" + _ownPath;
        if (_music is null || _fading is null)
        {
            return;
        }

        // The old track fades out (PlayMusic's 2 s at least); the new one starts at once, as a map's Song does. The
        // players change places, so the old track plays on without a seek.
        if (_music.Playing)
        {
            _fading.Stop();
            (_music, _fading) = (_fading, _music);
        }

        if (own is not null)
        {
            _music.Stream = own;
            _music.VolumeDb = 0f;
            _music.Play();
            GD.Print($"SVM_AUDIO menu music: the player's own file, scene {GetTree().CurrentScene?.GetType().Name}{OtherMusic()}");
            return;
        }

        if (track is null || Library(track) is not { Map.LevelSong: { } song } library || library.Find(song) is not { } def ||
            library.Stream(def, loop: true) is not { } stream)
        {
            return;
        }

        // Music plays without the Sound's own gain, at the menu music volume (the bus).
        _music.Stream = stream;
        _music.VolumeDb = 0f;
        _music.Play();
        GD.Print($"SVM_AUDIO menu music: {track} ({song}), scene {GetTree().CurrentScene?.GetType().Name}{OtherMusic()}");
    }

    private AudioLibrary? Library(string map)
    {
        if (_libraries.TryGetValue(map, out AudioLibrary? cached))
        {
            return cached;
        }

        AudioLibrary? library = null;
        try
        {
            if (OpenScctGame.Render.MapBuilder.FindMapFolder(map) is { } folder)
            {
                string shared = AudioLibrary.SharedDirFor(folder);
                if (System.IO.File.Exists(System.IO.Path.Combine(shared, "audio.json")))
                {
                    library = AudioLibrary.Load(shared, folder);
                }
            }
        }
        catch (Exception e) when (e is System.IO.IOException or System.Text.Json.JsonException or InvalidOperationException or UnauthorizedAccessException)
        {
            GD.PushWarning($"SVM_AUDIO the {map} menu level's sounds did not load: {e.Message}");
        }

        _libraries[map] = library;
        return library;
    }
}
