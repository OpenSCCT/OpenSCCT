using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>Share for session presets: gives the picked ones out as a code on the clipboard or as a file.</summary>
public sealed partial class SessionShareDialog(SessionPresetLibrary library, string? first, Func<string, string> mapTitle) : BotDialog("ShareSessionPresets", "Share presets")
{
    private readonly HashSet<SessionPreset> _picked = [];
    private readonly Dictionary<SessionPreset, LightOptionRow> _rows = [];
    private LightButton? _all, _copy, _file;

    protected override Vector2 LightSize => new(860f, 640f);

    private SessionPreset[] Ticked => [.. library.Presets.Where(_picked.Contains)];

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, "Pick the presets to share and copy their code. A friend adds them by pasting it in Import. You can also save them as a file.");
        _all = window.HeadButton("ShareAll", "Select all", () =>
        {
            if (_picked.Count == library.Presets.Count) _picked.Clear();
            else _picked.UnionWith(library.Presets);
            ShowPicked();
        });
        var list = new VBoxContainer { Name = "List", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var scroll = new LightScroll("ListScroll", list);
        window.Body.AddChild(scroll);
        foreach (SessionPreset preset in library.Presets)
        {
            if (preset.Title == first) _picked.Add(preset);
            var row = new LightOptionRow("Share" + _rows.Count, () =>
            {
                if (!_picked.Remove(preset)) _picked.Add(preset);
                ShowPicked();
            });
            _rows[preset] = row;
            list.AddChild(row);
        }

        window.FootButton("ShareClose", "Close", RequestClose);
        _file = window.FootButton("ShareFile", "Save as file", PickFile);
        _copy = window.FootButton("ShareCopy", "Copy code", CopyCode, main: true);
        window.Groups = () => [(_rows.Values.First(), [scroll])];
        window.Home = () => _rows.Values.First();
        window.Fitted = size =>
        {
            list.AddThemeConstantOverride("separation", size == PlayRowSize.Compact ? 3 : 5);
            foreach (LightOptionRow row in _rows.Values) row.Fit(size == PlayRowSize.Compact);
        };
        ShowPicked();
        window.Refit();
        (_copy.Disabled ? _rows.Values.First() : _copy).GrabFocus();
    }

    private void ShowPicked()
    {
        foreach ((SessionPreset preset, LightOptionRow row) in _rows)
        {
            bool picked = _picked.Contains(preset);
            row.Set(preset.Title, picked ? "Selected" : string.Empty, SessionPresetWords.Where(preset, mapTitle));
            row.Mark(picked ? LightEdge.Left : LightEdge.None);
        }

        _all!.Text = _picked.Count == library.Presets.Count ? "Select none" : "Select all";
        _copy!.Disabled = _file!.Disabled = _picked.Count == 0;
        Tell(Window!.Status, null);
    }

    private static string Amount(int n) => SessionPresetWords.Count(n, "preset");

    private void CopyCode()
    {
        SessionPreset[] ticked = Ticked;
        BotShareDialog.Copy(SessionPresetCode.Encode(ticked));
        Tell(Window!.Status, Amount(ticked.Length) + " copied. Paste the code into a message.");
    }

    private void PickFile()
    {
        SessionPreset[] ticked = Ticked;
        SessionPresetFileDialog.Open(this, FileDialog.FileModeEnum.SaveFile, ticked.Length == 1 ? ticked[0].Title : "session presets", WriteFile);
    }

    internal void WriteFile(string path)
    {
        SessionPreset[] ticked = Ticked;
        if (!Path.GetExtension(path).Equals("." + SessionPresetCode.FileExtension, StringComparison.OrdinalIgnoreCase)) path += "." + SessionPresetCode.FileExtension;
        try
        {
            File.WriteAllText(path, SessionPresetCode.Encode(ticked));
            Tell(Window!.Status, Amount(ticked.Length) + " saved in " + Path.GetFileName(path) + ".");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Tell(Window!.Status, "The file could not be written: " + e.Message);
        }
    }
}

