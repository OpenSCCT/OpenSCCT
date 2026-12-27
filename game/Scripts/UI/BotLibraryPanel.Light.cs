using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Server.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// Bot profiles in the "In the light" look (docs/MENUS.md): the saved bots at the left, the chosen one's settings in the
/// middle and the bot at the right. It shares its status line and its fields with the other look.
/// </summary>
public partial class BotLibraryPanel
{
    private readonly List<LightOptionRow> _lightRows = [];
    private LightBotEditor? _light;
    private VBoxContainer? _lightList;
    private LightScroll? _lightScroll;
    private LightButton? _newSpy;
    private LightChoices? _sideChoice;
    private Label? _none, _spyTitle, _mercTitle;

    protected override void BuildLight(LightWindow window)
    {
        LightWindow.Write(window.About, "Profiles are saved on this PC. Use them in Customize bots for any bot of their side.");
        _status = window.Status;
        Tell(_status, BotProfileStore.Problem);
        _newSpy = window.HeadButton("NewSpy", "New spy", () => New(0));
        LightButton merc = window.HeadButton("NewMerc", "New mercenary", () => New(1));
        window.HeadButton("ImportProfiles", "Import", () => { if (!Covered) AddChild(new BotImportDialog(Import)); });
        _share = window.HeadButton("ShareProfiles", "Share", () => { if (!Covered) AddChild(new BotShareDialog(Model.Library, Model.Selected?.Title)); });
        window.FootButton("ProfilesCancel", "Cancel", RequestClose);
        window.FootButton("ProfilesSave", "Save profiles", () => { if (Save()) Close(); }, main: true);

        var columns = new HBoxContainer { Name = "Columns", SizeFlagsVertical = SizeFlags.ExpandFill };
        window.Body.AddChild(columns);
        _none = LightWindow.Words("NoProfiles", UiLight.Note);
        _none.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        columns.AddChild(_none);
        _lightList = new VBoxContainer { Name = "List", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _spyTitle = UiLight.Label("SpyHeading", "Spies", 22, UiLight.Spy, UiLight.Bold);
        _mercTitle = UiLight.Label("MercHeading", "Mercenaries", 22, UiLight.Merc, UiLight.Bold);
        _lightList.AddChild(_spyTitle);
        _lightList.AddChild(_mercTitle);
        _lightScroll = new LightScroll("ListScroll", _lightList);
        columns.AddChild(_lightScroll);

        _light = new LightBotEditor(Model, "Bot name");
        _editorCard = _light;
        columns.AddChild(_light);
        _title = _light.Field("ProfileName", SavedBotProfile.MaxTitleLength, text => { if (!_showing) Tell(_titleProblem, Model.Rename(text)); });
        _title.FocusExited += ShowTitle;
        _light.Top.AddChild(_light.FieldRow("Profile", _title));
        _titleProblem = LightWindow.Words("ProfileNameProblem", UiLight.Text);
        _light.Top.AddChild(_titleProblem);
        _sideChoice = new LightChoices("ProfileSide", i => Model.SetSide((byte)i)) { TooltipText = "The other side has its own gadgets and cosmetics. The profile starts with the usual ones there." };
        _light.Top.AddChild(_light.FieldRow("Side", _sideChoice));
        _use = _light.Action("UseProfile", "Use", Use);
        _light.Action("DuplicateProfile", "Duplicate", Duplicate);
        _light.Action("RandomizeProfile", "Randomize", () => Model.Randomize(_random));
        _light.Action("DeleteProfile", "Delete", AskDelete);

        window.Groups = () => Model.Selected is null ? [] : [(LightRow() ?? _lightRows[0], [_lightScroll]), .. _light.Groups()];
        window.Home = () => LightRow() ?? (Control)_newSpy;
        window.Fitted = size =>
        {
            bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
            columns.AddThemeConstantOverride("separation", compact ? 10 : 20);
            _lightScroll.CustomMinimumSize = new Vector2(compact ? 182f : medium ? 300f : 340f, 0f);
            _lightList.AddThemeConstantOverride("separation", compact ? 3 : 5);
            foreach (Label title in new[] { _spyTitle, _mercTitle }) title.AddThemeFontSizeOverride("font_size", compact ? 17 : 22);
            foreach (LightOptionRow row in _lightRows) row.Fit(compact);
            merc.Text = compact ? "New merc" : "New mercenary";
            _none.CustomMinimumSize = new Vector2(compact ? 640f : 760f, 0f);
            _none.AddThemeFontSizeOverride("font_size", compact ? 16 : 20);
            _titleProblem.AddThemeFontSizeOverride("font_size", compact ? 14 : 16);
            _light.Fit(size);
            _sideChoice.Fit(compact);
        };
        Model.Changed += Refresh;
        Refresh();
        window.Refit();
        FocusSelected();
    }

    protected override bool StepBack() => _light?.CloseChoices() ?? false;

    private LightOptionRow? LightRow() => Model.Selected is { } profile ? _rows.GetValueOrDefault(profile.Title) as LightOptionRow : null;

    private void RefreshLight()
    {
        IReadOnlyList<SavedBotProfile> profiles = Model.Library.Profiles;
        bool listed = GetViewport().GuiGetFocusOwner() is { } owner && _lightList!.IsAncestorOf(owner);
        while (_lightRows.Count < profiles.Count)
        {
            int at = _lightRows.Count;
            var row = new LightOptionRow("Profile" + at, () => PressProfile(at));
            row.Fit(Window!.Compact);
            _lightRows.Add(row);
            _lightList!.AddChild(row);
        }

        _rows.Clear();
        int spies = profiles.Count(p => p.Bot.Team == 0);
        for (int i = 0; i < _lightRows.Count; i++)
        {
            LightOptionRow row = _lightRows[i];
            row.Visible = i < profiles.Count;
            if (!row.Visible) continue;
            SavedBotProfile profile = profiles[i];
            row.Set(profile.Title, string.Empty, BotLineupPanel.About(profile));
            row.Mark(profile == Model.Selected ? LightEdge.Left : LightEdge.None);
            _rows[profile.Title] = row;
        }

        // The spies' rows, then the other side's heading and rows.
        _spyTitle!.Visible = spies > 0;
        _mercTitle!.Visible = profiles.Count > spies;
        for (int i = 0; i < _lightRows.Count; i++) _lightList!.MoveChild(_lightRows[i], i + (i < spies ? 1 : 2));
        _lightList!.MoveChild(_mercTitle, spies + 1);

        LightWindow.Write(_none!, profiles.Count == 0 ? "You have no profiles. Make or import one here. You can also save a bot from Customize bots." : null);
        _lightScroll!.Visible = profiles.Count > 0;
        _light!.Visible = Model.Selected is not null;
        _share!.Disabled = profiles.Count == 0;
        if (Model.Selected is not { } selected) return;
        _showing = true;
        if (!_title!.HasFocus()) ShowTitle();
        _sideChoice!.Set(["Spy", "Mercenary"], selected.Bot.Team);
        _use!.Visible = UseFor?.Team == selected.Bot.Team;
        _use.Text = "Use for " + UseFor?.Name;
        _light.Heading = selected.Title;
        _light.Refresh();
        _showing = false;
        // A row that was in use may be another profile's now.
        if (listed) LightRow()?.GrabFocus();
    }

    private void PressProfile(int at)
    {
        if (at >= Model.Library.Profiles.Count) return;
        string title = Model.Library.Profiles[at].Title;
        Tell(_status, null);
        if (title == Model.Selected?.Title) _light!.FocusFirst();
        else Model.Select(title);
    }
}
