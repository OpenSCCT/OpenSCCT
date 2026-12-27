using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScct.Server;
using OpenScctGame.Online;
using OpenScctGame.Options;
using OpenScctGame.Play;

namespace OpenScctGame.UI;

/// <summary>
/// The Career page in the "In the light" look (docs/MENUS.md): the level, both sides' records, the nearest unlocks and the
/// last matches, or every counter. It shares the account, the offline progress and their questions with Player stats.
/// </summary>
public partial class StatsScreen
{
    private const int ShownUnlocks = 3, ShownMatches = 4;

    private static readonly (string Key, string Label)[] SpyRows =
    [
        (FeatKeys.SpyObjectives, "Objectives taken"), (FeatKeys.SpyNeckBreaks, "Neck breaks"), (FeatKeys.SpyShockerHeadshots, "Shocker headshots"),
        (FeatKeys.SpyLedgeGrabs, "Ledge grabs"), (FeatKeys.SpyChokes, "Chokes"), (FeatKeys.SpyFlashes, "Mercs flashed"),
    ];

    private static readonly (string Key, string Label)[] MercRows =
    [
        (FeatKeys.MercMarks, "Spies marked"), (FeatKeys.MercHeadshots, "Headshot kills"), (FeatKeys.MercMineKills, "Mine kills"),
        (FeatKeys.MercGrenadeKills, "Grenade kills"), (FeatKeys.MercTaserHits, "Taser hits"), (FeatKeys.MercChargeHits, "Charge hits"),
    ];

    private readonly List<LightUnlockRow> _unlockRows = [];
    private readonly List<LightMatchRow> _matchRows = [];
    private readonly List<LightStatCard> _statCards = [];
    private readonly List<Label> _captions = [];
    private bool _light;
    private LightCareerFrame? _frame;
    private HBoxContainer? _overviewPart, _statsPart, _sideCards, _cardColumns, _levelLine;
    private VBoxContainer? _profileSide, _unlockSide, _unlockList, _matchList, _statsNav, _statsSide, _profileText;
    private PanelContainer? _profile;
    private Label? _careerName, _careerRecord, _levelWord, _levelNumber, _levelNext, _unlockNote, _matchNote, _statsNote;
    private LightBar? _levelBar;
    private LightStatCard? _spyCard, _mercCard;
    private LightButton? _careerAction, _resetLight, _prestigeLight;
    private LightValueRow? _overviewProgress, _statsProgress;
    private LightScroll? _cardScroll;
    private Control? _matchGap;
    private bool _low;
    private AccountInfo? _shownCareer;
    private Task<IReadOnlyList<ArchivedScoreboard>>? _archiveRead;
    private Task<MatchHistoryPage>? _historyRead;
    private IReadOnlyList<ArchivedScoreboard> _archive = [];
    private IReadOnlyList<MatchHistoryEntry> _history = [];

    /// <summary>The page opens on every counter instead of the overview.</summary>
    internal bool AllStats { get; set; }

    /// <summary>Isolated runs: the matches of this PC.</summary>
    internal IReadOnlyList<ArchivedScoreboard>? PreviewMatches { get; init; }

    private void BuildLight()
    {
        _light = true;
        BuildCanvas(responsive: true);
        ProgressSourceBar.FollowSession(GetTree());
        _service = AccountService.Get(GetTree());
        _frame = new LightCareerFrame(this, PageCanvas, AllStats ? CareerPart.Stats : CareerPart.Overview, OpenPart, EnterPart,
            ("Page Up / Down", "Right stick", "Scroll"), ("Enter", "A", "Select"), ("Tab", string.Empty, "Next group"));
        _frame.Groups = CareerGroups;
        BuildOverview();
        BuildAllStats();
        ReadMatches();
        _service.Changed += Rebuild;
        OfflineProgressStore.Changed += Rebuild;
        ShowPart();
        FitLight();
        Refresh();
        Rebuild();
        EnterPart();
    }

