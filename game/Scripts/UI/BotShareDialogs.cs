using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>Share: ticks profiles and gives them out as a code on the clipboard or as a file.</summary>
public partial class BotShareDialog : BotDialog
{
    private readonly BotProfileLibrary _library;
    private readonly string? _first;
    private readonly Dictionary<SavedBotProfile, CheckBox> _boxes = new();
    private Label? _status;
    private Button? _copy, _file;

    public BotShareDialog(BotProfileLibrary library, string? first)
        : base("ShareProfiles", "Share profiles", new Vector2(760, 620))
    {
        _library = library;
        _first = first;
    }

    /// <summary>The clipboard. Smokes put their own here, so that a run leaves the player's alone.</summary>
    internal static Action<string> Copy { get; set; } = DisplayServer.ClipboardSet;

    internal static Func<string> Paste { get; set; } = DisplayServer.ClipboardGet;

    private SavedBotProfile[] Ticked => Window is not null ? LightTicked : _boxes.Where(b => b.Value.ButtonPressed).Select(b => b.Key).ToArray();

    private void Count()
    {
        _copy!.Disabled = _file!.Disabled = Ticked.Length == 0;
        Tell(_status, null);
    }

    private static string Amount(int n) => n == 1 ? "1 profile" : n + " profiles";

    private void CopyCode()
    {
        SavedBotProfile[] ticked = Ticked;
        Copy(BotProfileCode.Encode(ticked));
        Tell(_status, Amount(ticked.Length) + " copied. Paste the code into a message.");
    }

    private void PickFile()
    {
        SavedBotProfile[] ticked = Ticked;
        BotFileDialog.Open(this, FileDialog.FileModeEnum.SaveFile, ticked.Length == 1 ? ticked[0].Title : "bots", WriteFile);
    }

    internal void WriteFile(string path)
    {
        SavedBotProfile[] ticked = Ticked;
        if (!Path.HasExtension(path) || !Path.GetExtension(path).Equals("." + BotProfileCode.FileExtension, StringComparison.OrdinalIgnoreCase))
            path += "." + BotProfileCode.FileExtension;
        try
        {
            File.WriteAllText(path, BotProfileCode.Encode(ticked));
            Tell(_status, Amount(ticked.Length) + " saved in " + Path.GetFileName(path) + ".");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Tell(_status, "The file could not be written: " + e.Message);
        }
    }
}

/// <summary>Import: takes a code or a file, says what is in it, and adds it on request.</summary>
public partial class BotImportDialog : BotDialog
{
    private readonly Action<BotProfileCodeResult> _add;
    private BotProfileCodeResult? _found;
    private LineEdit? _code;
    private Label? _status, _contents;
    private Button? _ok;

    public BotImportDialog(Action<BotProfileCodeResult> add)
        : base("ImportProfiles", "Import profiles", new Vector2(760, 520)) => _add = add;

    private void Take(string text)
    {
        _code!.Text = text.Length > BotProfileCode.MaxLength ? string.Empty : text;
        Show(text);
    }

    private void Show(string text)
    {
        _found = string.IsNullOrWhiteSpace(text) ? null : BotProfileCode.Decode(text);
        Tell(_status, _found is null ? "There is nothing to read yet." : _found.Problem ?? (_found.Profiles.Count == 1 ? "1 profile found:" : _found.Profiles.Count + " profiles found:"));
        _contents!.Text = _found is null ? string.Empty : string.Join("\n", _found.Profiles
            .Select(p => $"{p.Title} ({(p.Bot.Team == 0 ? "spy" : "mercenary")})").Concat(_found.Notes.Count > 0 ? _found.Notes.Prepend(string.Empty) : []));
        _ok!.Disabled = _found is not { Profiles.Count: > 0 };
    }

    internal void ReadFile(string path)
    {
        try
        {
            if (new FileInfo(path).Length <= BotProfileCode.MaxLength)
            {
                Take(File.ReadAllText(path));
                return;
            }

            Take(string.Empty);
            Tell(_status, "This file is too big to be a bot profile file.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Show(string.Empty);
            Tell(_status, "The file could not be read: " + e.Message);
        }
    }

    private void Add()
    {
        if (_found is not { Profiles.Count: > 0 } found) return;
        Close();
        _add(found);
    }
}

/// <summary>The system's file window for profile files.</summary>
internal static class BotFileDialog
{
    public static void Open(Node parent, FileDialog.FileModeEnum mode, string name, Action<string> chosen)
    {
        if (parent.GetNodeOrNull("ProfileFile") is not null) return;
        var dialog = new FileDialog
        {
            Name = "ProfileFile", FileMode = mode, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true,
            Filters = ["*." + BotProfileCode.FileExtension + ";OpenSCCT bot profiles"],
            CurrentDir = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments),
        };
        if (name.Length > 0) dialog.CurrentFile = name + "." + BotProfileCode.FileExtension;
        dialog.FileSelected += path =>
        {
            chosen(path);
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        parent.AddChild(dialog);
        dialog.PopupCentered(new Vector2I(900, 600));
    }
}
