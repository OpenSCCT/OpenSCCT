using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using OpenScctGame.Audio;

namespace OpenScctGame.Options;

/// <summary>Options, Audio: the player's own menu music file (docs/AUDIO.md "Your own menu music").</summary>
public partial class OptionsMenu
{
    private const string MenuMusicKey = "menu_music_file";

    private void MenuMusicRow(GridContainer g)
    {
        string file = _edit.MenuMusicFile;
        var label = new Label { Text = "Your own menu music", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(300f, 0f) };
        string? problem = file.Length == 0 ? "" : OwnMenuMusic.ProblemOf(file);
        if (problem is { Length: > 0 }) label.SetMeta("options_summary", problem + " The game's music plays instead.");
        var choose = new Button
        {
            Name = Safe(MenuMusicKey), Text = file.Length == 0 ? "Choose a file…" : Path.GetFileName(file), ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new Vector2(220f, 30f), SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = "Plays an OGG, MP3 or WAV file from this PC in the menus. It repeats and follows Menu music volume. " +
                "The file stays on this PC and nobody else hears it. Use game music brings back the normal music.",
        };
        choose.Pressed += PickMenuMusic;
        var clear = new Button { Name = Safe(MenuMusicKey) + "_Clear", Text = "Use game music", Disabled = file.Length == 0 };
        clear.Pressed += () =>
        {
            _edit.MenuMusicFile = "";
            if (_note is not null) _note.Text = "";
            RebuildPages();
        };
        g.AddChild(label);
        g.AddChild(choose);
        g.AddChild(clear);
        _controls[MenuMusicKey] = choose;
        if (problem is null) CheckMenuMusic(file);
    }

    private void PickMenuMusic()
    {
        if (_dialogOpen) return;
        _dialogOpen = true;
        string? folder = Path.GetDirectoryName(_edit.MenuMusicFile);
        var dialog = new FileDialog
        {
            Name = "MenuMusicDialog", Title = "Choose your menu music", FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true, Filters = ["*.ogg,*.mp3,*.wav;Music files"],
            CurrentDir = Directory.Exists(folder) ? folder : System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyMusic),
        };
        void Close()
        {
            _dialogOpen = false;
            dialog.QueueFree();
        }

        dialog.FileSelected += path =>
        {
            Close();
            ChooseMenuMusic(path);
        };
        dialog.Canceled += Close;
        AddChild(dialog);
        dialog.PopupCentered(new Vector2I(900, 600));
    }

    /// <summary>Takes a file into the draft and tries it, so a bad one is named before Apply.</summary>
    internal void ChooseMenuMusic(string path)
    {
        _edit.MenuMusicFile = path;
        if (_note is not null) _note.Text = "";
        CheckMenuMusic(path);
        RebuildPages();
    }

    private string? _checkingMusic;

    private async void CheckMenuMusic(string path)
    {
        if (_checkingMusic == path) return;
        _checkingMusic = path;
        OwnMenuMusic.Loaded loaded = await OwnMenuMusic.LoadAsync(path);
        loaded.Stream?.Dispose();
        if (!IsInstanceValid(this) || !IsInsideTree() || _checkingMusic != path) return;
        _checkingMusic = null;
        if (loaded.Problem.Length == 0 || _edit.MenuMusicFile != path) return;
        if (_note is not null) _note.Text = loaded.Problem + " The game's music plays instead.";
        RebuildPages();
    }
}
