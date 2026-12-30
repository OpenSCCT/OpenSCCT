using System.Linq;
using Godot;
using OpenScct.Server.Online;
using OpenScctGame.Hud;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

public partial class LobbyRoomScreen
{
    private Control? _settingsCanvas;
    private Label? _settingsRecordingNote;
    private BotLineupPanel? _bots;

    /// <summary>The customized bots of a preset that was loaded and is not applied yet.</summary>
    private BotLineup? _presetBots;

    public Button? BotsButton { get; private set; }

    private void OpenBots()
    {
        if (Session is not { CanControl: true, BotLineup: { } lineup } s || Parameters is null || IsInstanceValid(_bots)) return;
        _bots = new BotLineupPanel(new BotLineupModel(_presetBots ?? lineup, Parameters.Setup, Humans(HudSide.Spy), Humans(HudSide.Merc)), changed =>
        {
            s.SetBotLineup(changed);
            _presetBots = null;
            UpdateSettingsDraft();
        });
        AddChild(_bots);
    }

    private void OpenPlaylist()
    {
        if (Session is not { CanControl: true, Plan: not null } s || Parameters is not { } model) return;
        AddChild(new PlaylistPanel(model.Plan.Playlist, _mapCatalog ?? new OpenScct.Server.MapCatalog(), s.Maps, model.ModesOf, model.Setup.Mode, model.SetPlaylist));
    }

    /// <summary>A loaded preset is a draft like any other change here: Apply gives it to everyone.</summary>
    private void OpenPresets()
    {
        if (Session is not { CanControl: true } s || Parameters is not { } model) return;
        AddChild(new SessionPresetsPanel(new SessionPresetTarget(
            title => new SessionPreset(title, model.Setup, model.Plan, _presetBots ?? s.BotLineup ?? BotLineup.Empty, model.PlayersChosen),
            (preset, useMap, useBots) =>
            {
                SessionPlan plan = model.Plan;
                _presetBots = useBots && s.BotLineup is { } bots && !preset.Bots.Equals(bots) ? preset.Bots : null;
                model.Use(preset, useMap);
                if (s.Plan is null) model.LoadPlan(plan);
            },
            map => MenuSessions.Spoken(MapTitle(map)), model.IsInstalled) { About = "A loaded preset changes nothing for the others before you apply it. Passwords, addresses and accounts are never saved in one." }));
    }

    /// <summary>The host changed something here that the session does not have yet.</summary>
    private bool HasDraft(IOnlineLobbySession s) => s.CanControl && Parameters is { } model &&
        (model.Setup != s.Setup || (s.Plan is { } plan && plan != model.Plan) || _presetBots is not null);

    private int Humans(HudSide side) => Session!.Members.Count(player => !player.IsBot && player.Side == side);

    private void RefreshSettingsSummary()
    {
        RefreshLightRules();
    }

    private void RefreshRecordingControls()
    {
        if (Session is not { } session) return;
        string note = session.DemoRecordingStatus;
        foreach (Label? label in new[] { _recordingNote, _settingsRecordingNote })
            if (label is not null)
            {
                if (label.Text != note) label.Text = note;
                label.Visible = note.Length > 0;
            }
    }

    private void FitSettingsPanel()
    {
        FitLightRulesCanvas();
    }
}
