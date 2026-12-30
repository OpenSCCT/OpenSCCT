using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Server.Online;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

public partial class LobbyRoomScreen
{
    private PanelContainer? _settingsPanel;
    private Label? _draftStatus;
    private Button? _rulesButton, _configurationButton, _settingsOpener, _joinSpiesButton, _randomMapButton;
    private RandomMapDialog? _randomMapDialog;
    private Label? _settingsDraftNote;
    private Label? _recordingNote;
    private bool _draftConflict;
    private readonly Dictionary<Control, FocusModeEnum> _backgroundFocus = new();
    private readonly List<string> _activity = new();
    private int _shownActivity = -1;
    public Button? JoinMercButton { get; private set; }
    public Control? MatchSettingsPanel => _settingsPanel;

    private string MapTitle(string map) => _mapCatalog is { } maps ? MapTitles.Of(maps, map) : map;

    /// <summary>The setup's rules and the match settings panel that shows them.</summary>
    private void BuildParameters(IOnlineLobbySession session)
    {
        int? Stated(string map) => _mapCatalog?.GetCatalogEntry(map)?.StatedPlayers;

        // The session's slots keep following the map while they are what following gave.
        Parameters = new CreateSessionModel(session.Maps, session.MapSettings, session.Setup, Stated,
            playersChosen: session.Setup.MaxPlayers != CreateSessionModel.FollowedPlayers(Stated(session.Setup.Map)));
        Parameters.LoadPlan(session.Plan ?? NoPlan, session.IsHost ? KeptRules.FromText(OnlineSettings.Current.HostKeptRules) : null);
        _modelSetup = session.Setup;
        _modelPlan = session.Plan;
        if (_mapCatalog is not null) Parameters.MapFilter = MapPlaylists.FilterFor(_mapCatalog, SettingsStore.Current.ActiveMapPlaylist);
        Parameters.Changed += ShowAlternateButton; Parameters.Changed += UpdateSettingsDraft;
        BuildSettingsPanel();
    }

    private void BuildSettingsPanel()
    {
        _settingsPanel = new PanelContainer { Name = "MatchSettingsPanel", Visible = false, MouseFilter = MouseFilterEnum.Stop };
        BuildLightRules();
        var dim = new ColorRect { Name = "SettingsDim", Color = new Color(0, 0, 0, 0.8f), Visible = false };
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        _settingsPanel.VisibilityChanged += () =>
        {
            dim.Visible = _settingsPanel.Visible;
            if (!_settingsPanel.Visible)
            {
                foreach (var entry in _backgroundFocus)
                    if (IsInstanceValid(entry.Key)) entry.Key.FocusMode = entry.Value;
                _backgroundFocus.Clear();
                (_settingsOpener ?? _rulesButton)?.CallDeferred(Control.MethodName.GrabFocus);
            }
        };
        _settingsCanvas = new Control { Name = "SettingsCanvas", MouseFilter = MouseFilterEnum.Ignore,
            OversamplingWithScale = OversamplingWithScaleEnum.Enabled };
        AddChild(_settingsCanvas);
        _settingsCanvas.AddChild(_settingsPanel);
        FitSettingsPanel();
    }

    private void OpenMatchSettings() => OpenMatchSettings(configuration: false);

    /// <param name="configuration">Opens the host's Match Configuration instead of the maps.</param>
    private void OpenMatchSettings(bool configuration)
    {
        if (Session is null || _settingsPanel is null) return;
        configuration &= Session.CanControl;
        _settingsOpener = configuration ? _configurationButton : _rulesButton;
        if (!_settingsPanel.Visible)
            foreach (Control control in FindChildren("*", nameof(Control), true, false).OfType<Control>())
                if (control != _settingsPanel && !_settingsPanel.IsAncestorOf(control) && control.FocusMode != FocusModeEnum.None)
                {
                    _backgroundFocus[control] = control.FocusMode;
                    control.FocusMode = FocusModeEnum.None;
                }
        GetNode<Control>("SettingsDim").MoveToFront();
        _settingsCanvas!.MoveToFront();
        _settingsPanel.Visible = true;
        FitSettingsPanel();
        UpdateSettingsDraft();
        ApplyButton!.Visible = Session.CanControl;
        FocusLightRules(configuration);
    }

