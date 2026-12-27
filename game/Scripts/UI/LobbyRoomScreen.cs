using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Project;
using OpenScct.Server.Online;
using OpenScctGame.Hud;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The online lobby as the original's Lobby Room page (Lobby_Create; spec/game/lobby-and-match-creation.md rules 11 to
/// 18; docs/MENUS.md): the Spies and Mercenaries lists ("Waiting for players" when empty) with each player's ready
/// state, ping and voice (speaking, and the local player's volume and mute for him, Reloaded's per-player control),
/// the spectators, "Switch Team", "Restrict Mic to Team", the Session Parameters (the Create Session rows: the host
/// edits them and applies, a client reads them and sees changed values blink), the chat box with Say and TeamSay and
/// its spam delay, kicking with "Do you want to kick" (and, beyond the original, Ban and Voice Ban with the same
/// question), and the page buttons: Leave, Options, Strategic Map (the selected map's floors) and Launch (host;
/// Cancel while the launch counts down) or Ready / Not Ready (client).
/// </summary>
public partial class LobbyRoomScreen : MenuPage
{
    /// <summary>What a server bot's row reads in the ready column.</summary>
    public const string BotText = "Bot";
    private readonly LobbyRoomModel _room = new();
    private Button? _mapFetchButton;
    private Label? _microphone;
    private RichTextLabel? _messages;
    private LineEdit? _chat;
    private Control? _confirm;
    private int _confirmKick = -1;
    private ConfirmAction _confirmAction;
    private int _shownMessages = -1;

    /// <summary>Reads the lines that came since the last look aloud, except the player's own.</summary>
    private void SpeakNew(IOnlineLobbySession session, IReadOnlyList<LobbyMessage> messages)
    {
        if (_shownMessages < 0 || !Options.AccessibilityView.Current.SpeakChat) return;
        string? own = session.Players.FirstOrDefault(p => p.IsLocal)?.Name;
        foreach (LobbyMessage m in messages.Skip(_shownMessages))
            if (m.Sender is { } sender && sender != own) Chat.ChatSpeech.Speak(Chat.ChatWords.Of(sender, m.Text, m.TeamOnly));
    }
    private double _countdownEnd;
    private float _lastCountdown;
    private LobbySetup? _modelSetup;
    private OpenScct.Server.MapCatalog? _mapCatalog;

    /// <summary>What the Yes of the confirmation does.</summary>
    private enum ConfirmAction
    {
        Kick,
        Ban,
        VoiceBan,
        VoiceUnban,
    }

    private sealed class PlayerRow
    {
        /// <summary>The whole row (its background and, inside, the columns).</summary>
        public required PanelContainer Line { get; init; }

        public required Label Name { get; init; }

        /// <summary>The dim line under the name: mic to team, voice banned, the map check's note.</summary>
        public required Label Note { get; init; }

        public required RankBadge Rank { get; init; }

        public required Label Ready { get; init; }

        public required Label Ping { get; init; }

        public HSlider? Volume { get; init; }

        public CheckBox? Mute { get; init; }

        public string PlayerName { get; set; } = string.Empty;
    }

    public IOnlineLobbySession? Session { get; set; }

    /// <summary>The Session Parameters rows' rules (the host edits through them).</summary>
    public CreateSessionModel? Parameters { get; private set; }

    public SessionRowsView? ParameterRows { get; private set; }

    /// <summary>The selected map's picture in Session Parameters.</summary>
    public MapThumb? MapPicture { get; private set; }

    /// <summary>Launch / Cancel (host) or Ready / Not Ready (client).</summary>
    public Button? MainButton { get; private set; }

    /// <summary>Public-server players and admins retain a Ready button alongside their launch action.</summary>
    public Button? StartButton { get; private set; }

    public Button? LeaveButton { get; private set; }
    public Button? HelpButton { get; private set; }
    internal ProjectLinkActions? HelpActions { get; init; }

    public Button? SwitchTeamButton { get; private set; }

    public Button? SpectateButton { get; private set; }

    public Button? ApplyButton { get; private set; }

    public CheckBox? TeamVoiceOnlyBox { get; private set; }

    /// <summary>"Alternate": the Alternate Mode page, shown while the setup (or the host's edit) has it on.</summary>
    public Button? AlternateButton { get; private set; }

    private AlternateModePanel? _alternate;

    /// <summary>"Briefing": the setup's map and mode briefing for the local player's side (GUI.Briefing, BriefingDeux).</summary>
    public Button? BriefingButton { get; private set; }

    /// <summary>OpenSCCT's own: opens the Armoury over the lobby to change cosmetics.</summary>
    public Button? ArmouryButton { get; private set; }

