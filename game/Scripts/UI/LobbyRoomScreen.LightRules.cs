using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Server;
using OpenScct.Server.Online;

namespace OpenScctGame.UI;

/// <summary>
/// The Lobby Room's Match rules in the "In the light" look (docs/MENUS.md). The host gets the maps and the rows of Create a
/// session and applies a draft. Everyone else reads the rules. The draft, what it means when somebody else changes the
/// match, and applying it are the Lobby Room's own.
/// </summary>
public partial class LobbyRoomScreen
{
    private static readonly SessionRow[] ReadRows =
    [
        SessionRow.Mode, SessionRow.MaxPlayers, SessionRow.TimeLimit, SessionRow.Bots, SessionRow.BotsPerSide, SessionRow.SpyBots, SessionRow.MercBots, SessionRow.BotSkill,
        SessionRow.SpyLives, SessionRow.MercLives, SessionRow.Respawn, SessionRow.ActiveDisks, SessionRow.DisksToTake, SessionRow.Practice, SessionRow.Alternate,
        SessionRow.Revenge, SessionRow.GamesInARow, SessionRow.RandomMap, SessionRow.AutoBalance, SessionRow.VoiceChat, SessionRow.VoiceInLobby,
    ];

    private bool _moreOpen, _moreFromLobby, _ruleEditor;
    private LightRules? _rules;
    private LightMapPicker? _picker;
    private HBoxContainer? _rulesMain, _rulesHead;
    private VBoxContainer? _rulesLeft, _rulesView, _rulesSettings, _rulesSideColumn, _rulesGuest;
    private BoxContainer? _rulesColumns;
    private GridContainer? _readGrid;
    private LightScroll? _rulesSettingsScroll, _readScroll;
    private PanelContainer? _rulesFooter, _rulesSide;
    private MarginContainer? _rulesSideMargin;
    private Label? _rulesHeading, _rulesSummary, _rulesMapName;
    private TextureRect? _rulesPicture;
    private string? _rulesPictureMap;
    private LightValueRow? _moreRules, _presets, _hostRecord, _guestRecord, _readAlternate;
    private LightButton? _mapDefaults, _closeMore, _closeRules;
    private Control? _lastRulesFocus;
    private readonly Dictionary<SessionRow, (Label Caption, Label Value)> _readLines = [];
    private (Label Caption, Label Value) _nextMap;

    /// <summary>The map tiles of Match rules as shown (tests).</summary>
    internal IReadOnlyList<LightMapTile> RuleTiles => _picker?.ShownTiles ?? [];

