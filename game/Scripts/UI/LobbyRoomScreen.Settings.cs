using System;
using System.Linq;
using Godot;
using OpenScctGame.Hud;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

public partial class LobbyRoomScreen
{
    private Control? _settingsCanvas;
    private Label? _settingsRecordingNote;
    private BotLineupPanel? _bots;

    public TabContainer? SettingsTabs { get; private set; }

    public Button? BotsButton { get; private set; }

    private void OpenBots()
    {
        if (Session is not { CanControl: true, BotLineup: { } lineup } s || Parameters is null || IsInstanceValid(_bots)) return;
        _bots = new BotLineupPanel(new BotLineupModel(lineup, Parameters.Setup, Humans(HudSide.Spy), Humans(HudSide.Merc)), s.SetBotLineup);
        AddChild(_bots);
    }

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

    private void FocusSettingsMap()
    {
    }
}