    private void OpenBriefing()
    {
        if (Session is not { } s || FindChild("Briefing", recursive: false, owned: false) is not null)
        {
            return;
        }

        // A spectator reads the mercs' words, as the original's pages do for any team but the spies.
        bool spy = Local()?.Side == HudSide.Spy;
        string map = s.Setup.Map;
        BriefingPages pages = BriefingPages.For(s.MapSettings(map), s.Setup.Mode, spy);
        string about = MenuSessions.Spoken(MapTitle(map)) + ", " + CreateSessionModel.ModeName(s.Setup.Mode);
        AddChild(new LightBriefing(pages, Local()?.Side, about, MapImages.Loading(_mapCatalog, map, merc: !spy, seed: 0), MapImages.Briefing(_mapCatalog, map), PlaceMarks(map)));
    }

    /// <summary>The room a place number takes on the plan, as a share of its width and height (two digits at the
    /// briefing's font size).</summary>
    private const float MarkWidth = 0.06f, MarkHeight = 0.045f;

    /// <summary>The map's numbered places on its briefing plan, when the plan was drawn through the snapshot camera.</summary>
    private List<BriefingMark> PlaceMarks(string map)
    {
        var marks = new List<BriefingMark>();
        if (MapImages.Entry(_mapCatalog, map) is not { BriefingThroughSnapshot: true, Folder: { } folder } entry || entry.Places.Count == 0)
        {
            return marks;
        }

        StrategicMapData strategic = StrategicMapData.Load(folder);
        foreach (OpenScct.Content.Maps.MapPlace place in entry.Places)
        {
            if (strategic.Project(new StrategicMapPoint(place.At.X, place.At.Y, place.At.Z)) is { } uv && uv.U is >= 0f and <= 1f && uv.V is >= 0f and <= 1f)
            {
                // Places on different floors can land on the same spot of the plan: such numbers stack downwards.
                float v = uv.V;
                while (v + MarkHeight <= 1f && marks.Any(m => Math.Abs(m.U - uv.U) < MarkWidth && Math.Abs(m.V - v) < MarkHeight))
                {
                    v += MarkHeight;
                }

                marks.Add(new BriefingMark(uv.U, v, place.Number));
            }
        }

        return marks;
    }

    /// <summary>"Equipment" (Lobby_Create's Button3, which opens Edit_Profile): the gear picker for the local player's side.</summary>
    public Button? EquipmentButton { get; private set; }

    /// <summary>
    /// The gear picker over the lobby, for the side the local player is on and the setup's gadget rules; OK saves the
    /// choice, which the server takes when the round spawns the player (spec/additions/gear-change.md).
    /// </summary>
    [OpenScct.Provenance.PortOf("uc:GUI.Lobby_Create:ButtonClick", Spec = "spec/game/lobby-and-match-creation.md#front-end-pages")]
    private void OpenEquipment()
    {
        if (Session is not { } s || FindChild("GearMenu", recursive: false, owned: false) is not null)
        {
            return;
        }

        int team = Local()?.Side switch
        {
            HudSide.Spy => 0,
            HudSide.Merc => 1,
            _ => -1,
        };
        var gear = new GearMenu(EquipmentModel(s, team))
        {
            OwnKeys = true, CanSwitchTeam = SwitchTeamButton is { Disabled: false },
            TeamModelSource = () => EquipmentModel(s, Local()?.Side == HudSide.Spy ? 0 : Local()?.Side == HudSide.Merc ? 1 : -1),
        };
        gear.TeamSwapRequested += () =>
        {
            if (SwitchTeamButton is not { Disabled: false }) return;
            SwitchTeam();
        };
        gear.Applied += m =>
        {
            GameSettings settings = SettingsStore.Current;
            m.SaveTo(settings.Loadout);
            SettingsStore.Save(settings);
            gear.QueueFree();
            UpdateLoadout();
        };
        gear.Closed += gear.QueueFree;
        AddChild(gear);
    }

    private void ShowAlternateButton()
    {
        if (AlternateButton is not null && Session is { } s && Parameters is not null)
        {
            AlternateButton.Visible = s.CanControl || s.Setup.Alternate.On;
            AlternateButton.Disabled = !Parameters.Setup.Alternate.On;
        }
    }

    private void OpenAlternate()
    {
        if (Session is not { } s || Parameters is null || IsInstanceValid(_alternate))
        {
            return;
        }

        bool edit = s.CanControl;
        _alternate = new AlternateModePanel(edit ? Parameters.Setup.Alternate : s.Setup.Alternate, edit, rules =>
        {
            Parameters.SetAlternate(rules);
        });
        AddChild(_alternate);
    }

    public override void _Ready()
    {
        Name = "LobbyRoom";
        BuildLightRoom();
        Session!.Changed += Refresh;
        Refresh();
    }