    // ---- building ---------------------------------------------------------------------------------------------------

    private void BuildOverview()
    {
        _overviewPart = new HBoxContainer { Name = "Overview" };
        _frame!.Add(_overviewPart);
        _profileSide = new VBoxContainer { Name = "ProfileSide", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 0.77f };
        _overviewPart.AddChild(_profileSide);
        _profile = new PanelContainer { Name = "Profile" };
        _profileSide.AddChild(_profile);
        _profileText = new VBoxContainer { Name = "Column" };
        _profile.AddChild(_profileText);
        _levelLine = new HBoxContainer { Name = "Level" };
        _profileText.AddChild(_levelLine);
        var names = new VBoxContainer { Name = "Names", SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        names.AddThemeConstantOverride("separation", 0);
        _levelLine.AddChild(names);
        _careerName = UiLight.Trimmed(UiLight.Label("PlayerName", string.Empty, 28, UiLight.Text, UiLight.Bold));
        _careerRecord = UiLight.Label("Record", string.Empty, 19, UiLight.Note);
        _careerRecord.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        names.AddChild(_careerName);
        names.AddChild(_careerRecord);
        _levelWord = UiLight.Label("LevelWord", string.Empty, 23, UiLight.Text, UiLight.Semi);
        _levelNumber = UiLight.Label("LevelNumber", string.Empty, 68, UiLight.Text, UiLight.Wide);
        foreach (Label label in new[] { _levelWord, _levelNumber })
        {
            label.VerticalAlignment = VerticalAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Right;
            label.SizeFlagsVertical = SizeFlags.Fill;
            _levelLine.AddChild(label);
        }

        _levelBar = new LightBar("LevelBar", UiLight.Paper);
        _profileText.AddChild(_levelBar);
        // The other look's status line: what a failed question or refresh says.
        _status = _levelNext = UiLight.Label("Status", string.Empty, 18, UiLight.Note);
        _levelNext.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _profileText.AddChild(_levelNext);
        _careerAction = new LightButton("CareerAction", OnCareerAction, UiLight.Line);
        _profileText.AddChild(_careerAction);
        _prestigeLight = new LightButton("OfflinePrestige", AskPrestige, UiLight.Line) { Text = "Enter prestige" };
        _profileText.AddChild(_prestigeLight);
        _sideCards = new HBoxContainer { Name = "Sides", SizeFlagsVertical = SizeFlags.ExpandFill };
        _profileSide.AddChild(_sideCards);
        _spyCard = new LightStatCard("SpyCard", "Spy", UiLight.Spy);
        _mercCard = new LightStatCard("MercCard", "Mercenary", UiLight.Merc);
        _sideCards.AddChild(_spyCard);
        _sideCards.AddChild(_mercCard);
        _overviewProgress = LightCareerFrame.ProgressRow(OnProgressChanged);
        _profileSide.AddChild(_overviewProgress);

        _unlockSide = new VBoxContainer { Name = "UnlockSide", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _overviewPart.AddChild(_unlockSide);
        (_unlockList, _unlockNote) = Section("Closest to unlocking", "Unlocks");
        _matchGap = new Control { Name = "Gap", CustomMinimumSize = new Vector2(0f, 4f), MouseFilter = MouseFilterEnum.Ignore };
        _unlockSide.AddChild(_matchGap);
        (_matchList, _matchNote) = Section("Last matches", "Matches");

        (VBoxContainer List, Label Note) Section(string caption, string name)
        {
            Label title = UiLight.Label("Caption", caption, 21, UiLight.Text, UiLight.Bold);
            _captions.Add(title);
            _unlockSide!.AddChild(title);
            var list = new VBoxContainer { Name = name };
            _unlockSide.AddChild(list);
            Label note = UiLight.Label(name + "Note", string.Empty, 18, UiLight.Note);
            note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _unlockSide.AddChild(note);
            return (list, note);
        }
    }

    private void BuildAllStats()
    {
        _statsPart = new HBoxContainer { Name = "AllStats" };
        _frame!.Add(_statsPart);
        _statsNav = new VBoxContainer { Name = "StatsNav" };
        _statsPart.AddChild(_statsNav);
        foreach (string category in StatsModel.Categories)
        {
            var row = new LightButton("Filter" + category, () =>
            {
                _category = category;
                _cardScroll!.ScrollVertical = 0;
                Rebuild();
            }) { Text = category == "Overview" ? "General" : category, Alignment = HorizontalAlignment.Left };
            _filters.Add(category, row);
            _statsNav.AddChild(row);
        }

        _statsNav.AddChild(new Control { Name = "Gap", SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _resetLight = new LightButton("ResetOffline", AskReset, UiLight.Slate) { Text = "Reset offline", Alignment = HorizontalAlignment.Left, TooltipText = "Reset the progress kept on this PC. It asks first." };
        _statsNav.AddChild(_resetLight);
        _statsProgress = LightCareerFrame.ProgressRow(OnProgressChanged);
        _statsNav.AddChild(_statsProgress);
        _statsSide = new VBoxContainer { Name = "StatsSide", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _statsPart.AddChild(_statsSide);
        _cardColumns = new HBoxContainer { Name = "Cards", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _cardScroll = new LightScroll("StatsScroll", _cardColumns);
        _cardScroll.AddChild(new CareerScroll());
        _statsSide.AddChild(_cardScroll);
        _statsNote = UiLight.Label("StatsNote", string.Empty, 17, UiLight.Note);
        _statsNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _statsSide.AddChild(_statsNote);
    }

    // ---- the parts --------------------------------------------------------------------------------------------------

    private void OpenPart(CareerPart part)
    {
        switch (part)
        {
            case CareerPart.Achievements:
                FrontEnd.ShowAchievements(GetTree());
                return;
            case CareerPart.Matches:
                FrontEnd.ShowMatchHistory(GetTree());
                return;
        }

        AllStats = part == CareerPart.Stats;
        ShowPart();
        Rebuild();
        EnterPart();
    }

    private void ShowPart()
    {
        _frame!.Head.Show(AllStats ? CareerPart.Stats : CareerPart.Overview);
        _overviewPart!.Visible = !AllStats;
        _statsPart!.Visible = AllStats;
    }

    private void EnterPart()
    {
        if (AllStats) _filters[_category].GrabFocus();
        else _frame!.Head.Current.GrabFocus();
    }

    private IEnumerable<(Control Entry, Control[] Parts)> CareerGroups()
    {
        if (AllStats)
        {
            yield return (_filters[_category], [.. _filters.Values]);
            yield return (_statsProgress!, [_statsProgress!, _resetLight!]);
            yield break;
        }

        if (_unlockRows.Count > 0) yield return (_unlockRows[0], [_unlockList!]);
        if (_matchRows.Count > 0) yield return (_matchRows[0], [_matchList!]);
        yield return (_careerAction!.Visible ? _careerAction : _prestigeLight!.Visible ? _prestigeLight : _overviewProgress!, [_profileSide!]);
    }

    private void OnProgressChanged()
    {
        foreach (LightValueRow row in new[] { _overviewProgress!, _statsProgress! }) row.Set("Progress", ProgressSourceBar.Offline ? "Offline" : "Online");
        ReadMatches();
        Refresh();
        Rebuild();
    }

    /// <summary>Signs in, or asks for the career again: the only two things that help when there is none.</summary>
    private void OnCareerAction()
    {
        if (AccountSettings.Current.SignedIn) Refresh();
        else FrontEnd.ShowAccount(GetTree());
    }

    // ---- matches ----------------------------------------------------------------------------------------------------

    private void ReadMatches()
    {
        if (AccountSettings.Isolated)
        {
            _archive = PreviewMatches ?? [];
            return;
        }

        // Named here, so that the store finds its folder on the main thread.
        _ = ScoreboardHistory.Store;
        _archiveRead ??= Task.Run(ScoreboardHistory.Read);
        if (!ProgressSourceBar.Offline && AccountSettings.Current.SignedIn && AccountService.HasMaster) _historyRead ??= AccountService.Call(c => c.MatchHistoryAsync(0));
    }

    private void TakeMatches()
    {
        bool changed = false;
        if (_archiveRead is { IsCompleted: true } archive)
        {
            _archiveRead = null;
            if (archive.IsCompletedSuccessfully) _archive = archive.Result;
            changed = true;
        }

        if (_historyRead is { IsCompleted: true } history)
        {
            _historyRead = null;
            // Without an answer the matches of this PC still show.
            if (history.IsCompletedSuccessfully) _history = history.Result.Matches;
            changed = true;
        }

        if (changed) ShowMatches();
    }

    private void ShowMatches()
    {
        int focus = _matchRows.FindIndex(r => r.HasFocus());
        foreach (LightMatchRow row in _matchRows)
        {
            _matchList!.RemoveChild(row);
            row.QueueFree();
        }

        _matchRows.Clear();
        IReadOnlyList<CareerMatch> matches = _shownCareer is null ? [] : CareerModel.Matches(_archive, _history, ProgressSourceBar.Offline,
            OnlineSettings.Current.MasterUrl, _shownCareer.Id, ShownMatches);
        MapCatalog maps = OnlineService.Get(GetTree()).Catalog.Maps;
        for (int i = 0; i < matches.Count; i++)
        {
            CareerMatch match = matches[i];
            string map = MapTitles.Of(maps, match.Map);
            var row = new LightMatchRow("Match" + i, match, map.Length > 0 ? MenuSessions.Spoken(map) : "Unknown map", CreateSessionModel.ModeName(CareerModel.ModeOf(match.Mode)),
                MapImages.Preview(maps, match.Map), () => OpenMatch(match));
            _matchRows.Add(row);
            _matchList!.AddChild(row);
            if (_frame!.Size is { } size) row.Fit(size);
        }

        ShowRoom();
        _matchList!.Visible = matches.Count > 0;
        _matchGap!.SizeFlagsVertical = matches.Count > 0 ? SizeFlags.ExpandFill : SizeFlags.Fill;
        _captions[1].Visible = _shownCareer is not null;
        _matchNote!.Visible = matches.Count == 0 && _shownCareer is not null;
        _matchNote.Text = _archiveRead is not null || _historyRead is not null ? "Looking for your matches…"
            : ProgressSourceBar.Offline ? "No offline matches yet. Play one against bots and it shows here." : "No matches with this account yet.";
        if (focus >= 0) (focus < _matchRows.Count ? _matchRows[focus] : (Control)_frame!.Head.Current).GrabFocus();
    }

    /// <summary>A match this PC has no scoreboard of opens the history, which fetches it.</summary>
    private void OpenMatch(CareerMatch match)
    {
        if (match.Record is { } record && record.Scoreboard.Rows.Count > 0)
            RoundScoreboardDialog.Open(this, record.Scoreboard, record.LocalParticipantId, replayStatus: "Match history has its demo, if one was kept.", maps: OnlineService.Get(GetTree()).Catalog.Maps);
        else FrontEnd.ShowMatchHistory(GetTree());
    }

    // ---- values -----------------------------------------------------------------------------------------------------

    private void ShowCareer(AccountInfo? account)
    {
        _shownCareer = account;
        bool offline = ProgressSourceBar.Offline, signedIn = AccountSettings.Current.SignedIn;
        PlayerRank rank = RankBadge.OfAccount(account);
        _careerName!.Text = account is null ? signedIn ? "Your career" : "Sign in to keep a career" : string.IsNullOrWhiteSpace(account.Name) ? "Your career" : account.Name;
        AccountStats stats = account?.Stats ?? new AccountStats();
        _careerRecord!.Text = account is null
            ? signedIn ? _refresh is not null ? "Loading…" : "It has not loaded." : "Matches played signed in count for your level, stats and unlocks."
            : stats.Matches == 0 ? "No counted matches yet"
            : string.Create(CultureInfo.InvariantCulture, $"{MenuSessions.Count(stats.Matches, "match", "matches")}, {stats.SpyWins + stats.MercWins:N0} won. {MenuSessions.Count(stats.Kills, "kill", "kills")}, {MenuSessions.Count(stats.Deaths, "death", "deaths")}.");
        if (_careerRecord.Text.StartsWith("one ", StringComparison.Ordinal)) _careerRecord.Text = "One" + _careerRecord.Text[3..];
        _levelWord!.Visible = _levelNumber!.Visible = _levelBar!.Visible = !rank.IsNone;
        _levelWord.Text = rank.IsMaster ? "Master\nLevel" : rank.Prestige > 0 ? string.Create(CultureInfo.InvariantCulture, $"Prestige {rank.Prestige}\nLevel") : "Level";
        _levelNumber.Text = rank.Level.ToString(CultureInfo.InvariantCulture);
        _levelBar.Value = rank.Fraction;
        string next = rank.IsNone ? string.Empty : rank.IsMaster ? "The highest rank there is."
            : rank.CanPrestige ? offline ? "Top level. You can enter the next prestige." : "Enter the next prestige on the Account page."
            : string.Create(CultureInfo.InvariantCulture, $"{rank.XpForNext - rank.XpIntoLevel:N0} XP to level {rank.Level + 1}");
        _levelNext!.Text = (offline ? OfflineProgressStore.LastError : _error) ?? next;
        _levelNext.Visible = _levelNext.Text.Length > 0;
        _careerAction!.Visible = !offline && _refresh is null && (account is null || _error is not null);
        _careerAction.Text = signedIn ? "Try again" : "Sign in";
        _prestigeLight!.Visible = offline && OfflineProgressStore.Current.Rank.CanPrestige;
        _resetLight!.Visible = offline;

        _sideCards!.Visible = account is not null;
        if (account is not null)
        {
            ShowSide(_spyCard!, stats.SpyWins, stats.SpyRounds, SpyRows, UiLight.Spy);
            ShowSide(_mercCard!, stats.MercWins, stats.MercRounds, MercRows, UiLight.Merc);
        }

        ShowUnlocks(account);
        ShowMatches();
        ShowAllStats(account);
        if (_frame!.Size is { } size) FitCards(size);

        void ShowSide(LightStatCard card, int wins, RoleRoundStats? rounds, (string Key, string Label)[] rows, Color colour)
        {
            // Rounds for each side are only counted since a later version. Older wins have no total to go with them.
            bool whole = rounds is { Matches: > 0 } && rounds.Wins == wins;
            card.Score(StatsModel.Number(wins), whole ? "won of " + StatsModel.Number(rounds!.Matches) : "won", whole ? (float)wins / rounds!.Matches : null, colour);
            card.Rows(rows.Select(r => (r.Label, account.Career is { } career ? StatsModel.Number(career.Feats.GetValueOrDefault(r.Key)) : "—")));
        }
    }

    private void ShowUnlocks(AccountInfo? account)
    {
        int focus = _unlockRows.FindIndex(r => r.HasFocus());
        foreach (LightUnlockRow row in _unlockRows)
        {
            _unlockList!.RemoveChild(row);
            row.QueueFree();
        }

        _unlockRows.Clear();
        foreach (CareerUnlock unlock in account is null ? [] : CareerModel.Closest(account, ArmouryScreen.Wearable, ShownUnlocks))
        {
            var row = new LightUnlockRow("Unlock" + _unlockRows.Count, unlock, () => FrontEnd.Show(GetTree(), new AchievementsScreen { InitialAchievement = unlock.Achievement.Id }));
            _unlockRows.Add(row);
            _unlockList!.AddChild(row);
            if (_frame!.Size is { } size) row.Fit(size);
        }

        _unlockList!.Visible = _unlockRows.Count > 0;
        _unlockNote!.Visible = _unlockRows.Count == 0;
        _unlockNote.Text = account is null ? "Achievements unlock looks for the Armoury. You can see them all under Achievements." : "Nothing to count towards right now. Achievements lists all that can be earned.";
        if (focus >= 0) (focus < _unlockRows.Count ? _unlockRows[focus] : (Control)_frame!.Head.Current).GrabFocus();
    }

    private void ShowAllStats(AccountInfo? account)
    {
        foreach ((string category, Button row) in _filters) ((LightButton)row).Mark(category == _category ? LightEdge.Left : LightEdge.None);
        foreach (LightStatCard card in _statCards) card.QueueFree();
        _statCards.Clear();
        if (account is not null)
        {
            foreach ((string title, IReadOnlyList<StatsModel.Row> rows) in CareerModel.Groups(_category, StatsModel.Build(account)))
            {
                var card = new LightStatCard("StatGroup", title,
                    _category == "Gadgets" ? title == "Spy" ? UiLight.Spy : title == "Mercenary" ? UiLight.Merc : null : null);
                card.Rows(rows.Select(r => (r.Label, r.Value)));
                _statCards.Add(card);
            }
        }

        _statsNote!.Text = account is null ? AccountSettings.Current.SignedIn ? "Your stats have not loaded." : "Sign in on the Account page to see your account’s stats, or switch Progress to Offline."
            : (account.Career is null ? "This server does not keep detailed counters yet. " : _category == "Maps" ? "Wins on a map count for all its variants. " : string.Empty) +
              (ProgressSourceBar.Offline ? "Finished matches that belong to no account. They stay on this PC." : "Finished matches on servers that use your account. They update after each match.");
        PlaceCards();
    }

    /// <summary>Each card goes under the shortest column, so that short ones leave no holes.</summary>
    private void PlaceCards()
    {
        if (_cardColumns is null || _frame?.Size is not { } size) return;
        foreach (LightStatCard card in _statCards) card.GetParent()?.RemoveChild(card);
        foreach (Node column in _cardColumns.GetChildren())
        {
            _cardColumns.RemoveChild(column);
            column.QueueFree();
        }

        int gap = size == PlayRowSize.Compact ? 6 : 12;
        int count = Math.Clamp((int)(StatsWidth / (size == PlayRowSize.Compact ? 250f : 330f)), 1, 4);
        var columns = new (VBoxContainer Box, int Rows)[Math.Min(count, Math.Max(1, _statCards.Count))];
        for (int i = 0; i < columns.Length; i++)
        {
            var box = new VBoxContainer { Name = "Column" + i, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            box.AddThemeConstantOverride("separation", gap);
            _cardColumns.AddChild(box);
            columns[i] = (box, 0);
        }

        _cardColumns.AddThemeConstantOverride("separation", gap);
        foreach (LightStatCard card in _statCards)
        {
            int at = Array.FindIndex(columns, c => c.Rows == columns.Min(o => o.Rows));
            columns[at].Box.AddChild(card);
            columns[at].Rows += card.FindChildren("Stat*", nameof(HBoxContainer), true, false).Count + 2;
            card.Fit(size);
        }
    }

    private float StatsWidth => LayoutSize.X - 2f * UiLight.Edge(_frame!.Size == PlayRowSize.Compact, LayoutSize) - (_frame.Size == PlayRowSize.Compact ? 170f : 244f);

    // ---- layout and keys --------------------------------------------------------------------------------------------

    private void FitCards(PlayRowSize size)
    {
        foreach (LightStatCard card in new[] { _spyCard!, _mercCard! })
        {
            card.Fit(size);
            card.Most = _low ? 4 : int.MaxValue;
        }
    }

    private float _placedWidth;

    /// <summary>A low window has room for three matches beside the unlocks. The small rows all fit.</summary>
    private void ShowRoom()
    {
        for (int i = 0; i < _matchRows.Count; i++) _matchRows[i].Visible = i < 3 || !_low || _frame!.Size == PlayRowSize.Compact;
    }

    private void FitLight()
    {
        bool changed = _frame!.Fit(LayoutSize);
        PlayRowSize size = _frame.Size!.Value;
        if (changed || Math.Abs(_placedWidth - StatsWidth) > 1f)
        {
            _placedWidth = StatsWidth;
            PlaceCards();
        }

        bool low = LayoutSize.Y < (size == PlayRowSize.Compact ? 660f : 790f);
        if (low != _low)
        {
            _low = low;
            FitCards(size);
            ShowRoom();
        }

        if (!changed) return;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        int gap = compact ? 6 : medium ? 10 : 12;
        _overviewPart!.AddThemeConstantOverride("separation", compact ? 12 : 32);
        _statsPart!.AddThemeConstantOverride("separation", compact ? 12 : 28);
        _profileSide!.AddThemeConstantOverride("separation", gap);
        _sideCards!.AddThemeConstantOverride("separation", gap);
        _unlockSide!.AddThemeConstantOverride("separation", gap);
        _profile!.AddThemeStyleboxOverride("panel", UiLight.Fill(UiLight.Slate, compact ? 12f : medium ? 18f : 26f, compact ? 8f : medium ? 12f : 18f));
        _profileText!.AddThemeConstantOverride("separation", compact ? 4 : 8);
        _levelLine!.AddThemeConstantOverride("separation", 8);
        _careerName!.AddThemeFontSizeOverride("font_size", compact ? 19 : medium ? 24 : 28);
        _careerRecord!.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
        _careerRecord.AddThemeConstantOverride("line_spacing", -3);
        _levelWord!.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 18 : 22);
        _levelWord.AddThemeConstantOverride("line_spacing", -6);
        _levelNumber!.AddThemeFontSizeOverride("font_size", compact ? 34 : medium ? 48 : 64);
        _levelBar!.CustomMinimumSize = new Vector2(0f, compact ? 7f : 14f);
        _levelNext!.AddThemeFontSizeOverride("font_size", compact ? 14 : medium ? 16 : 18);
        foreach (LightButton button in new[] { _careerAction!, _prestigeLight!, _resetLight! }) LightCareerFrame.FitButton(button, compact);
        foreach (LightValueRow row in new[] { _overviewProgress!, _statsProgress! }) row.Fit(compact);
        foreach (Label caption in _captions) caption.AddThemeFontSizeOverride("font_size", compact ? 16 : 21);
        foreach (Label note in new[] { _unlockNote!, _matchNote!, _statsNote! }) note.AddThemeFontSizeOverride("font_size", compact ? 14 : 17);
        _unlockList!.AddThemeConstantOverride("separation", compact ? 5 : 8);
        _matchList!.AddThemeConstantOverride("separation", compact ? 4 : 6);
        foreach (LightUnlockRow row in _unlockRows) row.Fit(size);
        foreach (LightMatchRow row in _matchRows) row.Fit(size);
        FitCards(size);
        _statsNav!.CustomMinimumSize = new Vector2(compact ? 158f : medium ? 190f : 220f, 0f);
        _statsNav.AddThemeConstantOverride("separation", compact ? 2 : 4);
        _statsSide!.AddThemeConstantOverride("separation", compact ? 6 : 12);
        foreach (Button row in _filters.Values) LightCareerFrame.FitButton((LightButton)row, compact);
    }

    private void ProcessLight()
    {
        FitLight();
        TakeMatches();
        _frame!.Keys.Unused = AllStats && _cardScroll!.GetVScrollBar().Visible ? string.Empty : "Page Up / Down";
        _frame.Process();
    }

    public override void _Input(InputEvent @event) => _frame?.Input(@event);

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_frame is { } frame) frame.Escape(@event);
        else base._UnhandledKeyInput(@event);
    }
}
