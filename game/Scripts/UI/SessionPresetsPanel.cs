using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Server.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>What Session presets works on: the setup of the page it is opened over.</summary>
/// <param name="Capture">The present setup under a name.</param>
/// <param name="Load">Takes a preset, with its map and with its customized bots or without.</param>
public sealed record SessionPresetTarget(Func<string, SessionPreset> Capture, Action<SessionPreset, bool, bool> Load, Func<string, string> MapTitle, Func<string, bool> IsInstalled)
{
    /// <summary>Said under the heading.</summary>
    public string About { get; init; } = "A preset keeps the map, every rule, the bots and the playlist. It never has your password, your address or your account.";
}

/// <summary>
/// Session presets (docs/MENUS.md): the player's named setups at the left, what the chosen one holds at the right. It opens
/// over Create a session and over the lobby's Match rules. Saving, renaming and deleting are kept at once.
/// </summary>
public sealed partial class SessionPresetsPanel : BotDialog
{
    private readonly SessionPresetTarget _target;
    private readonly List<LightOptionRow> _rows = [];
    private readonly List<Label> _lines = [];
    private SessionPresetLibrary _library = SessionPresetStore.Reload();
    private string? _selected;
    private bool _useMap = true, _useBots = true;
    private HBoxContainer? _columns;
    private VBoxContainer? _list, _details, _words;
    private LightScroll? _listScroll, _detailScroll;
    private Label? _none, _name;
    private LightOptionRow? _map, _bots;
    private HFlowContainer? _actions;
    private LightButton? _save, _share, _load;

    public SessionPresetsPanel(SessionPresetTarget target) : base("SessionPresets", "Session presets") => _target = target;

    protected override Vector2 LightSize => new(1180f, 740f);