/// <summary>Import for session presets: takes a code or a file, says what is in it, and adds it on request.</summary>
public sealed partial class SessionImportDialog(Func<string, string> mapTitle, Action<SessionPresetCodeResult> add) : BotDialog("ImportSessionPresets", "Import presets")
{
    private SessionPresetCodeResult? _found;
    private LineEdit? _code;
    private Label? _status, _contents;
    private Button? _ok;

    protected override Vector2 LightSize => new(860f, 520f);

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, "Paste a code you were sent or open a preset file. Your own presets are not changed.");
        _code = new LineEdit { Name = "ImportCode", AccessibilityName = "Preset code", PlaceholderText = "Paste a code here", MaxLength = SessionPresetCode.MaxLength + 1 };
        UiLight.StyleField(_code);
        _code.TextChanged += Show;
        window.Body.AddChild(_code);
        _status = LightWindow.Words("ImportStatus", UiLight.Text);
        window.Body.AddChild(_status);
        _contents = LightWindow.Words("ImportContents", UiLight.Note);
        _contents.Visible = true;
        _contents.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var scroll = new LightScroll("ContentsScroll", _contents);
        window.Body.AddChild(scroll);
        window.Reading = scroll;
        LightButton paste = window.HeadButton("ImportPaste", "Paste", () => Take(BotShareDialog.Paste()));
        window.HeadButton("ImportFile", "Open file", () => SessionPresetFileDialog.Open(this, FileDialog.FileModeEnum.OpenFile, string.Empty, ReadFile));
        window.FootButton("ImportCancel", "Cancel", RequestClose);
        _ok = window.FootButton("ImportAdd", "Add presets", Add, main: true);
        _ok.Disabled = true;
        window.Groups = () => [(_code, [_code])];
        window.Home = () => paste;
        window.Fitted = size =>
        {
            BotProfileNameDialog.FitField(_code, size);
            foreach (Label label in new[] { _status, _contents }) label.AddThemeFontSizeOverride("font_size", size == PlayRowSize.Compact ? 15 : 18);
        };
        window.Refit();
        string clipboard = BotShareDialog.Paste();
        if (SessionPresetCode.IsIn(clipboard)) Take(clipboard);
        (_ok.Disabled ? paste : _ok).GrabFocus();
    }

    private void Take(string text)
    {
        _code!.Text = text.Length > SessionPresetCode.MaxLength ? string.Empty : text;
        Show(text);
    }

    private void Show(string text)
    {
        _found = string.IsNullOrWhiteSpace(text) ? null : SessionPresetCode.Decode(text);
        Tell(_status, _found is null ? "There is nothing to read yet." : _found.Problem ?? SessionPresetWords.Count(_found.Presets.Count, "preset") + " found:");
        _contents!.Text = _found is null ? string.Empty : string.Join("\n", _found.Presets
            .Select(p => p.Title + "\n    " + string.Join(' ', SessionPresetWords.Lines(p, mapTitle))).Concat(_found.Notes.Count > 0 ? _found.Notes.Prepend(string.Empty) : []));
        _ok!.Disabled = _found is not { Presets.Count: > 0 };
    }

    internal void ReadFile(string path)
    {
        try
        {
            if (new FileInfo(path).Length <= SessionPresetCode.MaxLength)
            {
                Take(File.ReadAllText(path));
                return;
            }

            Take(string.Empty);
            Tell(_status, "This file is too big to be a session preset file.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Show(string.Empty);
            Tell(_status, "The file could not be read: " + e.Message);
        }
    }

    private void Add()
    {
        if (_found is not { Presets.Count: > 0 } found) return;
        Close();
        add(found);
    }
}

/// <summary>The system's file window for session preset files.</summary>
internal static class SessionPresetFileDialog
{
    public static void Open(Node parent, FileDialog.FileModeEnum mode, string name, Action<string> chosen)
    {
        if (parent.GetNodeOrNull("PresetFile") is not null) return;
        var dialog = new FileDialog
        {
            Name = "PresetFile", FileMode = mode, Access = FileDialog.AccessEnum.Filesystem, UseNativeDialog = true,
            Filters = ["*." + SessionPresetCode.FileExtension + ";OpenSCCT session presets"],
            CurrentDir = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments),
        };
        if (name.Length > 0) dialog.CurrentFile = name + "." + SessionPresetCode.FileExtension;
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
