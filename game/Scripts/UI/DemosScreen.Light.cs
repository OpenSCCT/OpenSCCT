using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Net.Scoreboards;
using OpenScctGame.Online;
using OpenScctGame.Play;
using OpenScctGame.Play.Demo;

namespace OpenScctGame.UI;

/// <summary>
/// Match history as a part of the "In the light" Career page (docs/MENUS.md): the kinds of match at the left, the matches,
/// and the chosen one with its players. It shares the records, the account's history and the downloads with the Demos page.
/// </summary>
public partial class DemosScreen
{
    private const int LightPage = 20;

    private readonly List<(string Key, LightMatchRow Row)> _lightRows = [];
    private readonly List<LightValueRow> _modeRows = [];
    private bool _lightOldest, _showsNew;
    private string _lightMode = string.Empty, _chosenKey = string.Empty;
    private int _lightShown = LightPage;
    private LightCareerFrame? _frame;
    private HBoxContainer? _lightBody;
    private VBoxContainer? _modeList, _matchSide, _matchList;
    private LightScroll? _matchScroll;
    private LineEdit? _lightSearch;
    private LightButton? _lightRefresh, _lightMore;
    private LightValueRow? _lightOrder;
    private Label? _lightNote;
    private LightMatchPanel? _matchPanel;

    /// <summary>Isolated runs: what the account's history answers.</summary>
    internal IReadOnlyList<OpenScct.Net.Discovery.MatchHistoryEntry>? PreviewCloud { get; init; }

