using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Godot;
using OpenScctGame.Audio;
using OpenScctGame.Options;
using OpenScctGame.UI;

namespace OpenScctGame.Smoke;

/// <summary>
/// <c>--svm-smoke=own-menu-music</c>: the player's own menu music file plays and loops, a broken or missing one gives the
/// game's music and a reason in Options. <c>SVM_MENU_MUSIC_FILES</c> names more files that must load (split by |). The Master
/// bus is muted throughout.
/// </summary>
public sealed class OwnMenuMusicSmoke : SmokeTest
{
    public const string TestName = "own-menu-music";

    private readonly List<string> _problems = [];
    private readonly string _folder = Directory.CreateTempSubdirectory("svm-own-music").FullName;
    private FrontEndAudio? _audio;
    private OptionsMenu? _menu;
    private double _slowest;
    private long _last;
    private int _stage, _frames;
    private readonly Queue<string> _more = new((System.Environment.GetEnvironmentVariable("SVM_MENU_MUSIC_FILES") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries));

    public override string Name => TestName;

    private string Good => Path.Combine(_folder, "my song.wav");

    private string Broken => Path.Combine(_folder, "broken.ogg");

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SceneTree tree = context.Tree;
        long now = Stopwatch.GetTimestamp();
        if (_frames > 2) _slowest = Math.Max(_slowest, Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds);
        _last = now;
        _frames++;
        switch (_stage)
        {
            case 0:
                if (!SettingsStore.Isolated) return SmokeResult.Fail("this check needs isolated settings");
                AudioServer.SetBusMute(0, true);
                File.WriteAllBytes(Good, Wave(seconds: 2));
                File.WriteAllBytes(Broken, [.. "OggS"u8, .. new byte[4000]]);
                Files();
                SettingsStore.Reset(With(Good));
                FrontEnd.ShowMainMenu(tree);
                _audio = FrontEndAudio.Get(tree);
                return Go(1);
            case 1:
                _audio!.Quiet = false;
                if (!_audio.PlaysOwnFile && _frames < 300) return SmokeResult.Running;
                Expect(_audio.PlaysOwnFile, "the own file never played");
                Expect(_audio.Track == FrontEndAudio.EntryMap, "the track is " + _audio.Track);
                SettingsStore.Save(With(Broken));
                return Go(2);
            case 2:
                // The song needs the converted Entry map. Without it the menus are silent.
                if ((_audio!.PlaysOwnFile || OwnMenuMusic.ProblemOf(Broken) is null) && _frames < 300) return SmokeResult.Running;
                if (_frames < 20) return SmokeResult.Running;
                Expect(!_audio.PlaysOwnFile && OwnMenuMusic.ProblemOf(Broken) == MenuMusicFile.Damaged, "the broken file: " + OwnMenuMusic.ProblemOf(Broken));
                SettingsStore.Save(With(Path.Combine(_folder, "gone.mp3")));
                _menu = (OptionsMenu)FrontEnd.ShowOptions(tree);
                _menu.Tabs!.CurrentTab = _menu.Tabs.GetChildren().Select((t, i) => (t, i)).First(t => t.t.Name == "Audio").i;
                return Go(3);
            case 3:
                // A page that opens with a file nobody tried yet tries it.
                if (_frames < 30) return SmokeResult.Running;
                Expect(Summary().Contains(MenuMusicFile.NotFound, StringComparison.Ordinal), "a missing file is not named: '" + Summary() + "'");
                Search("menu music");
                return Go(4);
            case 4:
                if (_frames < 10) return SmokeResult.Running;
                MenuPage.Shot(tree.Root, "own-menu-music-missing");
                _menu!.ChooseMenuMusic(Good);
                return Go(5);
            case 5:
                if (_frames < 30) return SmokeResult.Running;
                Expect(Summary().Length == 0 && Row() is { Text: "my song.wav" }, "a good file shows '" + Row()?.Text + "', '" + Summary() + "'");
                Expect(_menu!.HasUnsavedChanges, "a chosen file is no change");
                MenuPage.Shot(tree.Root, "own-menu-music");
                _menu.Save();
                return Go(6);
            case 6:
                if (_frames < 60) return SmokeResult.Running;
                Expect(SettingsStore.Current.MenuMusicFile == Good && _audio!.PlaysOwnFile, "Apply did not start the own file");
                return Go(9);
            case 9:
                // A large file must not hold up a frame while it loads, starts and fades in.
                if (_frames == 1)
                {
                    _slowest = 0;
                    if (_more.TryDequeue(out string? next)) SettingsStore.Save(With(next));
                    else return Go(10);
                }

                if (_frames < 240 || (!_audio!.PlaysOwnFile && _frames < 3000)) return SmokeResult.Running;
                Expect(_audio!.PlaysOwnFile, Path.GetFileName(SettingsStore.Current.MenuMusicFile) + " did not play");
                GD.Print($"own-menu-music {Path.GetFileName(SettingsStore.Current.MenuMusicFile)} from the menu: slowest frame {_slowest:F1} ms");
                return Go(9);
            case 10:
                ((Button)_menu!.FindChild("menu_music_file_Clear", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
                _menu.Save();
                return Go(7);
            case 7:
                if (_frames < 20) return SmokeResult.Running;
                Expect(SettingsStore.Current.MenuMusicFile.Length == 0 && !_audio!.PlaysOwnFile, "Use game music did not bring the game's music back");
                ShowHudPage();
                return Go(8);
            case 8:
                if (_frames == 10) MenuPage.Shot(tree.Root, "hud-colour-row");
                if (_frames == 11)
                {
                    _menu!.Tabs!.CurrentTab = 0;
                    _menu.Tabs.GetCurrentTabControl().GetNode<TabContainer>("Sections").CurrentTab = 1;
                    Search("sticky");
                }

                if (_frames < 22) return SmokeResult.Running;
                MenuPage.Shot(tree.Root, "sticky-cam-row");
                _audio!.Quiet = true;
                Directory.Delete(_folder, true);
                return _problems.Count == 0 ? SmokeResult.Pass("own menu music") : SmokeResult.Fail(string.Join("; ", _problems));
            default:
                return SmokeResult.Fail("no stage " + _stage);
        }
    }

    private void ShowHudPage()
    {
        _menu!.Tabs!.CurrentTab = _menu.Tabs.GetChildren().Select((t, i) => (t, i)).First(t => t.t.Name == "HUD").i;
        Search("hud colour");
    }

    /// <summary>Loads each kind of file straight away.</summary>
    private void Files()
    {
        OwnMenuMusic.Loaded wave = OwnMenuMusic.Load(Good);
        Expect(wave is { Problem: "", Stream: AudioStreamWav { LoopMode: AudioStreamWav.LoopModeEnum.Forward, LoopEnd: 2 * 22050 } }, "the wave: " + wave.Problem);
        foreach (string file in _more)
        {
            long started = Stopwatch.GetTimestamp();
            OwnMenuMusic.Loaded loaded = OwnMenuMusic.Load(file);
            double load = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            bool loops = loaded.Stream is AudioStreamMP3 { Loop: true } or AudioStreamOggVorbis { Loop: true } or AudioStreamWav;
            Expect(loops, Path.GetFileName(file) + ": " + loaded.Problem);
            if (loaded.Stream is null) continue;
            var player = new AudioStreamPlayer { Stream = loaded.Stream };
            ((SceneTree)Engine.GetMainLoop()).Root.AddChild(player);
            started = Stopwatch.GetTimestamp();
            player.Play();
            GD.Print($"own-menu-music {Path.GetFileName(file)}: loaded in {load:F0} ms, {loaded.Stream.GetLength():F0} s long, started in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
            player.QueueFree();
        }
    }

    private void Search(string text)
    {
        Control page = _menu!.Tabs!.GetCurrentTabControl();
        LineEdit search = page.FindChildren("*", nameof(LineEdit), true, false).OfType<LineEdit>().First(e => e.IsVisibleInTree() && e.Name == "SettingsSearch");
        search.Text = text;
        search.EmitSignal(LineEdit.SignalName.TextChanged, text);
    }

    private Button? Row() => _menu!.Controls.GetValueOrDefault("menu_music_file") as Button;

    private string Summary() => (_menu!.FindChild("Setting_menu_music_file", true, false)?.FindChild("SettingSummary", true, false) as Label)?.Text ?? "";

    /// <summary>The window stays as it is when the page applies the settings.</summary>
    private static GameSettings With(string file) => new() { MenuMusicFile = file, DisplayMode = "Windowed", Resolution = "1280x720" };

    private SmokeResult Go(int stage)
    {
        _stage = stage;
        _frames = 0;
        return SmokeResult.Running;
    }

    private void Expect(bool ok, string problem)
    {
        if (!ok) _problems.Add(problem);
    }

    /// <summary>A quiet 16-bit mono tone.</summary>
    private static byte[] Wave(int seconds)
    {
        const int Rate = 22050;
        int data = Rate * seconds * 2;
        byte[] wav = new byte[44 + data];
        Span<byte> w = wav;
        "RIFF"u8.CopyTo(w);
        BinaryPrimitives.WriteInt32LittleEndian(w[4..], 36 + data);
        "WAVEfmt "u8.CopyTo(w[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(w[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(w[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(w[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(w[24..], Rate);
        BinaryPrimitives.WriteInt32LittleEndian(w[28..], Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(w[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(w[34..], 16);
        "data"u8.CopyTo(w[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(w[40..], data);
        for (int i = 0; i < Rate * seconds; i++)
            BinaryPrimitives.WriteInt16LittleEndian(w[(44 + i * 2)..], (short)(MathF.Sin(i * MathF.Tau * 220f / Rate) * 3000f));
        return wav;
    }
}
