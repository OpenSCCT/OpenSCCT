using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Net.Cosmetics;
using OpenScctGame.Hud;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>
/// The Lobby Room of the "In the light" look (docs/MENUS.md): both sides with a row for each player, the map with what the
/// player's side has to do on it, the chat, and one line that says what the lobby waits for beside the large button. A
/// player's row opens the voice volume and the host's actions in the chat's place. The session, its rules and the match
/// settings are the Lobby Room's own.
/// </summary>
public partial class LobbyRoomScreen
{
    private enum SideView { Chat, Player, Watching }

    private bool _padInUse, _teamChat;
    private PlayRowSize? _lightSize;
    private SideView _view;
    private int _chosenPlayer = -1;
    private string? _backdropMap;
    private (string Map, EGameMode Mode, int Kills, HudSide? Side)? _jobOf;
    private Control? _lastFocus;
    private ConfirmBox? _question;

    private LightBackdrop? _backdrop;
    private Control? _ground;
    private VBoxContainer? _lightMain, _titles, _lightLeft, _statusColumn, _chatView, _playerView, _watchView, _jobText, _watchers, _actions;
    private HBoxContainer? _head, _headButtons, _middle, _sides, _job, _bottom, _gear;
    private Control? _sidesRoom, _sideRoom;
    private PanelContainer? _footer, _sidePanel;
    private MarginContainer? _jobMargin;
    private Label? _heading, _subtitle, _statusLine, _jobTitle, _jobWords, _mapCaption, _playerName, _playerNote;
    private TextureRect? _mapImage;
    private LightButton? _pickMap, _strategic, _options, _closePlayer, _closeWatchers, _watchList;
    private LightChoices? _channel;
    private LightValueRow? _voiceRow, _lastMatch, _muteRow, _kickRow, _banRow, _voiceBanRow;
    private LightStepper? _volume;
    private ProgressBar? _fetchBar;
    private LightTeam? _spyTeam, _mercTeam;
    private readonly Dictionary<int, LightLobbyRow> _lightRows = [];
    private readonly List<(Label Cap, string Keyboard, string Pad, Label Text)> _keys = [];

    /// <summary>A side's column: its name, who is on it, and the way in.</summary>
    private sealed record LightTeam(VBoxContainer Column, Label Title, Label Count, Label Nobody, LightScroll Scroll, VBoxContainer Rows, LightButton Join);