    private void BuildLight()
    {
        _historySelected = true;
        BuildCanvas(responsive: true);
        _frame = new LightCareerFrame(this, PageCanvas, CareerPart.Matches, OpenPart, FocusMatch, ("Enter", "A", "Scoreboard"), ("Tab", string.Empty, "Next group"));
        _frame.Groups = LightGroups;
        _lightBody = new HBoxContainer { Name = "Matches" };
        _frame.Add(_lightBody);
        var nav = new VBoxContainer { Name = "ModeNav" };
        _lightBody.AddChild(nav);
        _modeList = new VBoxContainer { Name = "Modes", SizeFlagsVertical = SizeFlags.ExpandFill };
        nav.AddChild(_modeList);
        AddOrder(nav, "MatchOrder");
        _lightRefresh = new LightButton("Refresh", Refresh, UiLight.Slate) { Text = "Refresh", Alignment = HorizontalAlignment.Left };
        nav.AddChild(_lightRefresh);

        _matchSide = new VBoxContainer { Name = "MatchSide", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightBody.AddChild(_matchSide);
        _lightSearch = new LineEdit { Name = "MatchSearch", PlaceholderText = "Search map, player or server", ClearButtonEnabled = true };
        UiLight.StyleField(_lightSearch);
        _lightSearch.TextChanged += _ => FromTop();
        _matchSide.AddChild(_lightSearch);
        _matchList = new VBoxContainer { Name = "MatchList", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _matchScroll = new LightScroll("MatchScroll", _matchList);
        _matchSide.AddChild(_matchScroll);
        _lightMore = new LightButton("MoreMatches", ShowMore, UiLight.Slate) { Text = "Show more matches", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _matchList.AddChild(_lightMore);
        _lightNote = UiLight.Label("MatchesNote", string.Empty, 17, UiLight.Note);
        _lightNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _matchSide.AddChild(_lightNote);
        AddStatus(_matchSide);
        _matchPanel = new LightMatchPanel(OpenChosen, WatchChosen);
        _lightBody.AddChild(_matchPanel);

        ReadLocal();
        ReadHistory();
        LoadHistoryPage(0);
        FitLight();
        Render();
        FocusMatch();
    }

    private void AddOrder(Container nav, string name)
    {
        _lightOrder = new LightValueRow(name, () =>
        {
            _lightOldest = !_lightOldest;
            FromTop();
        });
        nav.AddChild(_lightOrder);
    }

    /// <summary>What a download or a failed request says, in the library and in Match history.</summary>
    private void AddStatus(Container side)
    {
        var status = new VBoxContainer { Name = "StatusPanel", Visible = false };
        _statusPanel = status;
        side.AddChild(status);
        _status = UiLight.Label("Status", string.Empty, 17, UiLight.Text, UiLight.Semi);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        status.AddChild(_status);
        _progress = new ProgressBar { Name = "DownloadProgress", CustomMinimumSize = new Vector2(0f, 8f), ShowPercentage = false, Visible = false };
        _progress.AddThemeStyleboxOverride("background", UiLight.Fill(UiLight.Ink));
        _progress.AddThemeStyleboxOverride("fill", UiLight.Fill(UiLight.Paper));
        status.AddChild(_progress);
    }

    private void OpenPart(CareerPart part)
    {
        if (part == CareerPart.Matches) FocusMatch();
        else if (part == CareerPart.Achievements) FrontEnd.ShowAchievements(GetTree());
        else FrontEnd.Show(GetTree(), new StatsScreen { AllStats = part == CareerPart.Stats });
    }

    // ---- the list ---------------------------------------------------------------------------------------------------

    private void FromTop()
    {
        _lightShown = LightPage;
        _chosenKey = string.Empty;
        _matchScroll!.ScrollVertical = 0;
        Render();
    }

    private void ShowMore()
    {
        int found = LightItems().Length;
        _showsNew = true;
        _lightShown += LightPage;
        if (found < _lightShown && _cloudMore) LoadHistoryPage(_cloudPage + 1);
        Render();
    }

    private bool Found(HistoryItem item)
    {
        string query = _lightSearch!.Text.Trim();
        RoundScoreboard board = item.Record.Scoreboard;
        return query.Length == 0 || board.Rows.Select(r => r.Name).Concat([board.Map, MapTitle(board.Map), board.Server])
            .Any(t => t.Contains(query, StringComparison.CurrentCultureIgnoreCase));
    }

    private HistoryItem[] LightItems()
    {
        IEnumerable<HistoryItem> items = AllHistory().Where(i => (_lightMode.Length == 0 || ModeName(i.Record.Scoreboard.Mode) == _lightMode) && Found(i));
        return [.. _lightOldest ? items.OrderBy(i => i.Record.Scoreboard.StartedUtc) : items.OrderByDescending(i => i.Record.Scoreboard.StartedUtc)];
    }

    private HistoryItem? Chosen() => LightItems().FirstOrDefault(i => ScoreboardArchive.Identity(i.Record) == _chosenKey);

    private void RenderLight()
    {
        HistoryItem[] found = [.. AllHistory().Where(Found)], items = LightItems();
        ShowModes([.. found.Select(i => ModeName(i.Record.Scoreboard.Mode))]);
        Control? focus = GetViewport().GuiGetFocusOwner();
        bool onMore = focus == _lightMore, onRow = _lightRows.Any(r => r.Row == focus);
        int before = _lightRows.Count;
        foreach ((_, LightMatchRow row) in _lightRows)
        {
            _matchList!.RemoveChild(row);
            row.QueueFree();
        }

        _lightRows.Clear();
        foreach (HistoryItem item in items.Take(_lightShown))
        {
            RoundScoreboard board = item.Record.Scoreboard;
            string key = ScoreboardArchive.Identity(item.Record);
            var row = new LightMatchRow("Match" + _lightRows.Count, CareerModel.Match(item.Record), Spoken(board.Map), ModeName(board.Mode) + (board.Practice ? ", practice" : string.Empty),
                MapImages.Preview(_maps, board.Map), OpenChosen, tall: true) { Chosen = () => Choose(key) };
            row.SetMeta("fact", Spoken(board.Map) + ", " + LightMatchPanel.Played(board));
            _lightRows.Add((key, row));
            _matchList!.AddChild(row);
            if (_frame!.Size is { } size) row.Fit(size);
        }

        bool loading = _historyRequest is not null;
        _matchList!.MoveChild(_lightMore!, -1);
        _lightMore!.Visible = items.Length > _lightShown || (_cloudMore && !loading);
        if (!_lightRows.Any(r => r.Key == _chosenKey)) _chosenKey = _lightRows.FirstOrDefault().Key ?? string.Empty;
        // Without a match the note stands where the list was.
        _matchScroll!.Visible = _lightRows.Count > 0 || _lightMore.Visible;
        _frame!.Keys.Unused = _lightRows.Count > 0 ? string.Empty : "Enter";
        ShowChosen();
        _lightOrder!.Set("Order", _lightOldest ? "Oldest" : "Newest");
        _lightRefresh!.Text = loading ? "Refreshing…" : "Refresh";
        _lightNote!.Text = _historyError ?? ScoreboardHistory.LastError ?? (loading ? "Looking for your account’s matches…"
            : found.Length == 0 && _lightSearch!.Text.Trim().Length > 0 ? "No match has that map, player or server."
            : items.Length == 0 ? "No matches yet. Play one, online or against bots, and its scoreboard stays here."
            : _historyIdentity.Account == 0 ? "The matches of this PC. Sign in to add your account’s." : "The matches of this PC and your account.");
        if (onMore && _showsNew && _lightRows.Count > before)
        {
            _showsNew = false;
            _lightRows[before].Row.GrabFocus();
        }
        else if (onRow || (onMore && !_lightMore.Visible)) FocusMatch();
    }

    /// <summary>The kinds of match in the list, with how many there are.</summary>
    private void ShowModes(string[] found)
    {
        (string Mode, int Count)[] modes = [(string.Empty, found.Length), .. found.GroupBy(m => m).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.Count()))];
        if (_lightMode.Length > 0 && !modes.Any(m => m.Mode == _lightMode)) modes = [.. modes, (_lightMode, 0)];
        while (_modeRows.Count < modes.Length)
        {
            LightValueRow? row = null;
            row = new LightValueRow("Mode" + _modeRows.Count, () =>
            {
                _lightMode = row!.GetMeta("mode").AsString();
                FromTop();
            });
            _modeRows.Add(row);
            _modeList!.AddChild(row);
            if ((_frame?.Size ?? _library?.Size) is { } size) row.Fit(size == PlayRowSize.Compact);
        }

        for (int i = 0; i < _modeRows.Count; i++)
        {
            _modeRows[i].Visible = i < modes.Length;
            if (i >= modes.Length) continue;
            _modeRows[i].SetMeta("mode", modes[i].Mode);
            _modeRows[i].Set(modes[i].Mode.Length == 0 ? "All" : modes[i].Mode, modes[i].Count.ToString("N0", CultureInfo.InvariantCulture));
            _modeRows[i].Mark(modes[i].Mode == _lightMode ? LightEdge.Left : LightEdge.None);
        }
    }

    private string Spoken(string map) => MenuSessions.Spoken(MapTitle(map));

    private void Choose(string key)
    {
        if (_chosenKey == key) return;
        _chosenKey = key;
        ShowChosen();
    }

    private void ShowChosen()
    {
        foreach ((string key, LightMatchRow row) in _lightRows) row.Mark(key == _chosenKey ? LightEdge.Left : LightEdge.None);
        HistoryItem? item = Chosen();
        _matchPanel!.Visible = item is not null;
        if (item is null) return;
        RoundScoreboard board = item.Record.Scoreboard;
        DemoEntry? demo = FindHistoryDemo(board.RoundId);
        bool playable = demo?.Header.ProtocolHash == _protocol;
        string note = demo is null ? OnlineDemoNote(board) : playable ? "The demo is saved on this PC." : "Its demo needs the game version it was recorded with.";
        bool download = demo is null && RoundDemo(board.RoundId) is { } online && Playable(online);
        _matchPanel.Show(CareerModel.Match(item.Record), item.Record, Spoken(board.Map), ModeName(board.Mode), Duration(TimeSpan.FromSeconds(Math.Max(0, board.ElapsedSeconds))),
            MapImages.Preview(_maps, board.Map), note, demo: playable ? "Watch demo" : !download ? null : _download is null ? "Download" : "Loading…", busy: _detailsRequest is not null);
    }

    private void OpenChosen()
    {
        if (Chosen() is { } item) OpenHistory(item);
    }

    private void WatchChosen()
    {
        if (Chosen() is not { } item) return;
        if (FindHistoryDemo(item.Record.Scoreboard.RoundId) is not { } demo) DownloadChosen(item.Record.Scoreboard);
        else if (demo.Header.ProtocolHash == _protocol) DemoLibrary.Watch(GetTree(), demo.Path);
    }

    // ---- layout and keys --------------------------------------------------------------------------------------------

    private void FocusMatch() => (_lightRows.FirstOrDefault(r => r.Key == _chosenKey).Row ?? (Control)_frame!.Head.Current).GrabFocus();

    private IEnumerable<(Control Entry, Control[] Parts)> LightGroups()
    {
        yield return (_modeRows.FirstOrDefault(r => r.Visible && r.GetMeta("mode").AsString() == _lightMode) ?? _modeRows[0], [_modeList!]);
        yield return (_lightOrder!, [_lightOrder!, _lightRefresh!]);
        yield return (_lightSearch!, [_lightSearch!]);
        if (_lightRows.Count > 0)
        {
            yield return (_lightRows.FirstOrDefault(r => r.Key == _chosenKey).Row ?? _lightRows[0].Row, [_matchScroll!]);
            yield return (_matchPanel!.Scoreboard, [_matchPanel]);
        }
    }

    private void FitLight()
    {
        bool changed = _frame!.Fit(LayoutSize);
        PlayRowSize size = _frame.Size!.Value;
        _matchPanel!.Fit(size, LayoutSize.Y);
        if (!changed) return;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        _lightBody!.AddThemeConstantOverride("separation", compact ? 10 : 28);
        var nav = (VBoxContainer)_modeList!.GetParent();
        nav.CustomMinimumSize = new Vector2(compact ? 172f : medium ? 200f : 226f, 0f);
        foreach (VBoxContainer list in new[] { nav, _modeList }) list.AddThemeConstantOverride("separation", compact ? 2 : 4);
        foreach (LightValueRow row in _modeRows) row.Fit(compact);
        _lightOrder!.Fit(compact);
        LightCareerFrame.FitButton(_lightRefresh!, compact);
        LightCareerFrame.FitButton(_lightMore!, compact);
        _matchSide!.AddThemeConstantOverride("separation", compact ? 6 : 12);
        _matchList!.AddThemeConstantOverride("separation", compact ? 4 : 6);
        _lightSearch!.CustomMinimumSize = new Vector2(0f, compact ? 36f : 46f);
        _lightSearch.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
        foreach (Label label in new[] { _lightNote!, _status }) label.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 17);
        foreach ((_, LightMatchRow row) in _lightRows) row.Fit(size);
    }

    private void ProcessLight()
    {
        if (_library is not null)
        {
            FitDemos();
            _library.Process();
            return;
        }

        FitLight();
        _frame!.Process();
    }

    public override void _Input(InputEvent @event)
    {
        _frame?.Input(@event);
        _library?.Input(@event);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_frame is { } frame) frame.Escape(@event);
        else if (_library is { } library) library.Escape(@event);
        else base._UnhandledKeyInput(@event);
    }
}