    private SessionPreset? Selected => _library.Find(_selected);

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, _target.About);
        Tell(window.Status, SessionPresetStore.Problem);
        _save = window.HeadButton("SavePreset", "Save this setup", AskName);
        window.HeadButton("ImportPresets", "Import", () => { if (!Covered) AddChild(new SessionImportDialog(_target.MapTitle, Import)); });
        _share = window.HeadButton("SharePresets", "Share", () => { if (!Covered) AddChild(new SessionShareDialog(_library, _selected, _target.MapTitle)); });
        window.FootButton("PresetsClose", "Close", RequestClose);
        _load = window.FootButton("LoadPreset", "Load preset", LoadPreset, main: true);

        _columns = new HBoxContainer { Name = "Columns", SizeFlagsVertical = SizeFlags.ExpandFill };
        window.Body.AddChild(_columns);
        _none = LightWindow.Words("NoPresets", UiLight.Note);
        _none.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _columns.AddChild(_none);
        _list = new VBoxContainer { Name = "List", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _listScroll = new LightScroll("ListScroll", _list);
        _columns.AddChild(_listScroll);
        _details = new VBoxContainer { Name = "Details", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _columns.AddChild(_details);
        _name = UiLight.Trimmed(UiLight.Label("PresetName", string.Empty, 24, UiLight.Text, UiLight.Bold));
        _details.AddChild(_name);
        _words = new VBoxContainer { Name = "Words", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _detailScroll = new LightScroll("WordsScroll", _words);
        _details.AddChild(_detailScroll);
        _map = new LightOptionRow("UsePresetMap", () => { _useMap = !_useMap; Refresh(); });
        _bots = new LightOptionRow("UsePresetBots", () => { _useBots = !_useBots; Refresh(); });
        _details.AddChild(_map);
        _details.AddChild(_bots);
        _actions = new HFlowContainer { Name = "Actions" };
        _details.AddChild(_actions);
        Action("OverwritePreset", "Replace with this setup", AskOverwrite);
        Action("RenamePreset", "Rename", AskRename);
        Action("DeletePreset", "Delete", AskDelete);

        window.Groups = () => Selected is null ? [] : [(Row() ?? _rows[0], [_listScroll]), (LightWindow.Entry(_details)!, [_details])];
        window.Home = () => Row() ?? (Control)_save;
        window.Fitted = Fit;
        _selected = _library.Presets.FirstOrDefault()?.Title;
        Refresh();
        window.Refit();
        window.Home()?.GrabFocus();

        void Action(string name, string text, Action pressed) => _actions.AddChild(new LightButton(name, pressed, UiLight.Line) { Text = text });
    }

    private void Fit(PlayRowSize size)
    {
        bool compact = size == PlayRowSize.Compact;
        _columns!.AddThemeConstantOverride("separation", compact ? 12 : 24);
        _listScroll!.CustomMinimumSize = new Vector2(compact ? 250f : size == PlayRowSize.Medium ? 380f : 440f, 0f);
        _listScroll.SizeFlagsHorizontal = SizeFlags.Fill;
        _list!.AddThemeConstantOverride("separation", compact ? 3 : 5);
        foreach (LightOptionRow row in _rows.Append(_map!).Append(_bots!)) row.Fit(compact);
        _name!.AddThemeFontSizeOverride("font_size", compact ? 18 : 24);
        _details!.AddThemeConstantOverride("separation", compact ? 6 : 10);
        _words!.AddThemeConstantOverride("separation", compact ? 3 : 7);
        foreach (Label line in _lines) line.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
        _actions!.AddThemeConstantOverride("h_separation", compact ? 5 : 8);
        _actions.AddThemeConstantOverride("v_separation", 5);
        foreach (LightButton button in _actions.GetChildren().OfType<LightButton>()) LightWindow.Sized(button, compact ? 34f : 44f, compact ? 9f : 16f, compact ? 14 : 17);
        _none!.CustomMinimumSize = new Vector2(compact ? 640f : 760f, 0f);
        _none.AddThemeFontSizeOverride("font_size", compact ? 16 : 20);
    }

    private LightOptionRow? Row() => _rows.FirstOrDefault(r => r.Visible && r.Caption == Selected?.Title);

    private void Refresh()
    {
        IReadOnlyList<SessionPreset> presets = _library.Presets;
        bool listed = GetViewport().GuiGetFocusOwner() is { } owner && _list!.IsAncestorOf(owner);
        while (_rows.Count < presets.Count)
        {
            int at = _rows.Count;
            var row = new LightOptionRow("Preset" + at, () => Press(at));
            row.Fit(Window!.Compact);
            _rows.Add(row);
            _list!.AddChild(row);
        }

        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].Visible = i < presets.Count;
            if (i >= presets.Count) continue;
            _rows[i].Set(presets[i].Title, string.Empty, SessionPresetWords.Where(presets[i], _target.MapTitle));
            _rows[i].Mark(ReferenceEquals(presets[i], Selected) ? LightEdge.Left : LightEdge.None);
        }

        LightWindow.Write(_none!, presets.Count == 0 ? "You have no presets. Save this setup under a name, or import one." : null);
        _listScroll!.Visible = presets.Count > 0;
        _share!.Disabled = presets.Count == 0;
        _details!.Visible = Selected is not null;
        _load!.Disabled = Selected is null;
        if (Selected is not { } preset) return;
        _name!.Text = preset.Title;
        ShowLines(SessionPresetWords.Lines(preset, _target.MapTitle));
        bool installed = preset.HasMap && _target.IsInstalled(preset.Setup.Map);
        _map!.Visible = preset.HasMap;
        _map.Set("Change to its map", LightRules.OnOff(installed && _useMap), installed ? string.Empty : "Not installed. The present map stays.", quiet: !installed);
        _bots!.Visible = preset.Bots.Customized.Count > 0;
        _bots.Set("Use its customized bots", LightRules.OnOff(_useBots), _useBots ? "They take the place of yours." : "Yours stay.");
        // A row that was in use may be another preset's now.
        if (listed) Row()?.GrabFocus();
    }

    private void ShowLines(IReadOnlyList<string> lines)
    {
        while (_lines.Count < lines.Count)
        {
            Label line = LightWindow.Words("Line" + _lines.Count, UiLight.Note);
            line.AddThemeFontSizeOverride("font_size", Window!.Compact ? 14 : 17);
            _lines.Add(line);
            _words!.AddChild(line);
        }

        for (int i = 0; i < _lines.Count; i++) LightWindow.Write(_lines[i], i < lines.Count ? lines[i] : null);
    }

    /// <summary>The first press chooses a preset, the second goes on to Load.</summary>
    private void Press(int at)
    {
        if (at >= _library.Presets.Count) return;
        Tell(Window!.Status, null);
        if (_library.Presets[at].Title == _selected)
        {
            _load!.GrabFocus();
            return;
        }

        _selected = _library.Presets[at].Title;
        Refresh();
    }

    private void LoadPreset()
    {
        if (Selected is not { } preset || Covered) return;
        Close();
        _target.Load(preset, _useMap, _useBots && preset.Bots.Customized.Count > 0);
    }

    // ---- changes ----------------------------------------------------------------------------------------------------

    private void AskName()
    {
        if (Covered) return;
        AddChild(new SessionPresetNameDialog("Save this setup", "Keeps this setup on this PC. A preset with the same name can be replaced.", "Save preset", string.Empty, (dialog, name) =>
        {
            SessionPreset preset = _target.Capture(name);
            if (_library.Find(preset.Title) is { } taken)
            {
                dialog.Ask($"Replace your preset \"{taken.Title}\"?", "Replace", () => Keep(_library.Replace(taken.Title, preset), preset.Title, "saved"));
                return null;
            }

            return _library.IsFull ? $"You have {SessionPresetLibrary.MaxPresets} presets, which is the most. Delete one first."
                : Keep(_library.Add(preset, out string title), title, "saved");
        }));
    }

    private void AskRename()
    {
        if (Covered || Selected is not { } preset) return;
        AddChild(new SessionPresetNameDialog("Rename preset", "Its setup stays as it is.", "Rename", preset.Title, (_, name) =>
        {
            SessionPreset renamed = preset.Titled(name);
            return _library.Find(renamed.Title) is { } holder && !ReferenceEquals(holder, preset) ? "You have a preset with this name."
                : Keep(_library.Replace(preset.Title, renamed), renamed.Title, "saved");
        }));
    }

    private void AskOverwrite() => Ask("Replace", preset => $"Replace \"{preset.Title}\" with the present setup?",
        preset => Keep(_library.Replace(preset.Title, _target.Capture(preset.Title)), preset.Title, "replaced"), "OverwritePreset");

    private void AskDelete() => Ask("Delete", preset => $"Delete the preset \"{preset.Title}\"?", preset =>
    {
        int at = _library.Presets.ToList().IndexOf(preset);
        SessionPresetLibrary left = _library.Remove(preset.Title);
        return Keep(left, left.Presets.ElementAtOrDefault(Math.Min(at, left.Presets.Count - 1))?.Title, null, $"\"{preset.Title}\" deleted.");
    }, "DeletePreset");

    private void Ask(string yes, Func<SessionPreset, string> question, Func<SessionPreset, string?> done, string from)
    {
        if (Covered || Selected is not { } preset) return;
        ConfirmBox.Open(this, new ConfirmBox
        {
            Question = question(preset), YesCaption = yes, NoCaption = "Keep",
            Yes = () =>
            {
                Tell(Window!.Status, done(preset) ?? Window.Status.Text);
                (Row() ?? (Control)_save!).GrabFocus();
            },
            No = () => _actions!.GetNode<Control>(from).GrabFocus(),
        });
    }

    private void Import(SessionPresetCodeResult code)
    {
        PresetImport result = _library.Import(code.Presets);
        string? problem = Keep(result.Library, result.Added.FirstOrDefault() ?? _selected, null, SessionPresetWords.Tell(result));
        if (problem is not null) Tell(Window!.Status, problem);
    }

    /// <summary>Saves the presets and shows <paramref name="title"/>. Returns why they could not be saved.</summary>
    private string? Keep(SessionPresetLibrary library, string? title, string? what, string? said = null)
    {
        if (!SessionPresetStore.Save(library)) return SessionPresetStore.Problem;
        _library = library;
        _selected = title;
        Refresh();
        Tell(Window!.Status, said ?? $"\"{title}\" {what}.");
        if (Row() is { } row) row.GrabFocus();
        return null;
    }
}