    public override void _ExitTree()
    {
        if (Session is not null)
        {
            Session.Changed -= Refresh;
        }

        if (Parameters is not null)
        {
            Parameters.Changed -= ShowMapPicture;
            Parameters.Changed -= ShowAlternateButton;
            Parameters.Changed -= UpdateSettingsDraft;
        }
        if (ParameterRows is not null) ParameterRows.PendingEditsChanged -= UpdateSettingsDraft;
    }

    private void ShowMapPicture()
    {
        if (MapPicture is null || Parameters is null)
        {
            return;
        }

        string map = Session?.Setup.Map ?? Parameters.Setup.Map;
        MapPicture.SetMap(MapImages.Preview(_mapCatalog, map), _mapCatalog is { } maps ? MapTitles.Of(maps, map) : map);
    }

    private void PressMapFetch()
    {
        if (Session?.MapFetch is not { } fetch)
        {
            return;
        }

        if (fetch.Running)
        {
            Session.CancelMapFetch();
        }
        else if (fetch.CanStart)
        {
            Session.StartMapFetch();
        }
    }

    private void SwitchTeam()
    {
        if (Session is null)
        {
            return;
        }

        OnlineLobbyPlayer? local = Local();
        Session.SetSide(local?.Side == HudSide.Spy ? HudSide.Merc : HudSide.Spy);
    }

    private void PressMain()
    {
        if (Session is not { } s)
        {
            return;
        }

        if (s.IsHost)
        {
            s.Start(GetTree());
        }
        else
        {
            s.SetReady(!(Local()?.Ready ?? false));
        }
    }

    private void Apply()
    {
        if (Session is { CanControl: true } s && Parameters is not null)
        {
            ParameterRows!.CommitEdits();
            int humans = s.Members.Count(player => !player.IsBot && player.Side is not null);
            var setup = Parameters.Setup with { MaxPlayers = Math.Max(Parameters.Setup.MaxPlayers, humans) };
            // Mirror the server's no-eviction clamp so the accepted capacity does not look like an uncommitted draft.
            if (setup != Parameters.Setup) Parameters.Load(setup);
            s.ApplySetup(setup);
            if (_settingsPanel is not null) _settingsPanel.Visible = false;
        }
    }

    private void SendChat(bool teamOnly)
    {
        if (Session is not { } s || _chat is not { Text.Length: > 0 } chat)
        {
            return;
        }

        if (!_room.TrySendChat(Time.GetTicksMsec() / 1000.0))
        {
            _messages?.AppendText(Dim(LobbyRoomModel.SpamText) + "\n");
            return;
        }

        if (teamOnly && Local()?.Side is null)
        {
            _messages?.AppendText(Dim("Join a team before sending team chat.") + "\n");
            return;
        }
        s.Chat(chat.Text, teamOnly);
        chat.Text = string.Empty;
    }

    /// <summary>
    /// OpenSCCT's own: the Armoury over the lobby. Picks are saved as from the main menu; on Back the saved looks go to
    /// the server, which keeps what the player unlocks and puts them on from the next round.
    /// </summary>
    private void OpenArmoury()
    {
        if (FindChild("Armoury", recursive: false, owned: false) is not null)
        {
            return;
        }

        ArmouryScreen? armoury = null;
        armoury = new ArmouryScreen
        {
            Closed = () =>
            {
                Session?.SendLook();
                armoury?.QueueFree();
            },
        };
        AddChild(armoury);
    }

    private void OpenOptions()
    {
        var options = new OptionsMenu { Overlay = true };
        options.Closed += options.QueueFree;
        AddChild(options);
    }

    /// <summary>
    /// An OpenSCCT addition: the selected map's strategic map (floors, Up and Down, the legend) over the lobby, without
    /// markers (spec/hud/strategic-map.md).
    /// </summary>
    private void OpenStrategicMap()
    {
        string map = Parameters?.Setup.Map ?? string.Empty;
        string? folder = string.IsNullOrEmpty(map) ? null : OpenScctGame.Render.MapBuilder.FindMapFolder(map);
        var page = new StrategicMapScreen(StrategicMapData.Load(folder)) { OwnKeys = true, About = MenuSessions.Spoken(MapTitle(map)) };
        page.Closed += page.QueueFree;
        AddChild(page);
    }

    private void AskKick(int id, string name, ConfirmAction action = ConfirmAction.Kick)
    {
        if (Session is not { CanModerate: true }) return;
        _confirmKick = id;
        _confirmAction = action;
        string question = action switch
        {
            ConfirmAction.Ban => "Do you want to ban " + name + " from this server?",
            ConfirmAction.VoiceBan => "Do you want to ban " + name + " from voice chat?",
            ConfirmAction.VoiceUnban => "Do you want to let " + name + " use voice chat again?",
            _ => "Do you want to kick " + name + "?",
        };
        AskLight(question);
    }