    private void BuildLightRoom()
    {
        IOnlineLobbySession session = Session ?? throw new InvalidOperationException("A lobby session is required.");
        _mapCatalog = GetTree().Root.GetNodeOrNull<OnlineService>(OnlineService.NodeName)?.Catalog.Maps;
        BuildCanvas(responsive: true);
        _ground = new Control { Name = "Ground", MouseFilter = MouseFilterEnum.Ignore };
        _ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(_ground);
        // The panels need an even ground from edge to edge.
        var shade = new ColorRect { Name = "Shade", Color = UiLight.Ink with { A = 0.6f }, MouseFilter = MouseFilterEnum.Ignore };
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PageCanvas.AddChild(shade);
        _lightMain = new VBoxContainer { Name = "Main", AnchorRight = 1f, AnchorBottom = 1f };
        PageCanvas.AddChild(_lightMain);
        BuildLightHead();
        _middle = new HBoxContainer { Name = "Middle", SizeFlagsVertical = SizeFlags.ExpandFill };
        _lightMain.AddChild(_middle);
        _lightLeft = new VBoxContainer { Name = "Left", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _middle.AddChild(_lightLeft);
        BuildSides(session);
        BuildJob();
        BuildSidePanel(session);
        BuildBottom(session);
        BuildLightFooter(session);
        BuildParameters(session);
        FitLight();
        RefreshLight();
        (MainButton!.Disabled && JoinMercButton is { Disabled: false } ? JoinMercButton : MainButton).GrabFocus();
    }

    private void BuildLightHead()
    {
        _head = new HBoxContainer { Name = "Head" };
        _head.AddThemeConstantOverride("separation", 16);
        _lightMain!.AddChild(_head);
        _titles = new VBoxContainer { Name = "Titles", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _titles.AddThemeConstantOverride("separation", -2);
        _head.AddChild(_titles);
        _heading = UiLight.Trimmed(UiLight.Label("Heading", string.Empty, 50, UiLight.Text, UiLight.Wide));
        _subtitle = UiLight.Trimmed(UiLight.Label("Subtitle", string.Empty, 19, UiLight.Note));
        _draftStatus = UiLight.Trimmed(UiLight.Label("DraftStatus", string.Empty, 17, UiLight.Text, UiLight.Semi));
        _draftStatus.Visible = false;
        _titles.AddChild(_heading);
        _titles.AddChild(_subtitle);
        _titles.AddChild(_draftStatus);
        _headButtons = new HBoxContainer { Name = "HeadButtons" };
        _headButtons.AddThemeConstantOverride("separation", 8);
        _head.AddChild(_headButtons);
        BriefingButton = Head("Briefing", "Briefing", OpenBriefing);
        _strategic = Head("StrategicMap", "Strategic map", OpenStrategicMap);
        _randomMapButton = Head("RandomMap", "Random map", OpenRandomMap);
        _rulesButton = Head("MatchSettings", "Match rules", OpenMatchSettings);
        _configurationButton = Head("MatchConfiguration", "Match Configuration", () => OpenMatchSettings(configuration: true));

        LightButton Head(string name, string text, Action pressed)
        {
            var button = new LightButton(name, pressed, UiLight.Line) { Text = text, SizeFlagsVertical = SizeFlags.ShrinkBegin };
            _headButtons!.AddChild(button);
            return button;
        }
    }

    // ---- the sides --------------------------------------------------------------------------------------------------

    private void BuildSides(IOnlineLobbySession session)
    {
        // A plain control takes no size from its content, so the lists follow the window down again.
        _sidesRoom = new Control { Name = "Sides", SizeFlagsVertical = SizeFlags.ExpandFill, ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
        _lightLeft!.AddChild(_sidesRoom);
        _sides = new HBoxContainer { Name = "Columns" };
        _sidesRoom.AddChild(_sides);
        _spyTeam = Team("Spies", "Spies", UiLight.Spy, "JoinSpies", "Join the spies", HudSide.Spy);
        _mercTeam = Team("Mercs", "Mercenaries", UiLight.Merc, "JoinMercs", "Join the mercenaries", HudSide.Merc);
        _joinSpiesButton = _spyTeam.Join;
        JoinMercButton = _mercTeam.Join;
        _gear = new HBoxContainer { Name = "Gear" };
        _gear.AddThemeConstantOverride("separation", 6);
        EquipmentButton = new LightButton("Equipment", OpenEquipment, UiLight.Line) { Text = "Change loadout", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.6f };
        ArmouryButton = new LightButton("Armoury", OpenArmoury, UiLight.Line) { Text = "Armoury", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _gear.AddChild(EquipmentButton);
        _gear.AddChild(ArmouryButton);
        _spyTeam.Column.AddChild(_gear);

        LightTeam Team(string name, string title, Color colour, string joinName, string join, HudSide side)
        {
            var column = new VBoxContainer { Name = name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 6);
            _sides!.AddChild(column);
            var top = new HBoxContainer { Name = "Top" };
            column.AddChild(top);
            Label heading = UiLight.Trimmed(UiLight.Label("Heading", title, 38, colour, UiLight.Bold));
            Label count = UiLight.Label("Count", string.Empty, 17, UiLight.Note);
            count.SizeFlagsVertical = SizeFlags.ShrinkEnd;
            top.AddChild(heading);
            top.AddChild(count);
            Label nobody = UiLight.Trimmed(UiLight.Label("Waiting", string.Empty, 17, UiLight.Dim));
            column.AddChild(nobody);
            var rows = new VBoxContainer { Name = "Players", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            rows.AddThemeConstantOverride("separation", 6);
            // As tall as its rows while there is room, so the button stands right under the last one.
            var scroll = new LightScroll(name + "Scroll", rows) { SizeFlagsVertical = SizeFlags.Fill };
            column.AddChild(scroll);
            var button = new LightButton(joinName, () => session.SetSide(side), UiLight.Ink with { A = 0.7f }) { Text = join };
            column.AddChild(button);
            return new LightTeam(column, heading, count, nobody, scroll, rows, button);
        }
    }

    private LightLobbyRow LightRowFor(OnlineLobbyPlayer p)
    {
        if (_lightRows.TryGetValue(p.Id, out LightLobbyRow? row)) return row;
        int id = p.Id;
        row = new LightLobbyRow("Player" + id.ToString(CultureInfo.InvariantCulture), () => PressPlayer(id), p.IsLocal);
        _lightRows[id] = row;
        FitRow(row);
        return row;
    }

    /// <summary>A player's row leads to what can be done there: the own one to the loadout, a bot's to the bots.</summary>
    private void PressPlayer(int id)
    {
        if (Session?.Members.FirstOrDefault(m => m.Id == id) is not { } p) return;
        if (p.IsLocal)
        {
            if (EquipmentButton is { Disabled: false }) OpenEquipment();
        }
        else if (p.IsBot) OpenBots();
        else ShowSide(SideView.Player, id);
    }

    private Control? LightLine(string playerName) =>
        Session?.Members.FirstOrDefault(m => m.Name == playerName) is { } p ? _lightRows.GetValueOrDefault(p.Id) : null;

    private LobbyRowText RowText(IOnlineLobbySession s, OnlineLobbyPlayer p)
    {
        var details = new List<string>();
        if (p.IsBot) details.Add("Bot");
        else if (p.IsLocal && p.Side is { } side) details.Add(Carried(s, side == HudSide.Spy, ", "));
        else if (p.PingMs > 0) details.Add(string.Create(CultureInfo.InvariantCulture, $"{p.PingMs} ms"));
        if (p.IsVerified && !p.IsLocal) details.Add("signed in");
        if (p.MapNote.Length > 0) details.Insert(0, p.MapNote);
        if (p.VoiceBanned) details.Insert(0, "banned from voice");
        else if (p.TeamVoiceOnly) details.Add("talks to the side only");
        string detail = string.Join(", ", details);
        if (detail.Length > 0) detail = char.ToUpperInvariant(detail[0]) + detail[1..];
        string state = p.Side is null || p.IsBot ? string.Empty : p.IsHost ? "Host" : p.Ready ? "Ready" : "Not ready";
        PlayerRank rank = PlayerRank.Unpack(p.Rank);
        return new LobbyRowText(rank.Tag, p.Name + (p.IsLocal ? " (you)" : string.Empty), detail, state, p.IsHost || p.Ready, s.Speaking(p.Name));
    }

    // ---- the map ----------------------------------------------------------------------------------------------------

    private void BuildJob()
    {
        var panel = new PanelContainer { Name = "Job" };
        panel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Panel));
        _lightLeft!.AddChild(panel);
        _job = new HBoxContainer { Name = "JobLine" };
        _job.AddThemeConstantOverride("separation", 0);
        panel.AddChild(_job);
        _pickMap = new LightButton("SelectMap", () =>
        {
            if (Session is not { CanControl: true })
            {
                OpenBriefing();
                return;
            }

            OpenMatchSettings();
        }, UiLight.Slate);
        _mapImage = new TextureRect
        {
            Name = "Picture",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _mapImage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, 4);
        _pickMap.AddChild(_mapImage);
        _mapCaption = UiLight.Label("Caption", string.Empty, 17, UiLight.Text, UiLight.Semi);
        _mapCaption.HorizontalAlignment = HorizontalAlignment.Center;
        _mapCaption.AnchorTop = _mapCaption.AnchorBottom = _mapCaption.AnchorRight = 1f;
        (_mapCaption.OffsetLeft, _mapCaption.OffsetRight, _mapCaption.OffsetBottom) = (4f, -4f, -4f);
        _mapCaption.GrowVertical = GrowDirection.Begin;
        _pickMap.AddChild(_mapCaption);
        _pickMap.Relit = lit =>
        {
            _mapCaption.AddThemeColorOverride("font_color", lit ? UiLight.Ink : UiLight.Text);
            _mapCaption.AddThemeStyleboxOverride("normal", UiLight.Fill(lit ? UiLight.Paper : UiLight.Bar, 4f, 4f));
        };
        _pickMap.Relight();
        _job.AddChild(_pickMap);
        _jobMargin = new MarginContainer { Name = "Margin", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _job.AddChild(_jobMargin);
        _jobText = new VBoxContainer { Name = "Text", Alignment = BoxContainer.AlignmentMode.Center };
        _jobText.AddThemeConstantOverride("separation", 4);
        _jobMargin.AddChild(_jobText);
        _jobTitle = UiLight.Trimmed(UiLight.Label("JobTitle", string.Empty, 24, UiLight.Text, UiLight.Bold));
        _jobWords = UiLight.Label("Objective", string.Empty, 19, UiLight.Note);
        _jobWords.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _jobWords.TextOverrunBehavior = TextServer.OverrunBehavior.TrimWordEllipsis;
        _jobText.AddChild(_jobTitle);
        _jobText.AddChild(_jobWords);
        _lastMatch = new LightValueRow("LastGameScoreboard", OpenLastGame) { Visible = false };
        _jobText.AddChild(_lastMatch);
    }

    /// <summary>The map's words for the player's side. The Briefing has them in full with the plan.</summary>
    private void ShowJob(IOnlineLobbySession s, HudSide? side)
    {
        (string, EGameMode, int, HudSide?) now = (s.Setup.Map, s.Setup.Mode, s.Setup.ScoreLimit, side);
        if (_jobOf != now)
        {
            _jobOf = now;
            // The map only has the words of the team Deathmatch for a free-for-all.
            bool mapWords = side is not null && s.Setup.Mode != EGameMode.GM_MercDeathMatch;
            string words = !mapWords ? string.Empty : BriefingPages.For(s.MapSettings(s.Setup.Map), s.Setup.Mode, side == HudSide.Spy).Objective;
            _jobTitle!.Text = side is null ? "What this match is about" : "Your job on this map";
            _jobWords!.Text = words.Length > 0 ? words.Replace('\n', ' ') : LobbyPresentation.Objective(s.Setup);
            _jobWords.TooltipText = _jobWords.Text;
        }

        _mapCaption!.Text = s.CanControl ? "Change map" : "Briefing";
        _pickMap!.AccessibilityName = _mapCaption.Text;
        if (_backdropMap == s.Setup.Map) return;
        _backdropMap = s.Setup.Map;
        _mapImage!.Texture = MapImages.Wide(_mapCatalog, s.Setup.Map);
        _backdrop?.QueueFree();
        _backdrop = new LightBackdrop(MapImages.Loading(_mapCatalog, s.Setup.Map, merc: false, seed: 0));
        _ground!.AddChild(_backdrop);
    }

    // ---- the chat, a player, who watches ----------------------------------------------------------------------------

    private void BuildSidePanel(IOnlineLobbySession session)
    {
        _sidePanel = new PanelContainer { Name = "Side" };
        _sidePanel.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Panel));
        _middle!.AddChild(_sidePanel);
        _sideRoom = new MarginContainer { Name = "Margin" };
        _sidePanel.AddChild(_sideRoom);

        _chatView = View("Chat");
        _channel = new LightChoices("Channel", at =>
        {
            _teamChat = at == 1;
            RefreshLight();
        });
        _chatView.AddChild(_channel);
        _messages = new RichTextLabel { Name = "Messages", SizeFlagsVertical = SizeFlags.ExpandFill, ScrollFollowing = true, BbcodeEnabled = true, CustomMinimumSize = new Vector2(0f, 60f) };
        if (UiLight.Regular is { } font) _messages.AddThemeFontOverride("normal_font", font);
        _messages.AddThemeColorOverride("default_color", UiLight.Text);
        _messages.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        UiLight.StyleBar(_messages.GetVScrollBar());
        _chatView.AddChild(_messages);
        _chat = new LineEdit { Name = "ChatLine", MaxLength = 100, KeepEditingOnTextSubmit = true };
        UiLight.StyleField(_chat);
        _chat.TextSubmitted += _ => SendChat(_teamChat);
        _chatView.AddChild(_chat);
        _voiceRow = new LightValueRow("TeamVoiceOnly", () => session.SetTeamVoiceOnly(!session.TeamVoiceOnly));
        _chatView.AddChild(_voiceRow);
        _microphone = UiLight.Label("Microphone", string.Empty, 14, UiLight.Dim);
        _microphone.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _chatView.AddChild(_microphone);

        _playerView = View("PlayerActions");
        _playerName = UiLight.Label("PlayerName", string.Empty, 24, UiLight.Text, UiLight.Bold);
        _playerNote = UiLight.Label("PlayerNote", string.Empty, 16, UiLight.Note);
        _playerName.AutowrapMode = _playerNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _playerName.MaxLinesVisible = 2;
        _playerName.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        // A low window scrolls the actions, not the page.
        _actions = new VBoxContainer { Name = "Actions", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _actions.AddThemeConstantOverride("separation", 8);
        _playerView.AddChild(new LightScroll("ActionsScroll", _actions));
        _actions.AddChild(_playerName);
        _actions.AddChild(_playerNote);
        _volume = new LightStepper("Volume", by =>
        {
            if (Chosen() is { } p) session.SetVoiceVolume(p.Name, LobbyWords.StepVolume(session.VoiceVolume(p.Name), by));
            ShowPlayer(session);
        });
        _actions.AddChild(_volume);
        _muteRow = Action("Mute", () =>
        {
            if (Chosen() is { } p) session.SetVoiceMuted(p.Name, !session.VoiceMuted(p.Name));
            ShowPlayer(session);
        });
        _kickRow = Action("Kick", () => Ask(ConfirmAction.Kick));
        _banRow = Action("Ban", () => Ask(ConfirmAction.Ban));
        _voiceBanRow = Action("VoiceBan", () => Ask(Chosen() is { VoiceBanned: true } ? ConfirmAction.VoiceUnban : ConfirmAction.VoiceBan));
        _closePlayer = new LightButton("ClosePlayer", CloseSide, UiLight.Line) { Text = "Back to chat" };
        _playerView.AddChild(_closePlayer);

        _watchView = View("Watchers");
        _watchView.AddChild(UiLight.Label("Heading", "Watching", 24, UiLight.Text, UiLight.Bold));
        _watchers = new VBoxContainer { Name = "Spectators", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _watchers.AddThemeConstantOverride("separation", 6);
        _watchView.AddChild(new LightScroll("WatchersScroll", _watchers));
        _closeWatchers = new LightButton("CloseWatchers", CloseSide, UiLight.Line) { Text = "Back to chat" };
        _watchView.AddChild(_closeWatchers);

        VBoxContainer View(string name)
        {
            var view = new VBoxContainer { Name = name, Visible = name == "Chat" };
            view.AddThemeConstantOverride("separation", 8);
            _sideRoom!.AddChild(view);
            return view;
        }

        LightValueRow Action(string name, Action pressed)
        {
            var row = new LightValueRow(name, pressed);
            _actions!.AddChild(row);
            return row;
        }

        void Ask(ConfirmAction action)
        {
            if (Chosen() is { } p) AskKick(p.Id, p.Name, action);
        }
    }

    private OnlineLobbyPlayer? Chosen() => Session?.Members.FirstOrDefault(m => m.Id == _chosenPlayer && !m.IsLocal && !m.IsBot);

    private void ShowSide(SideView view, int player = -1)
    {
        _view = view;
        _chosenPlayer = player;
        RefreshLight();
        if (view == SideView.Player) _volume!.Less.GrabFocus();
        else if (view == SideView.Watching) _closeWatchers!.GrabFocus();
    }

    /// <summary>Back to the chat, with the focus where the player came from.</summary>
    private void CloseSide()
    {
        Control? from = _view == SideView.Player ? _lightRows.GetValueOrDefault(_chosenPlayer) : _watchList;
        _view = SideView.Chat;
        _chosenPlayer = -1;
        RefreshLight();
        if (from is not null && IsInstanceValid(from) && from.IsVisibleInTree()) from.GrabFocus();
        else MainButton!.GrabFocus();
    }

    private void ShowPlayer(IOnlineLobbySession s)
    {
        if (Chosen() is not { } p) return;
        _playerName!.Text = p.Name;
        _playerName.TooltipText = p.Name;
        LobbyRowText text = RowText(s, p);
        string rank = RankBadge.Describe(PlayerRank.Unpack(p.Rank));
        _playerNote!.Text = string.Join("\n", new[] { text.Detail, rank }.Where(t => t.Length > 0));
        _playerNote.Visible = _playerNote.Text.Length > 0;
        _volume!.Set("Voice volume", string.Create(CultureInfo.InvariantCulture, $"{s.VoiceVolume(p.Name) * 100f:0}%"));
        _muteRow!.Set("Mute", s.VoiceMuted(p.Name) ? "On" : "Off");
        _kickRow!.Set("Kick", string.Empty);
        _banRow!.Set("Ban from this server", string.Empty);
        _voiceBanRow!.Set(p.VoiceBanned ? "Allow voice chat again" : "Ban from voice chat", string.Empty);
        _kickRow.Visible = _banRow.Visible = _voiceBanRow.Visible = s.CanModerate;
    }

    private void AskLight(string question)
    {
        _question = ConfirmBox.Open(this, new ConfirmBox { Name = "KickConfirm", Question = question, Yes = () => ConfirmKick(true), No = () => ConfirmKick(false) });
    }

    // ---- what the lobby waits for -----------------------------------------------------------------------------------

    private void BuildBottom(IOnlineLobbySession session)
    {
        _bottom = new HBoxContainer { Name = "Bottom" };
        _bottom.AddThemeConstantOverride("separation", 10);
        _lightMain!.AddChild(_bottom);
        _statusColumn = new VBoxContainer { Name = "StatusColumn", SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        _bottom.AddChild(_statusColumn);
        _statusLine = UiLight.Label("PreparationStatus", string.Empty, 20, UiLight.Text);
        _statusLine.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _statusLine.VerticalAlignment = VerticalAlignment.Center;
        _statusLine.MaxLinesVisible = 2;
        _statusLine.TextOverrunBehavior = TextServer.OverrunBehavior.TrimWordEllipsis;
        _statusLine.MouseFilter = MouseFilterEnum.Pass;
        _statusColumn.AddChild(_statusLine);
        _fetchBar = new ProgressBar { Name = "Progress", CustomMinimumSize = new Vector2(0f, 6f), MaxValue = 1, Step = 0.001, ShowPercentage = false, Visible = false };
        _fetchBar.AddThemeStyleboxOverride("background", UiLight.Fill(UiLight.Line));
        _fetchBar.AddThemeStyleboxOverride("fill", UiLight.Fill(UiLight.Paper));
        _statusColumn.AddChild(_fetchBar);
        _mapFetchButton = Bottom("MapFetchButton", "Download", PressMapFetch);
        LeaveButton = Bottom("Leave", "Leave", AskLeave);
        StartButton = Bottom("StartMatch", "Start match", () => session.Start(GetTree()));
        MainButton = Bottom("Main", "Ready", PressMain);
        if (UiLight.Bold is { } bold) MainButton.AddThemeFontOverride("font", bold);

        LightButton Bottom(string name, string text, Action pressed)
        {
            var button = new LightButton(name, pressed, UiLight.Line) { Text = text };
            _bottom!.AddChild(button);
            return button;
        }
    }

    private void AskLeave() => ConfirmLeave(() => Session?.Leave(), Session is { } s && HasDraft(s));

    private void ShowStatus(IOnlineLobbySession s)
    {
        s.UpdateMapFetch();
        LobbyMapFetch? fetch = s.MapFetch;
        OnlineLobbyPlayer? local = Local();
        IReadOnlyList<OnlineLobbyPlayer> members = s.Members;
        string text = LobbyWords.Status(new LobbyStanding
        {
            Present = local is not null,
            Watching = local?.Side is null,
            Ready = local is { } me && (me.Ready || me.IsHost),
            CanLaunch = s.CanLaunch,
            PreparingBots = s.PreparingBots,
            Launching = s.Launching,
            Seconds = SecondsLeft(s),
            AnyoneOnASide = members.Any(m => m.Side is not null),
            Waiting = [.. members.Where(m => m.Side is not null && !m.IsBot && !m.IsHost && !m.IsLocal && !m.Ready).Select(m => m.Name)],
            MapProblems = [.. members.Where(m => m.Side is not null && !m.IsLocal && m.MapNote.Length > 0).Select(m => (m.Name, m.MapNote.Contains("version", StringComparison.Ordinal)))],
            Download = fetch?.Text,
        });
        if (_statusLine!.Text != text)
        {
            _statusLine.Text = text;
            _statusLine.TooltipText = text;
            MainButton!.TooltipText = StartButton!.TooltipText = text;
        }

        _fetchBar!.Visible = fetch is { Running: true };
        _fetchBar.Value = fetch?.Fraction ?? 0;
        _mapFetchButton!.Visible = fetch is { Running: true } or { CanStart: true };
        _mapFetchButton.Text = fetch is { Running: true } ? "Stop" : fetch is { Problem: true } ? "Try again" : "Download";
    }

    // ---- the footer -------------------------------------------------------------------------------------------------

    private void BuildLightFooter(IOnlineLobbySession session)
    {
        _footer = new PanelContainer { Name = "Footer", AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f, GrowVertical = GrowDirection.Begin };
        PageCanvas.AddChild(_footer);
        var line = new HBoxContainer { Name = "Line" };
        line.AddThemeConstantOverride("separation", 6);
        _footer.AddChild(line);
        _options = Small("Options", "Options", OpenOptions);
        SpectateButton = Small("Spectate", "Watch", session.Spectate);
        SpectateButton.TooltipText = "Leave your side and watch the match";
        _watchList = Small("WatchList", string.Empty, () => ShowSide(SideView.Watching));
        line.AddChild(new Control { Name = "Gap", SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        Hint("Select", "Enter", "A", "Select");
        Hint("Loadout", "G", string.Empty, "Loadout");
        Hint("Chat", "T", string.Empty, "Chat");
        Hint("Leave", "Esc", "B", "Leave");

        LightButton Small(string name, string text, Action pressed)
        {
            var button = new LightButton(name, pressed) { Text = text };
            line.AddChild(button);
            return button;
        }

        void Hint(string name, string keyboard, string pad, string text)
        {
            Label cap = UiLight.KeyCap(keyboard);
            cap.Name = name + "Key";
            Label label = UiLight.Label(name + "Text", text + "  ", 16, UiLight.Note);
            line.AddChild(cap);
            line.AddChild(label);
            _keys.Add((cap, keyboard, pad, label));
        }
    }

    // ---- values -----------------------------------------------------------------------------------------------------

    private void RefreshLight()
    {
        if (Session is not { } s || Parameters is null || _footer is null) return;
        FollowSetup(s);
        UpdateSettingsDraft();
        NoteJoins(s);
        bool control = s.CanControl;
        OnlineLobbyPlayer? local = Local();
        IReadOnlyList<OnlineLobbyPlayer> members = s.Members;
        _heading!.Text = MenuSessions.Spoken(MapTitle(s.Setup.Map));
        _heading.TooltipText = _heading.Text;
        _subtitle!.Text = LobbyWords.Match(s.Setup, s.ServerName, members.FirstOrDefault(m => m.IsHost)?.Name, s.IsHost);
        _subtitle.TooltipText = _subtitle.Text;

        ShowPlayers(s, members);
        bool mercsOnly = s.Setup.Mode == EGameMode.GM_MercDeathMatch;
        foreach ((LightTeam team, HudSide side) in new[] { (_spyTeam!, HudSide.Spy), (_mercTeam!, HudSide.Merc) })
        {
            int people = members.Count(m => m.Side == side && !m.IsBot), bots = members.Count(m => m.Side == side && m.IsBot);
            team.Count.Text = LobbyWords.Count(people, bots);
            team.Nobody.Visible = people + bots == 0;
            team.Nobody.Text = LobbyWords.Nobody(s.Setup, side == HudSide.Spy);
            team.Scroll.Visible = people + bots > 0;
            team.Join.Visible = local?.Side != side && !(mercsOnly && side == HudSide.Spy);
        }

        // Who is ready has to take that back first. The host never is.
        bool locked = local is null || (local.Ready && !control) || s.Launching;
        _joinSpiesButton!.Disabled = JoinMercButton!.Disabled = locked;
        SwitchTeamButton = local?.Side == HudSide.Spy ? JoinMercButton : _joinSpiesButton;
        if (mercsOnly && SwitchTeamButton == _joinSpiesButton) SwitchTeamButton = null;
        SpectateButton!.Disabled = locked;
        SpectateButton.Visible = local?.Side is not null;
        EquipmentButton!.Disabled = local?.Side is null || s.Launching;
        _gear!.Visible = local?.Side is not null;
        VBoxContainer home = local?.Side == HudSide.Merc ? _mercTeam!.Column : _spyTeam!.Column;
        if (_gear.GetParent() != home) _gear.Reparent(home, keepGlobalTransform: false);

        int watching = members.Count(m => m.Side is null);
        _watchList!.Visible = watching > 0;
        _watchList.Text = string.Create(CultureInfo.InvariantCulture, $"{watching} watching");
        if ((_view == SideView.Player && Chosen() is null) || (_view == SideView.Watching && watching == 0)) _view = SideView.Chat;
        _chatView!.Visible = _view == SideView.Chat;
        _playerView!.Visible = _view == SideView.Player;
        _watchView!.Visible = _view == SideView.Watching;
        if (_view == SideView.Player) ShowPlayer(s);
        if (!s.CanModerate && IsInstanceValid(_question)) _question!.Answer(false);

        _randomMapButton!.Visible = _configurationButton!.Visible = control;
        _randomMapButton.Disabled = !CanRollMap(s);
        if (_randomMapButton.Disabled && IsInstanceValid(_randomMapDialog)) _randomMapDialog!.Close();
        ShowJob(s, local?.Side);
        _lastMatch!.Visible = s.LastScoreboard is not null;
        if (s.LastScoreboard is { } board) _lastMatch.Set("Last match: " + MenuSessions.Spoken(MapTitle(board.Map)), Outcome(board));

        string main = LobbyWords.MainAction(s.IsHost, local?.Ready ?? false, s.Launching);
        MainButton!.Text = main;
        ((LightButton)MainButton).Target(main);
        MainButton.Disabled = local is null || (!s.IsHost && (local.Side is null || !LobbyRoomModel.CanToggleReady(local.Ready, s.HasReadyMap))) ||
            (s.IsHost && !s.Launching && !s.CanStart);
        StartButton!.Visible = !s.IsHost && s.CanLaunch;
        StartButton.Text = LobbyWords.MainAction(host: true, ready: false, s.Launching);
        ((LightButton)StartButton).Target(StartButton.Text);
        StartButton.Disabled = !s.Launching && !s.CanStart;

        _channel!.Set(["Everyone", "Your side"], _teamChat ? 1 : 0);
        _chat!.PlaceholderText = _teamChat ? "Message your side" : "Message everyone";
        _voiceRow!.Set("Voice to", s.TeamVoiceOnly ? "Your side" : "Everyone");
        ShowMessages(s);
        FitRows();
        ShowStatus(s);
    }

    private void ShowPlayers(IOnlineLobbySession s, IReadOnlyList<OnlineLobbyPlayer> members)
    {
        var placed = new Dictionary<VBoxContainer, int> { [_spyTeam!.Rows] = 0, [_mercTeam!.Rows] = 0, [_watchers!] = 0 };
        var seen = new HashSet<int>();
        // People above bots, each group in the server's order.
        foreach (OnlineLobbyPlayer p in members.OrderBy(p => p.IsBot))
        {
            seen.Add(p.Id);
            LightLobbyRow row = LightRowFor(p);
            VBoxContainer list = p.Side switch { HudSide.Spy => _spyTeam.Rows, HudSide.Merc => _mercTeam.Rows, _ => _watchers! };
            if (row.GetParent() != list)
            {
                bool held = row.HasFocus();
                row.GetParent()?.RemoveChild(row);
                list.AddChild(row);
                if (held && row.IsVisibleInTree()) row.GrabFocus();
            }

            list.MoveChild(row, placed[list]++);
            row.Wear(p.Side is null ? null : p.Side == HudSide.Merc);
            row.Set(RowText(s, p));
            bool leads = p.IsLocal ? p.Side is not null : !p.IsBot || (s.CanControl && s.BotLineup is not null);
            // The match settings hold the focus of everything under them back while they are open.
            FocusModeEnum focus = leads ? FocusModeEnum.All : FocusModeEnum.None;
            if (_settingsPanel is { Visible: true })
            {
                _backgroundFocus[row] = focus;
                row.FocusMode = FocusModeEnum.None;
            }
            else if (row.Leads != leads) row.FocusMode = focus;
            row.Leads = leads;
            row.MouseDefaultCursorShape = leads ? CursorShape.PointingHand : CursorShape.Arrow;
        }

        foreach (int id in _lightRows.Keys.Where(id => !seen.Contains(id)).ToArray())
        {
            LightLobbyRow gone = _lightRows[id];
            _lightRows.Remove(id);
            gone.GetParent()?.RemoveChild(gone);
            gone.QueueFree();
        }
    }

    private void ShowMessages(IOnlineLobbySession s)
    {
        IReadOnlyList<LobbyMessage> messages = s.Messages;
        if (messages.Count == _shownMessages && _activity.Count == _shownActivity) return;
        SpeakNew(s, messages);
        _shownMessages = messages.Count;
        _shownActivity = _activity.Count;
        var lines = new System.Text.StringBuilder();
        foreach (LobbyMessage m in messages)
        {
            if (m.Sender is null)
            {
                lines.AppendLine(Dim(m.Text));
                continue;
            }

            Color colour = m.Side switch { HudSide.Spy => UiLight.Spy, HudSide.Merc => UiLight.Merc, _ => UiLight.Text };
            lines.Append("[color=#").Append(colour.ToHtml(false)).Append(']').Append(Escape(m.Sender)).Append("[/color] ");
            if (m.TeamOnly) lines.Append(Dim(m.Hacked ? "(hacked comms)" : "(side only)")).Append(' ');
            lines.AppendLine(Escape(m.Text));
        }

        foreach (string notice in _activity) lines.AppendLine(Dim(notice));
        _messages!.Text = lines.ToString();
    }

    // ---- layout and keys --------------------------------------------------------------------------------------------

    private void FitLight()
    {
        float width = LayoutSize.X, height = LayoutSize.Y;
        PlayRowSize size = width < 1240f || height < 700f ? PlayRowSize.Compact : width < 1500f || height < 840f ? PlayRowSize.Medium : PlayRowSize.Wide;
        if (_lightSize != size)
        {
            _lightSize = size;
            bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
            float edge = UiLight.Edge(compact, LayoutSize), foot = compact ? 40f : 56f;
            _lightMain!.OffsetLeft = edge;
            _lightMain.OffsetRight = -edge;
            _lightMain.OffsetTop = compact ? 10f : medium ? 18f : 30f;
            _lightMain.OffsetBottom = -foot - (compact ? 8f : medium ? 12f : 20f);
            _lightMain.AddThemeConstantOverride("separation", compact ? 8 : medium ? 14 : 26);
            _footer!.OffsetTop = -foot;
            _footer.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Bar, edge - 10f));
            _middle!.AddThemeConstantOverride("separation", compact ? 10 : medium ? 20 : 32);
            _lightLeft!.AddThemeConstantOverride("separation", compact ? 8 : medium ? 12 : 24);
            _sides!.AddThemeConstantOverride("separation", compact ? 10 : medium ? 20 : 32);
            _heading!.AddThemeFontSizeOverride("font_size", compact ? 25 : medium ? 38 : 50);
            _subtitle!.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 19);
            _draftStatus!.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
            _strategic!.Text = compact ? "Map" : "Strategic map";
            _configurationButton!.Text = compact ? "Configure" : "Match Configuration";
            foreach (LightButton button in _headButtons!.GetChildren().OfType<LightButton>()) Size(button, compact ? 34f : medium ? 42f : 52f, compact ? 9f : medium ? 16f : 24f, compact ? 14 : medium ? 17 : 19);
            foreach (LightTeam team in new[] { _spyTeam!, _mercTeam! })
            {
                team.Title.AddThemeFontSizeOverride("font_size", compact ? 21 : medium ? 28 : 38);
                team.Count.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 17);
                team.Nobody.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
                Size(team.Join, compact ? 36f : medium ? 42f : 56f, 6f, compact ? 14 : medium ? 17 : 19);
            }

            foreach (LightButton button in new[] { (LightButton)EquipmentButton!, (LightButton)ArmouryButton! }) Size(button, compact ? 36f : medium ? 42f : 56f, 6f, compact ? 14 : medium ? 17 : 19);
            // The smallest windows keep the words and leave the picture out. Match rules has the maps there.
            _pickMap!.Visible = !compact;
            _pickMap.CustomMinimumSize = new Vector2(medium ? 232f : 340f, medium ? 132f : 200f);
            _mapCaption!.AddThemeFontSizeOverride("font_size", medium ? 15 : 17);
            foreach (string side in new[] { "margin_left", "margin_right" }) _jobMargin!.AddThemeConstantOverride(side, compact ? 12 : medium ? 18 : 28);
            foreach (string side in new[] { "margin_top", "margin_bottom" }) _jobMargin!.AddThemeConstantOverride(side, compact ? 7 : 8);
            _jobTitle!.AddThemeFontSizeOverride("font_size", compact ? 16 : medium ? 20 : 25);
            _jobWords!.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 19);
            _jobWords.MaxLinesVisible = compact ? 2 : 3;
            _sidePanel!.CustomMinimumSize = new Vector2(compact ? 228f : medium ? 320f : 380f, 0f);
            foreach (string side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" }) _sideRoom!.AddThemeConstantOverride(side, compact ? 10 : medium ? 14 : 20);
            _channel!.Fit(compact || medium);
            _messages!.AddThemeFontSizeOverride("normal_font_size", compact ? 14 : medium ? 16 : 18);
            _messages.AddThemeConstantOverride("paragraph_separation", compact ? 3 : 7);
            _chat!.CustomMinimumSize = new Vector2(0f, compact ? 36f : 46f);
            _chat.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
            _microphone!.AddThemeFontSizeOverride("font_size", compact ? 12 : 14);
            _volume!.Fit(compact);
            foreach (LightValueRow row in new[] { _voiceRow!, _lastMatch!, _muteRow!, _kickRow!, _banRow!, _voiceBanRow! }) row.Fit(compact || medium);
            foreach (LightButton button in new[] { _closePlayer!, _closeWatchers! }) Size(button, compact ? 36f : 46f, 6f, compact ? 15 : 17);
            _statusLine!.AddThemeFontSizeOverride("font_size", compact ? 15 : medium ? 18 : 21);
            _statusLine.AddThemeConstantOverride("line_spacing", -3);
            // Room for its two lines: a line that may be cut only asks for one.
            _statusLine.CustomMinimumSize = new Vector2(0f, compact ? 42f : medium ? 50f : 60f);
            float tall = compact ? 44f : medium ? 54f : 68f;
            foreach (LightButton button in new[] { (LightButton)_mapFetchButton!, (LightButton)LeaveButton!, (LightButton)StartButton! }) Size(button, tall, compact ? 12f : 26f, compact ? 15 : 19);
            Size((LightButton)MainButton!, tall, 10f, compact ? 19 : medium ? 23 : 27);
            MainButton!.CustomMinimumSize = new Vector2(compact ? 170f : medium ? 240f : 316f, tall);
            foreach (LightButton button in new[] { _options!, (LightButton)SpectateButton!, _watchList! }) Size(button, 0f, 10f, compact ? 14 : 16);
            FitLightRules(size);
            foreach ((_, _, _, Label text) in _keys) text.AddThemeFontSizeOverride("font_size", compact ? 14 : 16);
            FitRows();
        }

        // The lists take what the sides leave, and no more than their rows need.
        if (_sides!.Position != Vector2.Zero || _sides.Size != _sidesRoom!.Size)
        {
            _sides.Position = Vector2.Zero;
            _sides.Size = _sidesRoom!.Size;
        }

        foreach (LightTeam team in new[] { _spyTeam!, _mercTeam! })
        {
            float others = team.Column.GetChildren().OfType<Control>().Where(c => c.Visible && c != team.Scroll).Sum(c => c.GetCombinedMinimumSize().Y + 6f);
            float need = Math.Max(0f, Math.Min(team.Rows.GetCombinedMinimumSize().Y, _sidesRoom!.Size.Y - others));
            if (!Mathf.IsEqualApprox(team.Scroll.CustomMinimumSize.Y, need)) team.Scroll.CustomMinimumSize = new Vector2(0f, need);
        }

        static void Size(LightButton button, float tall, float padding, int font)
        {
            button.CustomMinimumSize = new Vector2(0f, tall);
            button.Padding = padding;
            button.AddThemeFontSizeOverride("font_size", font);
            button.Relight();
        }
    }

    private void FitRows()
    {
        foreach (LightLobbyRow row in _lightRows.Values) FitRow(row);
    }

    /// <summary>More than two players on a side get lower rows.</summary>
    private void FitRow(LightLobbyRow row)
    {
        bool dense = Math.Max(_spyTeam!.Rows.GetChildCount(), _mercTeam!.Rows.GetChildCount()) > 2;
        row.Fit(_lightSize ?? PlayRowSize.Wide, dense);
    }

    private void ProcessLight()
    {
        if (Session is not { } s || _footer is null) return;
        FitLight();
        ShowStatus(s);
        foreach (OnlineLobbyPlayer p in s.Members)
            if (_lightRows.TryGetValue(p.Id, out LightLobbyRow? row)) row.Talk(s.Speaking(p.Name));
        string microphone = s.MicrophoneLine;
        _microphone!.Text = microphone;
        _microphone.Visible = _voiceRow!.Visible = microphone.Length > 0;
        bool pad = _padInUse && SettingsStore.Current.Pad.Enabled;
        foreach ((Label cap, string keyboard, string padKey, Label text) in _keys)
        {
            string key = pad ? padKey : keyboard;
            if (cap.Text != key && key.Length > 0) cap.Text = key;
            cap.Visible = text.Visible = key.Length > 0;
        }

        // The arrow keys must not reach this page under another one. Match rules holds its focus back itself.
        FocusBehaviorRecursiveEnum reach = (_settingsPanel is not { Visible: true } && Covered()) || LightWindow.IsOver(this) ? FocusBehaviorRecursiveEnum.Disabled : FocusBehaviorRecursiveEnum.Inherited;
        if (PageCanvas.FocusBehaviorRecursive != reach) PageCanvas.FocusBehaviorRecursive = reach;
        ProcessLightRules();
        KeepLightFocus();
    }

    /// <summary>
    /// A change can hide the item in use, and a page that closes over this one leaves nothing in use. The last item takes
    /// over, else the large button.
    /// </summary>
    private void KeepLightFocus()
    {
        if (GetViewport().GuiGetFocusOwner() is { } focus)
        {
            if (PageCanvas.IsAncestorOf(focus)) _lastFocus = focus;
            return;
        }

        if (Covered()) return;
        if (_lastFocus is { } last && IsInstanceValid(last) && last.IsVisibleInTree() && last.FocusMode == FocusModeEnum.All) last.GrabFocus();
        else MainButton!.GrabFocus();
    }

    /// <summary>A question or another page lies over this one.</summary>
    private bool Covered() => _settingsPanel is { Visible: true } || GetChildren().Any(c => c != PageCanvas && c != _settingsCanvas && !c.IsQueuedForDeletion() &&
        c is Control { Visible: true } or CanvasLayer { Visible: true } or Window { Visible: true });

    /// <summary>Tab and Shift+Tab go from group to group: the arrows walk inside one.</summary>
    public override void _Input(InputEvent @event)
    {
        _padInUse = LightTopBar.FromPad(@event, _padInUse);
        if (@event is not InputEventKey { Pressed: true, Keycode: Key.Tab } key || key.IsCommandOrControlPressed() || key.AltPressed) return;
        if (GetViewport().GuiGetFocusOwner() is not { } focus) return;
        bool rules = _settingsPanel is { Visible: true } && _settingsPanel.IsAncestorOf(focus);
        if (!rules && !PageCanvas.IsAncestorOf(focus)) return;
        UiLight.NextGroup(rules ? RuleGroups() : LightGroups(), focus, key.ShiftPressed).GrabFocus();
        GetViewport().SetInputAsHandled();
    }

    private IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        yield return (MainButton!, [_bottom!]);
        foreach (LightTeam team in new[] { _spyTeam!, _mercTeam! })
            if (First(team.Column) is { } entry) yield return (entry, [team.Column]);
        if (First(_job!) is { } map) yield return (map, [_job!]);
        yield return (_view switch { SideView.Player => _volume!.Less, SideView.Watching => _closeWatchers!, _ => _chat! }, [_sidePanel!]);
        yield return (BriefingButton!, [_head!]);
        yield return (_options!, [_footer!]);

        static Control? First(Control group) => group.FindChildren("*", nameof(Button), true, false).OfType<Button>()
            .FirstOrDefault(b => b.IsVisibleInTree() && b.FocusMode == FocusModeEnum.All);
    }

    /// <summary>The page's own keys. A text field that is being typed in takes them first.</summary>
    private void LightKey(InputEvent e)
    {
        if (!IsVisibleInTree() || IsQueuedForDeletion() || Covered() || e is not InputEventKey { Pressed: true, Echo: false } key ||
            key.IsCommandOrControlPressed() || key.AltPressed) return;
        bool typing = _chat!.HasFocus();
        switch (key.Keycode)
        {
            case Key.Escape when _view != SideView.Chat:
                CloseSide();
                break;
            case Key.Escape when typing:
                MainButton!.GrabFocus();
                break;
            case Key.Escape:
                AskLeave();
                break;
            case Key.G when !typing && EquipmentButton is { Disabled: false }:
                OpenEquipment();
                break;
            case Key.T when !typing:
                if (_view != SideView.Chat) CloseSide();
                _chat.Edit();
                break;
            default:
                return;
        }

        GetViewport().SetInputAsHandled();
    }
}