    private void UpdateSettingsDraft()
    {
        if (Session is not { } session || Parameters is null) return;
        RefreshSettingsSummary();
        bool dirty = HasDraft(session);
        if (_draftStatus is not null)
        {
            _draftStatus.Visible = dirty;
            _draftStatus.Text = _draftConflict ? "The match changed while you were editing. Review your changes before applying."
                : "Unapplied changes — open match settings to review.";
        }
        if (_settingsDraftNote is not null) _settingsDraftNote.Text = !session.CanControl ? "These are the host's current match settings."
            : dirty ? _draftConflict ? _draftStatus!.Text : "You have unapplied changes. Apply to update the match for everyone."
            : "Choose the map and rules, then apply your changes.";
        if (ApplyButton is not null) ApplyButton.Disabled = !dirty;
        if (_settingsPanel?.FindChild("DiscardSettings", true, false) is Button close) close.Text = dirty ? "Discard changes" : "Close";
    }

    private void DiscardSettings()
    {
        _draftConflict = false;
        _presetBots = null;
        if (Session is { } s && Parameters is { } model)
        {
            model.LoadPlan(s.Plan ?? NoPlan);
            model.Load(s.Setup);
        }

        _settingsPanel!.Visible = false;
        (_settingsOpener ?? _rulesButton)?.GrabFocus();
        Refresh();
    }

    private static bool CanRollMap(IOnlineLobbySession session) =>
        session.CanControl && !session.Launching && !session.PreparingBots && session.Maps.Count > 0;

    private void OpenRandomMap()
    {
        if (Session is not { } session || !CanRollMap(session) || IsInstanceValid(_randomMapDialog) ||
            _settingsPanel is { Visible: true }) return;

        _randomMapDialog = new RandomMapDialog(_mapCatalog, session.Maps, session.Setup.Map,
            SettingsStore.Current.ActiveMapPlaylist, _randomMapButton!, map =>
            {
                if (!CanRollMap(session) || string.Equals(map, session.Setup.Map, StringComparison.OrdinalIgnoreCase)) return;
                Parameters!.SelectMap(map);
                Apply();
            });
        AddChild(_randomMapDialog);
    }

    /// <summary>A side's equipment as this session allows it: by the player's level, unless the session unlocks everything.</summary>
    private GearMenuModel? EquipmentModel(IOnlineLobbySession session, int team) => GearMenuModel.ForLobby(team, session.Setup,
        SettingsStore.Current.Loadout, OpenScctGame.Online.AccountService.Get(GetTree()).Account?.Progress?.Level ?? 1, session.SidearmsUnrestricted);

    private void UpdateLoadout()
    {
        RefreshLight();
    }

    /// <summary>What the local player carries on a side under the match's rules.</summary>
    private string Carried(IOnlineLobbySession s, bool spy, string afterWeapon)
    {
        var model = EquipmentModel(s, spy ? 0 : 1);
        string equipment = model is null ? "Choose your equipment" : string.Join(", ", model.Gadgets.Take(model.Slots).Select(GearMenuModel.NameOf));
        if (!spy && model is not null) equipment = GearMenuModel.NameOf(model.ChosenWeapon) + afterWeapon + equipment;
        return equipment;
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            if (_settingsPanel is { Visible: true })
            {
                GetViewport().SetInputAsHandled();
                if (!CloseMoreRules()) RequestCloseSettings();
                return;
            }
        }
        LightKey(e);
    }

    private void RequestCloseSettings()
    {
        if (Session is { } s && HasDraft(s))
            ConfirmBox.Open(this, new ConfirmBox { Name = "DiscardMatchSettings", Question = "Discard unapplied match settings?", YesCaption = "Discard", NoCaption = "Keep editing", Yes = DiscardSettings });
        else DiscardSettings();
    }
}