/// <summary>Asks for a preset's name.</summary>
public sealed partial class SessionPresetNameDialog : BotDialog
{
    private readonly string _about, _okText, _start;
    private readonly Func<SessionPresetNameDialog, string, string?> _done;
    private LineEdit? _field;
    private bool _asked;

    /// <param name="done">Takes the name and closes this, or returns what is wrong with it.</param>
    public SessionPresetNameDialog(string heading, string about, string ok, string start, Func<SessionPresetNameDialog, string, string?> done) : base("PresetNameDialog", heading) =>
        (_about, _okText, _start, _done) = (about, ok, start, done);

    protected override Vector2 LightSize => new(760f, 0f);

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, _about);
        _field = new LineEdit { Name = "PresetTitle", MaxLength = SessionPreset.MaxTitleLength, Text = _start, AccessibilityName = "Preset name", PlaceholderText = "Name" };
        UiLight.StyleField(_field);
        _field.TextSubmitted += _ => Done();
        window.Body.AddChild(_field);
        window.FootButton("PresetNameCancel", "Cancel", RequestClose);
        window.FootButton("PresetNameOk", _okText, Done, main: true);
        window.Groups = () => [(_field, [_field])];
        window.Home = () => _field;
        window.Fitted = size => BotProfileNameDialog.FitField(_field, size);
        window.Refit();
        _field.Edit();
        _field.SelectAll();
    }

    /// <summary>A question over the name. Yes closes this after <paramref name="yes"/>.</summary>
    internal void Ask(string question, string yes, Func<string?> done)
    {
        _asked = true;
        ConfirmBox.Open(this, new ConfirmBox
        {
            Question = question, YesCaption = yes, NoCaption = "Change the name", Yes = () => Finish(done()), No = () => _field!.GrabFocus(),
        });
    }

    private void Done()
    {
        if (Covered) return;
        if (SessionPreset.CleanTitle(_field!.Text).Length == 0)
        {
            Tell(Window!.Status, "Type a name first.");
            _field.Edit();
            return;
        }

        _asked = false;
        string? problem = _done(this, _field.Text);
        if (!_asked) Finish(problem);
    }

    private void Finish(string? problem)
    {
        if (problem is null) Close();
        else Tell(Window!.Status, problem);
    }
}