    private void ConfirmKick(bool yes)
    {
        if (yes && _confirmKick >= 0 && Session is { CanModerate: true })
        {
            switch (_confirmAction)
            {
                case ConfirmAction.Ban:
                    Session?.Ban(_confirmKick);
                    break;
                case ConfirmAction.VoiceBan or ConfirmAction.VoiceUnban:
                    Session?.SetVoiceBanned(_confirmKick, _confirmAction == ConfirmAction.VoiceBan);
                    break;
                default:
                    Session?.Kick(_confirmKick);
                    break;
            }
        }

        _confirmKick = -1;
    }

    /// <summary>
    /// Reloaded's join notification (rl:qol.lobby, rl:audio.join): a sound when a person (not a bot) comes into the
    /// lobby after the page opened.
    /// </summary>
    private void NoteJoins(IOnlineLobbySession s)
    {
        bool first = _seenMembers is null;
        _seenMembers ??= new HashSet<int>();
        bool joined = false;
        foreach (OnlineLobbyPlayer p in s.Members)
        {
            if (_seenMembers.Add(p.Id) && !first && !p.IsLocal && !p.IsBot)
            {
                joined = true;
            }
        }

        if (joined)
        {
            OpenScctGame.Audio.FrontEndAudio.Get(GetTree()).PlayJoin();
        }
    }

    private HashSet<int>? _seenMembers;

    private OnlineLobbyPlayer? Local()
    {
        if (Session is null)
        {
            return null;
        }

        foreach (OnlineLobbyPlayer p in Session.Members)
        {
            if (p.IsLocal)
            {
                return p;
            }
        }

        return null;
    }

    /// <summary>Redraws the lists, the parameters and the buttons from the session.</summary>
    public void Refresh()
    {
        RefreshLight();
    }

    /// <summary>
    /// The setup and its rules after a change: the host's edits stay until applied, the others follow the server.
    /// </summary>
    private void FollowSetup(IOnlineLobbySession s)
    {
        bool control = s.CanControl;
        if (_modelSetup is { } previous && previous != s.Setup)
        {
            string notice = LobbyPresentation.ChangeNotice(previous, s.Setup, MapTitle(s.Setup.Map));
            if (notice.Length > 0) _activity.Add(notice);
        }
        if (_modelSetup != s.Setup)
        {
            _draftConflict = control && Parameters!.Setup != _modelSetup && Parameters.Setup != s.Setup;
            // A client always shows the server's values; the host keeps his edits until he applies them.
            if (!control || Parameters!.Setup == _modelSetup)
            {
                Parameters!.Load(s.Setup);
            }

            _modelSetup = s.Setup;
        }

        ParameterRows!.Editable = control;
        // Losing control must show live settings even when the server's setup has not changed.
        if (!control && Parameters!.Setup != s.Setup) Parameters.Load(s.Setup);
        ApplyButton!.Visible = control;
        if (!control && _confirm is { Visible: true }) ConfirmKick(false);

        ShowAlternateButton();
        if (!control && IsInstanceValid(_alternate))
        {
            _alternate!.ShowRules(s.Setup.Alternate);
        }
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_settingsPanel is { Visible: true }) FitSettingsPanel();
        RefreshRecordingControls();
        ProcessLight();
    }

    /// <summary>The countdown between the server's updates.</summary>
    private int SecondsLeft(IOnlineLobbySession s)
    {
        double now = Time.GetTicksMsec() / 1000.0;
        if (Math.Abs(s.Countdown - _lastCountdown) > 0.05f)
        {
            _lastCountdown = s.Countdown;
            _countdownEnd = now + s.Countdown;
        }

        return (int)Math.Ceiling(Math.Max(0, _countdownEnd - now));
    }

    /// <summary>Chat text with its BBCode brackets made literal (a player can type "[b]").</summary>
    private static string Escape(string text) => text.Replace("[", "[lb]", StringComparison.Ordinal);

    private string Dim(string text) => "[color=#" + (UiLight.Dim).ToHtml(true) + "]" + Escape(text) + "[/color]";

    private static string HostName(IOnlineLobbySession s)
    {
        foreach (OnlineLobbyPlayer p in s.Members)
        {
            if (p.IsHost)
            {
                return p.Name;
            }
        }

        return "a dedicated server";
    }

    /// <summary>The row of a player by name (tests and the menu pilot).</summary>
    public Control? PlayerLine(string playerName)
    {
        return LightLine(playerName);
    }
}
