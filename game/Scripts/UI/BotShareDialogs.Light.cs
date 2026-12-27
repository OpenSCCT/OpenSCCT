using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>Share in the "In the light" look (docs/MENUS.md): a press on a profile picks it or leaves it out.</summary>
public partial class BotShareDialog
{
    private readonly HashSet<SavedBotProfile> _picked = [];
    private readonly Dictionary<SavedBotProfile, LightOptionRow> _lightRows = [];
    private LightButton? _all;

    protected override Vector2 LightSize => new(860f, 640f);

    private SavedBotProfile[] LightTicked => [.. _library.Profiles.Where(_picked.Contains)];

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, "Pick the profiles to share and copy their code. A friend adds them by pasting it in Import. You can also save them as a file.");
        _all = window.HeadButton("ShareAll", "Select all", () =>
        {
            if (_picked.Count == _library.Profiles.Count) _picked.Clear();
            else _picked.UnionWith(_library.Profiles);
            ShowPicked();
        });
        var list = new VBoxContainer { Name = "List", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var scroll = new LightScroll("ListScroll", list);
        window.Body.AddChild(scroll);
        foreach (SavedBotProfile profile in _library.Profiles)
        {
            if (profile.Title == _first) _picked.Add(profile);
            var row = new LightOptionRow("Share" + _lightRows.Count, () =>
            {
                if (!_picked.Remove(profile)) _picked.Add(profile);
                ShowPicked();
            });
            _lightRows[profile] = row;
            list.AddChild(row);
        }

        _status = window.Status;
        window.FootButton("ShareClose", "Close", RequestClose);
        _file = window.FootButton("ShareFile", "Save as file", PickFile);
        _copy = window.FootButton("ShareCopy", "Copy code", CopyCode, main: true);
        window.Groups = () => [(_lightRows.Values.First(), [scroll])];
        window.Home = () => _lightRows.Values.First();
        window.Fitted = size =>
        {
            list.AddThemeConstantOverride("separation", size == PlayRowSize.Compact ? 3 : 5);
            foreach (LightOptionRow row in _lightRows.Values) row.Fit(size == PlayRowSize.Compact);
        };
        ShowPicked();
        window.Refit();
        (_copy.Disabled ? _lightRows.Values.First() : _copy).GrabFocus();
    }

    private void ShowPicked()
    {
        foreach ((SavedBotProfile profile, LightOptionRow row) in _lightRows)
        {
            bool picked = _picked.Contains(profile);
            row.Set(profile.Title, picked ? "Selected" : string.Empty, profile.Bot.Team == 0 ? "Spy" : "Mercenary");
            row.Mark(picked ? LightEdge.Left : LightEdge.None);
        }

        _all!.Text = _picked.Count == _library.Profiles.Count ? "Select none" : "Select all";
        Count();
    }
}

/// <summary>Import in the "In the light" look (docs/MENUS.md).</summary>
public partial class BotImportDialog
{
    protected override Vector2 LightSize => new(860f, 480f);

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, "Paste a code you were sent or open a profile file. Your own profiles are not changed.");
        _code = new LineEdit { Name = "ImportCode", AccessibilityName = "Profile code", PlaceholderText = "Paste a code here", MaxLength = BotProfileCode.MaxLength + 1 };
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
        window.HeadButton("ImportFile", "Open file", () => BotFileDialog.Open(this, FileDialog.FileModeEnum.OpenFile, string.Empty, ReadFile));
        window.FootButton("ImportCancel", "Cancel", RequestClose);
        _ok = window.FootButton("ImportAdd", "Add profiles", Add, main: true);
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
        if (BotProfileCode.IsIn(clipboard)) Take(clipboard);
        (_ok.Disabled ? paste : _ok).GrabFocus();
    }
}