    private void BuildLightRules()
    {
        _settingsPanel!.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Base));
        _settingsPanel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var page = new Control { Name = "RulesPage", MouseFilter = MouseFilterEnum.Ignore };
        _settingsPanel.AddChild(page);
        _rules = new LightRules(Parameters!);
        _picker = new LightMapPicker(_mapCatalog ?? new MapCatalog(), Session!.Maps, Parameters!.Setup.Map, Parameters.SelectMap,
            () => (ApplyButton is { Disabled: false } ? ApplyButton : _closeRules!).GrabFocus());
        _rulesMain = new HBoxContainer { Name = "RulesMain", AnchorRight = 1f, AnchorBottom = 1f };
        page.AddChild(_rulesMain);
        _rulesLeft = new VBoxContainer { Name = "RulesLeft", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rulesMain.AddChild(_rulesLeft);

        _rulesHead = new HBoxContainer { Name = "RulesHead" };
        _rulesHead.AddThemeConstantOverride("separation", 10);
        _rulesLeft.AddChild(_rulesHead);
        _rulesHeading = UiLight.Trimmed(UiLight.Label("RulesHeading", "Match rules", 38, UiLight.Text, UiLight.Wide));
        _rulesHead.AddChild(_rulesHeading);
        _rulesHead.AddChild(_picker.Random);
        _rulesHead.AddChild(_picker.Search);
        _mapDefaults = HeadButton("MapDefaults", "Map defaults", () => Parameters.ResetToMap());
        _mapDefaults.TooltipText = "Takes the map’s own rules back";
        _closeMore = HeadButton("CloseMoreRules", "Back to maps", () => OpenMoreRules(false));
        _rulesLeft.AddChild(_picker);
        BuildMoreRules();
        BuildReadRules();
        BuildRulesSide();
        BuildRulesKeys(page);

        RefreshLightRules();

        LightButton HeadButton(string name, string text, Action pressed)
        {
            var button = new LightButton(name, pressed, UiLight.Slate) { Text = text, SizeFlagsVertical = SizeFlags.ShrinkCenter };
            _rulesHead!.AddChild(button);
            return button;
        }
    }

    private void BuildMoreRules()
    {
        _rulesView = new VBoxContainer { Name = "MoreRulesView", SizeFlagsVertical = SizeFlags.ExpandFill };
        _rulesLeft!.AddChild(_rulesView);
        _rulesColumns = new BoxContainer { Name = "RulesColumns", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rulesView.AddChild(new LightScroll("RulesScroll", _rulesColumns));
        _rulesColumns.AddChild(_rules!.RoundColumn(OpenAlternate, OpenPlaylist));
        AlternateButton = _rules.Alternate;
        VBoxContainer other = LightRules.Column("OtherColumn");
        _rulesColumns.AddChild(other);
        _rules.Section(other, "Bots");
        other.AddChild(_rules.Switch(SessionRow.Bots));
        other.AddChild(_rules.Switch(SessionRow.BotSkill));
        BotsButton = LightRules.Open("CustomizeBots", "Customize bots", OpenBots);
        other.AddChild(BotsButton);
        _rules.Section(other, "On this PC");
        _hostRecord = RecordRow("SettingsRecordDemos");
        other.AddChild(_hostRecord);
        _settingsRecordingNote = _rules.Note("HostRecordingNote");
        other.AddChild(_settingsRecordingNote);
    }

    /// <summary>What everyone but the host sees: each rule with its value, nothing to press.</summary>
    private void BuildReadRules()
    {
        _readGrid = new GridContainer { Name = "ReadRules", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (SessionRow row in ReadRows)
        {
            Label caption = UiLight.Trimmed(UiLight.Label(row + "Name", string.Empty, 18, UiLight.Note));
            Label value = UiLight.Label(row + "Is", string.Empty, 18, UiLight.Text, UiLight.Semi);
            _readLines[row] = (caption, value);
            _readGrid.AddChild(caption);
            _readGrid.AddChild(value);
        }

        _nextMap = (UiLight.Trimmed(UiLight.Label("NextMapName", "Next map", 18, UiLight.Note)), UiLight.Label("NextMapIs", string.Empty, 18, UiLight.Text, UiLight.Semi));
        (_nextMap.Value.AutowrapMode, _nextMap.Value.SizeFlagsHorizontal) = (TextServer.AutowrapMode.WordSmart, SizeFlags.ExpandFill);
        _nextMap.Caption.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        _readGrid.AddChild(_nextMap.Caption);
        _readGrid.AddChild(_nextMap.Value);

        _readScroll = new LightScroll("ReadScroll", _readGrid);
        _rulesLeft!.AddChild(_readScroll);
    }

    private void BuildRulesSide()
    {
        _rulesSide = new PanelContainer { Name = "RulesSide" };
        _rulesSide.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate));
        _rulesMain!.AddChild(_rulesSide);
        _rulesSideMargin = new MarginContainer { Name = "Margin" };
        _rulesSide.AddChild(_rulesSideMargin);
        _rulesSideColumn = new VBoxContainer { Name = "Column" };
        _rulesSideMargin.AddChild(_rulesSideColumn);

        _rulesSettings = new VBoxContainer { Name = "Settings", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rulesSettingsScroll = new LightScroll("SettingsScroll", _rulesSettings);
        _rulesSideColumn.AddChild(_rulesSettingsScroll);
        _rules!.AddModes(_rulesSettings);
        _rules.AddPlaces(_rulesSettings);
        _moreRules = new LightValueRow("MoreRules", () => OpenMoreRules(!_moreOpen));
        _rulesSideColumn.AddChild(_moreRules);
        _presets = LightRules.Open("SessionPresets", "Session presets", OpenPresets);
        _rulesSideColumn.AddChild(_presets);

        _rulesGuest = new VBoxContainer { Name = "GuestSide", SizeFlagsVertical = SizeFlags.ExpandFill };
        _rulesGuest.AddThemeConstantOverride("separation", 8);
        _rulesSideColumn.AddChild(_rulesGuest);
        _rulesPicture = new TextureRect
        {
            Name = "RulesPicture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _rulesGuest.AddChild(_rulesPicture);
        _rulesMapName = UiLight.Trimmed(UiLight.Label("RulesMapName", string.Empty, 22, UiLight.Text, UiLight.Bold));
        _rulesGuest.AddChild(_rulesMapName);
        _readAlternate = LightRules.Open("ReadAlternate", "Alternate rules", OpenAlternate);
        _rulesGuest.AddChild(_readAlternate);
        _guestRecord = RecordRow("GuestRecordDemos");
        _rulesGuest.AddChild(_guestRecord);

        _recordingNote = _rules.Note("GuestRecordingNote");
        _rulesGuest.AddChild(_recordingNote);
        _rulesSummary = UiLight.Label("RulesSummary", string.Empty, 17, UiLight.Note);
        _settingsDraftNote = UiLight.Label("RulesDraft", string.Empty, 17, UiLight.Text, UiLight.Semi);
        _rulesSummary.AutowrapMode = _settingsDraftNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _rulesSideColumn.AddChild(_rulesSummary);
        _rulesSideColumn.AddChild(_settingsDraftNote);
        var apply = new LightButton("Apply", Apply, UiLight.Line) { Text = "Apply changes" };
        if (UiLight.Bold is { } bold) apply.AddThemeFontOverride("font", bold);
        ApplyButton = apply;
        _rulesSideColumn.AddChild(apply);
        _closeRules = new LightButton("DiscardSettings", RequestCloseSettings, UiLight.Line) { Text = "Close" };
        _rulesSideColumn.AddChild(_closeRules);
    }

    private LightValueRow RecordRow(string name) => new(name, () =>
    {
        // Each player's own choice. It holds at once, without Apply.
        Session?.SetRecordDemos(!Session.RecordDemos);
        RefreshRecordingControls();
        RefreshLightRules();
    }) { TooltipText = DemoRecordingText.Tooltip };

    private void BuildRulesKeys(Control page)
    {
        _rulesFooter = new PanelContainer { Name = "RulesFooter", AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f, GrowVertical = GrowDirection.Begin };
        page.AddChild(_rulesFooter);
        var line = new HBoxContainer { Name = "Line", Alignment = BoxContainer.AlignmentMode.End };
        line.AddThemeConstantOverride("separation", 9);
        _rulesFooter.AddChild(line);
        foreach ((string keyboard, string pad, string text) in new[] { ("Enter", "A", "Select"), ("Tab", string.Empty, "Next group"), ("Esc", "B", "Back") })
        {
            Label cap = UiLight.KeyCap(keyboard), label = UiLight.Label("Text", text + "  ", 16, UiLight.Note);
            line.AddChild(cap);
            line.AddChild(label);
            _keys.Add((cap, keyboard, pad, label));
        }
    }

    private void OpenMoreRules(bool open)
    {
        _moreOpen = open;
        _moreFromLobby = false;
        RefreshLightRules();
        if (open) _rules![SessionRow.SpyLives].Less.GrabFocus();
        else _moreRules!.GrabFocus();
        _picker!.Reveal();
    }

    /// <summary>Opens on the session's map, on Match Configuration, or on Close for somebody who only reads.</summary>
    private void FocusLightRules(bool configuration)
    {
        if (configuration)
        {
            OpenMoreRules(true);
            _moreFromLobby = true;
            return;
        }

        _moreOpen = _moreFromLobby = false;
        RefreshLightRules();
        ((_ruleEditor ? _picker!.Current : null) ?? (Control)_closeRules!).GrabFocus();
        _picker!.Reveal();
    }

    /// <summary>Escape leaves Match Configuration before it leaves the page, unless the lobby opened it directly.</summary>
    private bool CloseMoreRules()
    {
        if (!_moreOpen || _moreFromLobby || !_ruleEditor) return false;
        OpenMoreRules(false);
        return true;
    }

    private void RefreshLightRules()
    {
        if (Session is not { } s || Parameters is not { } model || _closeRules is null) return;
        _ruleEditor = s.CanControl;
        bool more = _ruleEditor && _moreOpen, maps = _ruleEditor && !_moreOpen;
        _picker!.Visible = _picker.Random.Visible = _picker.Search.Visible = maps;
        _rulesView!.Visible = _mapDefaults!.Visible = _closeMore!.Visible = more;
        _readScroll!.Visible = _rulesGuest!.Visible = !_ruleEditor;
        _rulesSettingsScroll!.Visible = _moreRules!.Visible = _presets!.Visible = _rulesSummary!.Visible = _ruleEditor;
        _rulesHeading!.Text = more ? "Match Configuration" : "Match rules";
        _rules!.HasPlan = s.Plan is not null;
        _rules.Refresh();
        _picker.Choose(model.Setup.Map);
        _moreRules.Set("Match Configuration", SessionDraft.RulesNote(model));
        _moreRules.Mark(more ? LightEdge.Left : LightEdge.None);
        BotsButton!.Visible = _ruleEditor && s.BotLineup is not null;
        string record = LightRules.OnOff(s.RecordDemos);
        _hostRecord!.Set(DemoRecordingText.Label, record);
        _guestRecord!.Set(DemoRecordingText.Label, record);
        int people = s.Members.Count(p => !p.IsBot && p.Side is not null);
        _rulesSummary.Text = SessionDraft.Summary(model, _picker.ChosenTitle) +
            (people > model.Setup.MaxPlayers ? " " + people + " people are playing, so there will be " + people + " player slots." : string.Empty);
        if (!_ruleEditor) ShowReadRules(model);
        KeepRulesFocus();
    }

    private void ShowReadRules(CreateSessionModel model)
    {
        foreach ((SessionRow row, (Label caption, Label value)) in _readLines)
        {
            caption.Visible = value.Visible = model.Visible(row);
            caption.Text = LightRules.Caption(model, row);
            value.Text = row == SessionRow.Mode ? CreateSessionModel.ModeName(model.Setup.Mode) : LightRules.Value(model, row);
        }

        PlaylistEntry? next = Session!.NextInPlaylist;
        _nextMap.Caption.Visible = _nextMap.Value.Visible = next is not null;
        if (next is not null) _nextMap.Value.Text = MenuSessions.Spoken(MapTitle(next.Map)) + (next.Mode == model.Setup.Mode ? string.Empty : ", " + LobbySetup.ModeName(next.Mode));
        _readAlternate!.Visible = model.Setup.Alternate.On;
        _rulesMapName!.Text = _picker!.ChosenTitle;
        if (_rulesPictureMap == model.Setup.Map) return;
        _rulesPictureMap = model.Setup.Map;
        _rulesPicture!.Texture = MapImages.Wide(_mapCatalog, _rulesPictureMap);
    }

    /// <summary>A change can hide the item in use, and a page that closes over this one leaves nothing in use.</summary>
    private void KeepRulesFocus()
    {
        if (_settingsPanel is not { Visible: true } || !IsInsideTree() || GetChildren().Any(c => c is ConfirmBox or AlternateModePanel or BotDialog && !c.IsQueuedForDeletion())) return;
        if (GetViewport().GuiGetFocusOwner() is { } focus && focus.IsVisibleInTree())
        {
            if (_settingsPanel.IsAncestorOf(focus)) _lastRulesFocus = focus;
            return;
        }

        if (_lastRulesFocus is { } last && IsInstanceValid(last) && last.IsVisibleInTree() && last.FocusMode == FocusModeEnum.All) last.GrabFocus();
        else (_moreOpen && _ruleEditor ? _closeMore! : _closeRules!).GrabFocus();
    }

    private void ProcessLightRules()
    {
        if (_settingsPanel is not { Visible: true }) return;
        _picker!.Process();
        KeepRulesFocus();
    }

    private IEnumerable<(Control Entry, Control[] Parts)> RuleGroups()
    {
        if (!_ruleEditor)
        {
            yield return (_guestRecord!, [_rulesGuest!]);
            yield return (_closeRules!, [_closeRules!]);
            yield break;
        }

        if (_moreOpen)
        {
            yield return (_closeMore!, [_rulesHead!]);
            yield return (_rules![SessionRow.SpyLives].Less, [_rulesColumns!.GetNode<Control>("RulesColumn")]);
            yield return (_rules.Row(SessionRow.Bots), [_rulesColumns.GetNode<Control>("OtherColumn")]);
        }
        else
        {
            yield return (_picker!.Search, [_rulesHead!]);
            foreach (var group in _picker.TabGroups()) yield return group;
        }

        yield return (_rules!.Modes.Current!, [_rules.Modes]);
        yield return (_rules.Places.Current!, [_rules.Places]);
        yield return (_rules[SessionRow.MaxPlayers].Less, [.. LightRules.Numbers.Select(r => _rules[r])]);
        yield return (_moreRules!, [_moreRules!, _presets!]);
        yield return (ApplyButton is { Disabled: false } ? ApplyButton : _closeRules!, [ApplyButton!, _closeRules!]);
    }

    /// <summary>The page lies exactly over the Lobby Room, at the same scale.</summary>
    private void FitLightRulesCanvas()
    {
        if (_settingsCanvas!.Scale != PageCanvas.Scale)
        {
            _settingsCanvas.Scale = PageCanvas.Scale;
            _settingsCanvas.OversamplingWithScale = OversamplingWithScaleEnum.Disabled;
            _settingsCanvas.OversamplingWithScale = OversamplingWithScaleEnum.Enabled;
            RedrawSoon(_settingsCanvas);
        }

        if (_settingsCanvas.Size != PageCanvas.Size) _settingsCanvas.Size = PageCanvas.Size;
    }

    private void FitLightRules(PlayRowSize size)
    {
        if (_rulesMain is null) return;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        float edge = UiLight.Edge(compact, LayoutSize), foot = compact ? 40f : 56f, gap = compact ? 12f : medium ? 20f : 34f;
        _rulesMain.OffsetLeft = edge;
        _rulesMain.OffsetRight = -edge;
        _rulesMain.OffsetTop = gap;
        _rulesMain.OffsetBottom = -foot - gap;
        _rulesMain.AddThemeConstantOverride("separation", compact ? 12 : 28);
        _rulesFooter!.OffsetTop = -foot;
        _rulesFooter.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, edge));
        _rulesLeft!.AddThemeConstantOverride("separation", compact ? 8 : 14);
        _picker!.Fit(compact);
        _rules!.Fit(size, _rulesSettings!);
        _rulesHeading!.AddThemeFontSizeOverride("font_size", compact ? 21 : medium ? 32 : 38);
        foreach (LightButton button in new[] { _mapDefaults!, _closeMore! }) Size(button, compact ? 36f : 48f, compact ? 10f : 20f, compact ? 15 : 17);
        _rulesColumns!.Vertical = compact;
        _rulesColumns.AddThemeConstantOverride("separation", compact ? 10 : 28);
        foreach (LightValueRow row in new[] { _hostRecord!, _guestRecord!, _readAlternate!, (LightValueRow)BotsButton! }) row.Fit(compact);
        foreach (LightValueRow row in new[] { _moreRules!, _presets! }) row.Fit(compact || medium);
        // One column of rules in a narrow window has to be low to fit.
        bool narrow = LayoutSize.X < 1000f;
        _readGrid!.Columns = narrow ? 2 : 4;
        _readGrid.AddThemeConstantOverride("h_separation", compact ? 14 : 28);
        _readGrid.AddThemeConstantOverride("v_separation", narrow ? -1 : compact ? 5 : medium ? 10 : 16);
        foreach ((Label caption, Label value) in _readLines.Values.Append(_nextMap))
            foreach (Label label in new[] { caption, value }) label.AddThemeFontSizeOverride("font_size", narrow ? 14 : compact ? 15 : medium ? 17 : 19);
        _rulesPicture!.CustomMinimumSize = new Vector2(0f, compact ? 130f : medium ? 190f : 240f);
        _rulesMapName!.AddThemeFontSizeOverride("font_size", compact ? 18 : 24);
        _rulesSide!.CustomMinimumSize = new Vector2(compact ? 312f : medium ? 400f : 500f, 0f);
        int margin = compact ? 12 : medium ? 18 : 28, low = compact ? 10 : medium ? 14 : 24;
        foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
            _rulesSideMargin!.AddThemeConstantOverride(side, side is "margin_top" or "margin_bottom" ? low : margin);
        _rulesSideColumn!.AddThemeConstantOverride("separation", compact ? 6 : 10);
        _rulesSettings!.AddThemeConstantOverride("separation", compact ? 5 : 7);
        foreach (Label text in new[] { _rulesSummary!, _settingsDraftNote! })
        {
            text.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 15 : 17);
            text.AddThemeConstantOverride("line_spacing", -4);
        }

        Size((LightButton)ApplyButton!, compact ? 46f : medium ? 50f : 64f, 8f, compact ? 18 : 22);
        Size(_closeRules!, compact ? 36f : 46f, 8f, compact ? 15 : 18);

        static void Size(LightButton button, float tall, float padding, int font)
        {
            button.CustomMinimumSize = new Vector2(0f, tall);
            button.Padding = padding;
            button.AddThemeFontSizeOverride("font_size", font);
            button.Relight();
        }
    }
}
