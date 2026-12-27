using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScctGame.Online;
using OpenScctGame.Play.Demo;
using LocalDemo = OpenScctGame.Play.Demo.DemoEntry;
using OnlineDemo = OpenScct.Net.Discovery.DemoEntry;

namespace OpenScctGame.UI;

/// <summary>
/// The Demos library in the "In the light" look (docs/MENUS.md): the kinds of match and the switches at the left, the demos,
/// and the chosen one with what can be done with it. The files, the downloads and the online list are those of the other look.
/// </summary>
public partial class DemosScreen
{
    private static readonly string[] StorageNames = ["All", "Saved", "Downloads"];

    private readonly List<(string Key, LightLibraryRow Row)> _demoRows = [];
    private LightLibraryFrame? _library;
    private int _storageShown, _chosenAt;
    private LightScroll? _modeScroll;
    private LightValueRow? _storageRow, _recordRow;
    private LightButton? _folderRow, _resetButton, _emptyAction, _watchDemo, _keepDemo, _boardButton, _deleteDemo, _pageBack, _pageOn;
    private HBoxContainer? _searchLine, _pageLine, _toolLine;
    private VBoxContainer? _emptyDemos;
    private Label? _emptyTitle, _emptyWords, _pageWords;
    private Action _emptyPress = static () => { };
    private LightDetailPanel? _demoPanel;

    /// <summary>One demo of either list.</summary>
    private sealed record LibraryDemo(string Key, string Map, string Mode, DateTimeOffset When, TimeSpan Length, string Server,
        (string Name, int Team)[] Players, long Bytes, bool Playable, string Version, bool Cached, LocalDemo? Local, OnlineDemo? Online);

    /// <summary>Why the online list has something to show or not.</summary>
    internal enum RecentState { Ready, NoServer, SignedOut, Loading, Failed }

    /// <summary>Isolated runs: how the online list is doing, why the folder cannot be read, the other pages, and a download that touches nothing.</summary>
    internal RecentState? PreviewRecentState { get; init; }

    internal string? PreviewLocalError { get; init; }

    internal Func<int, DemoListResponse>? PreviewPages { get; init; }

    internal Func<OnlineDemo, Action<long>, Task<string>>? PreviewDownload { get; init; }

    private void BuildLibrary()
    {
        _light = true;
        BuildCanvas(responsive: true);
        _library = new LightLibraryFrame(this, PageCanvas, "Demos",
            [("LocalTab", "On this PC", () => SelectDemos(false)), ("RecentTab", "Recent online", () => SelectDemos(true)), ("HistoryTab", "Match history", SelectHistory)],
            FocusDemo, ("Enter", "A", "Watch"), ("Tab", string.Empty, "Next group"));
        _library.Groups = DemoGroups;
        _library.List = () => (_matchScroll!, [.. _demoRows.Select(r => (Control)r.Row)]);
        _lightBody = new HBoxContainer { Name = "Library" };
        _library.Add(_lightBody);

        var nav = new VBoxContainer { Name = "DemoNav" };
        _lightBody.AddChild(nav);
        _library.Column = nav;
        _modeList = new VBoxContainer { Name = "Modes", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _modeScroll = new LightScroll("ModeScroll", _modeList);
        nav.AddChild(_modeScroll);
        _storageRow = new LightValueRow("DemoStorage", () =>
        {
            _storageShown = (_storageShown + 1) % StorageNames.Length;
            FromTop();
        }) { TooltipText = "Saved demos stay on this PC. Downloads go after 7 days unless you keep them." };
        nav.AddChild(_storageRow);
        AddOrder(nav, "DemoOrder");
        _recordRow = new LightValueRow("DemoRecording", () => SaveDemos(!OnlineSettings.Current.RecordDemos)) { TooltipText = DemoRecordingText.Tooltip };
        nav.AddChild(_recordRow);
        _folderRow = new LightButton("OpenFolder", OpenFolder, UiLight.Slate)
        {
            Text = "Open folder", SizeFlagsHorizontal = SizeFlags.ExpandFill, TooltipText = "Copy .scctdemo files from others here, then select Refresh.",
        };
        _toolLine = new HBoxContainer { Name = "Tools" };
        nav.AddChild(_toolLine);
        _toolLine.AddChild(_folderRow);
        _lightRefresh = new LightButton("Refresh", Refresh, UiLight.Slate) { Text = "Refresh", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _toolLine.AddChild(_lightRefresh);

        _matchSide = new VBoxContainer { Name = "DemoSide", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _lightBody.AddChild(_matchSide);
        _searchLine = new HBoxContainer { Name = "SearchLine" };
        _matchSide.AddChild(_searchLine);
        _lightSearch = new LineEdit
        {
            Name = "DemoSearch", PlaceholderText = "Search map, player or server", ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AccessibilityName = "Search demos", TooltipText = "Search by map, mode, player, server or file name.",
        };
        UiLight.StyleField(_lightSearch);
        _lightSearch.TextChanged += _ => FromTop();
        _searchLine.AddChild(_lightSearch);
        _resetButton = new LightButton("ClearFilters", ResetLibrary, UiLight.Slate) { Text = "Show all" };
        _searchLine.AddChild(_resetButton);
        _matchList = new VBoxContainer { Name = "DemoList", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _matchScroll = new LightScroll("DemoScroll", _matchList);
        _matchSide.AddChild(_matchScroll);
        _lightMore = new LightButton("MoreDemos", () =>
        {
            _showsNew = true;
            _lightShown += LightPage;
            Render();
        }, UiLight.Slate) { Text = "Show more demos", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _matchList.AddChild(_lightMore);

        _emptyDemos = new VBoxContainer { Name = "EmptyDemos", SizeFlagsVertical = SizeFlags.ExpandFill, Visible = false };
        _matchSide.AddChild(_emptyDemos);
        _emptyTitle = UiLight.Label("EmptyTitle", string.Empty, 24, UiLight.Text, UiLight.Bold);
        _emptyWords = UiLight.Label("EmptyMessage", string.Empty, 18, UiLight.Note);
        foreach (Label label in new[] { _emptyTitle, _emptyWords })
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _emptyDemos.AddChild(label);
        }

        _emptyAction = new LightButton("EmptyAction", () => _emptyPress(), UiLight.Slate) { SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        _emptyDemos.AddChild(_emptyAction);

        _pageLine = new HBoxContainer { Name = "DemoPagination", Visible = false };
        _matchSide.AddChild(_pageLine);
        _pageBack = new LightButton("PreviousPage", () => TurnPage(-1), UiLight.Slate) { Text = "Previous page" };
        _pageWords = UiLight.Label("PageNumber", string.Empty, 17, UiLight.Note);
        _pageWords.HorizontalAlignment = HorizontalAlignment.Center;
        _pageWords.VerticalAlignment = VerticalAlignment.Center;
        _pageWords.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _pageWords.SizeFlagsVertical = SizeFlags.Fill;
        _pageOn = new LightButton("NextPage", () => TurnPage(1), UiLight.Slate) { Text = "Next page" };
        foreach (Control part in new Control[] { _pageBack, _pageWords, _pageOn }) _pageLine.AddChild(part);
        _lightNote = UiLight.Label("DemosNote", string.Empty, 17, UiLight.Note);
        _lightNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _matchSide.AddChild(_lightNote);
        AddStatus(_matchSide);

        _demoPanel = new LightDetailPanel("DemoPanel");
        _watchDemo = _demoPanel.Add(0, "Watch", "Watch demo", WatchDemo);
        _keepDemo = _demoPanel.Add(0, "Keep", "Keep", KeepDemo);
        _boardButton = _demoPanel.Add(1, "Scoreboard", "Scoreboard", ShowDemoBoard);
        _deleteDemo = _demoPanel.Add(1, "Delete", "Delete", () =>
        {
            if (ChosenDemo() is { Local: { } local }) ConfirmDelete(local);
        });
        _lightBody.AddChild(_demoPanel);

        if (Previewing) _online = PreviewPages?.Invoke(0) ?? PreviewRecent ?? new DemoListResponse();
        else
        {
            try { DemoLibrary.PruneCache(TimeSpan.FromDays(7)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ShowError("Could not clean the demo cache: " + e.Message); }
        }

        ReadLocal();
        ReadHistory();
        FitDemos();
        Render();
        FocusDemo();
    }

    // ---- what is listed ---------------------------------------------------------------------------------------------

    private RecentState Recent => Previewing ? PreviewRecentState ?? RecentState.Ready
        : !AccountService.HasMaster ? RecentState.NoServer
        : !AccountSettings.Current.SignedIn ? RecentState.SignedOut
        : _listing is not null ? RecentState.Loading
        : _listingError is not null ? RecentState.Failed : RecentState.Ready;

    private IEnumerable<LibraryDemo> LibraryDemos()
    {
        if (!_recentSelected)
            return _local.Select(item => new LibraryDemo(item.Entry.Path, item.Entry.Header.Map, KnownMode(LocalMode(item.Entry)), item.Entry.Recorded, item.Entry.Duration,
                item.Entry.Header.ServerName, [.. item.Entry.Index.Players.Select(p => (p.Name, (int)p.Team))], item.Entry.Bytes, item.Entry.Header.ProtocolHash == _protocol,
                item.Entry.Header.GameVersion, item.Cached, item.Entry, null));
        if (Recent != RecentState.Ready) return [];
        string protocol = MasterApi.Hex(_protocol);
        return (_online?.Demos ?? []).Select(d => new LibraryDemo("online:" + d.Id.ToString(CultureInfo.InvariantCulture), d.Map, ModeName(d.Mode), d.Time, TimeSpan.FromSeconds(d.DurationSeconds),
            d.ServerName, [.. d.Players.Select(p => (p.Name, (int)p.Team))], d.Size, string.Equals(d.NetVersion, protocol, StringComparison.OrdinalIgnoreCase),
            d.GameVersion, false, null, d));
    }

    /// <summary>The spelling the online list has, so both lists count the same kinds.</summary>
    private static string KnownMode(string mode) =>
        Enumerable.Range(0, 8).Select(ModeName).FirstOrDefault(m => string.Equals(m, mode, StringComparison.OrdinalIgnoreCase)) ?? mode;

    private bool FoundDemo(LibraryDemo demo)
    {
        if (!_recentSelected && ((_storageShown == 1 && demo.Cached) || (_storageShown == 2 && !demo.Cached))) return false;
        string query = _lightSearch!.Text.Trim();
        return query.Length == 0 || demo.Players.Select(p => p.Name).Concat([demo.Mode, demo.Map, MapTitle(demo.Map), demo.Server, demo.Local?.FileName ?? string.Empty])
            .Any(t => t.Contains(query, StringComparison.CurrentCultureIgnoreCase));
    }

    private LibraryDemo? ChosenDemo() => LibraryDemos().FirstOrDefault(d => d.Key == _chosenKey);

    private void SelectDemos(bool recent)
    {
        _recentSelected = recent;
        _library!.Show(recent ? 1 : 0);
        FromTop();
        if (recent && _online is null && _listing is null) LoadRecent(0);
    }

    private void ResetLibrary()
    {
        _lightSearch!.Text = _lightMode = string.Empty;
        _storageShown = 0;
        _lightOldest = false;
        FromTop();
        FocusDemo();
    }

    private void TurnPage(int by)
    {
        _chosenKey = string.Empty;
        _matchScroll!.ScrollVertical = 0;
        LoadRecent(Math.Max(0, (_online?.Page ?? 0) + by));
    }

    private void SaveDemos(bool save)
    {
        OnlineSettings.Current.RecordDemos = save;
        Error saved = OnlineSettings.Current.Save();
        Render();
        if (saved != Error.Ok) ShowError("The choice could not be saved: " + saved);
    }

    private void RenderLibrary()
    {
        LibraryDemo[] all = [.. LibraryDemos()], found = [.. all.Where(FoundDemo)];
        ShowModes([.. found.Select(d => d.Mode)]);
        IEnumerable<LibraryDemo> kind = found.Where(d => _lightMode.Length == 0 || d.Mode == _lightMode);
        LibraryDemo[] items = [.. _lightOldest ? kind.OrderBy(d => d.When) : kind.OrderByDescending(d => d.When)];
        Control? focus = GetViewport().GuiGetFocusOwner();
        bool onMore = focus == _lightMore, onRow = _demoRows.Any(r => r.Row == focus), onEmpty = focus == _emptyAction, onReset = focus == _resetButton;
        int before = _demoRows.Count;
        foreach ((_, LightLibraryRow row) in _demoRows)
        {
            _matchList!.RemoveChild(row);
            row.QueueFree();
        }

        _demoRows.Clear();
        foreach (LibraryDemo demo in items.Take(_lightShown))
        {
            string key = demo.Key;
            var row = new LightLibraryRow("Demo" + _demoRows.Count, key, () => ChooseDemo(key), WatchDemo);
            row.Set(Spoken(demo.Map), demo.Mode + ", " + Duration(demo.Length), !demo.Playable ? "Other version" : demo.Online is { } online ? Left(online) : demo.Cached ? "Download" : "Saved",
                CareerModel.Day(demo.When, DateTimeOffset.UtcNow));
            row.Load(MapImages.Preview(_maps, demo.Map));
            _demoRows.Add((key, row));
            _matchList!.AddChild(row);
            if (_library!.Size is { } size) row.Fit(size);
        }

        _matchList!.MoveChild(_lightMore!, -1);
        _lightMore!.Visible = items.Length > _lightShown;
        // After a deletion the next demo takes its place.
        if (!_demoRows.Any(r => r.Key == _chosenKey)) _chosenKey = _chosenKey.Length == 0 || _demoRows.Count == 0 ? _demoRows.FirstOrDefault().Key ?? string.Empty
            : _demoRows[Math.Min(_chosenAt, _demoRows.Count - 1)].Key;
        _matchScroll!.Visible = _demoRows.Count > 0;
        ShowEmpty(all.Length, items.Length);
        _storageRow!.Visible = !_recentSelected;
        _storageRow.Set("Storage", StorageNames[_storageShown]);
        _lightOrder!.Set("Order", _lightOldest ? "Oldest" : "Newest");
        bool saves = OnlineSettings.Current.RecordDemos, loading = _recentSelected && Recent == RecentState.Loading;
        _recordRow!.Set("Save demos", saves ? "On" : "Off");
        _lightRefresh!.Text = loading ? "Asking…" : "Refresh";
        _resetButton!.Visible = _lightSearch!.Text.Length > 0 || _lightMode.Length > 0 || _lightOldest || (_storageShown != 0 && !_recentSelected);
        int pageSize = Math.Max(1, _online?.PageSize ?? 1), page = _online?.Page ?? 0, total = _online?.Total ?? 0;
        int pages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        _pageLine!.Visible = _recentSelected && pages > 1 && Recent is RecentState.Ready or RecentState.Loading;
        _pageWords!.Text = string.Create(CultureInfo.InvariantCulture, $"Page {page + 1} of {pages}");
        _pageBack!.Disabled = loading || page == 0;
        _pageOn!.Disabled = loading || page + 1 >= pages;
        _lightNote!.Text = !_recentSelected ? saves ? "New rounds are saved here. Stay connected after an online round until its demo has arrived."
                : "New rounds are not saved. Turn Save demos on to keep them, whoever hosts."
            : Recent != RecentState.Ready || all.Length == 0 ? string.Empty
            : pages > 1 ? "Online demos stay for 7 days. The search covers this page." : "Online demos stay for 7 days.";
        _lightNote.Visible = _lightNote.Text.Length > 0;
        ShowDemo();
        if (onMore && _showsNew && _demoRows.Count > before)
        {
            _showsNew = false;
            _demoRows[before].Row.GrabFocus();
        }
        else if (onRow || (onMore && !_lightMore.Visible) || (onEmpty && !_emptyAction!.IsVisibleInTree()) || (onReset && !_resetButton.Visible)) FocusDemo();
    }

    private void ShowEmpty(int all, int shown)
    {
        _emptyDemos!.Visible = shown == 0;
        if (shown > 0) return;
        (string title, string words, string action, Action press) = !_recentSelected ? (_localError, all) switch
        {
            ({ } error, _) => ("The demos folder cannot be read", error, "Try again", (Action)Refresh),
            (_, 0) => ("No demos yet", "With Save demos on, every round you play is kept here. Recent online has rounds from trusted servers.", "Recent online", () => SelectDemos(true)),
            _ => ("No demo matches", "Try other words or show all demos.", "Show all demos", ResetLibrary),
        }
        : (Recent, all) switch
        {
            (RecentState.NoServer, _) => ("No session server is set", "Choose one on the Play page to see recent rounds.", "Open Play", () => FrontEnd.ShowServerBrowser(GetTree())),
            (RecentState.SignedOut, _) => ("Sign in to see recent rounds", "The demos on this PC need no account.", "Sign in", () => FrontEnd.ShowAccount(GetTree())),
            (RecentState.Loading, _) => ("Loading recent rounds…", "The session server sends its list.", string.Empty, () => { }),
            (RecentState.Failed, _) => ("Recent rounds did not load", _listingError ?? "The session server did not answer.", "Try again", () => LoadRecent(_online?.Page ?? 0)),
            (_, 0) => ("No recent demos", "Rounds recorded on trusted servers appear here. The demos on this PC can still be watched.", "On this PC", () => SelectDemos(false)),
            _ => ("No demo on this page matches", "Try other words, show all demos or turn the page.", "Show all demos", ResetLibrary),
        };
        _emptyTitle!.Text = title;
        _emptyWords!.Text = words;
        _emptyAction!.Text = action;
        _emptyAction.Visible = action.Length > 0;
        _emptyPress = press;
        _emptyAction.Target(title);
    }

    private static string Left(OnlineDemo demo)
    {
        double days = (demo.Expires - DateTimeOffset.UtcNow).TotalDays;
        return days <= 0 ? "Expired" : days < 1 ? "Last day" : string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Ceiling(days)} days left");
    }

    // ---- the chosen demo --------------------------------------------------------------------------------------------

    private void ChooseDemo(string key)
    {
        if (_chosenKey == key) return;
        _chosenKey = key;
        ShowDemo();
    }

    private void ShowDemo()
    {
        foreach ((string key, LightLibraryRow row) in _demoRows) row.Mark(key == _chosenKey ? LightEdge.Left : LightEdge.None);
        _chosenAt = Math.Max(0, _demoRows.FindIndex(r => r.Key == _chosenKey));
        LibraryDemo? demo = _demoRows.Count > 0 ? ChosenDemo() : null;
        _library!.Keys.Unused = demo is { Playable: true } ? string.Empty : "Enter";
        _demoPanel!.Visible = demo is not null;
        if (demo is null) return;
        RoundScoreboard? board = demo.Local?.Index.Scoreboard;
        var notes = new List<string>();
        if (!demo.Playable) notes.Add(demo.Version.Length > 0 ? $"It only plays in game version {demo.Version}." : "It only plays in the game version that recorded it.");
        if (demo.Cached) notes.Add("It goes after 7 days unless you keep it.");
        if (demo.Online is not null) notes.Add(demo.Playable ? "Watch downloads it first. Keep saves a copy without opening it." : "Keep saves a copy.");
        else if (board is null) notes.Add("It has no scoreboard.");
        _demoPanel.Show(Spoken(demo.Map), (demo.Online is { } online ? Left(online) : demo.Cached ? "Download" : "Saved on this PC") + ", " + Bytes(demo.Bytes),
            MapImages.Wide(_maps, demo.Map), "There is no picture of this map",
            [
                ("Mode", demo.Mode + ", " + Duration(demo.Length)), ("Played", demo.When.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)),
                ("Server", string.IsNullOrWhiteSpace(demo.Server) ? "Local recording" : demo.Server), ("File", demo.Local?.FileName ?? string.Empty),
            ], string.Join(" ", notes));
        _demoPanel.Players(demo.Players);
        bool busy = _download is not null;
        _demoPanel.Offer(() =>
        {
            _watchDemo!.Visible = demo.Playable;
            _keepDemo!.Visible = demo.Cached || demo.Online is not null;
            _watchDemo.Disabled = _keepDemo.Disabled = busy && demo.Online is not null;
            _boardButton!.Visible = board is not null;
            _deleteDemo!.Visible = demo.Local is not null;
        }, _demoRows[_chosenAt].Row);
    }

    private void WatchDemo()
    {
        if (ChosenDemo() is not { Playable: true } demo) return;
        if (demo.Online is { } online) StartDownload(online, keep: false);
        else DemoLibrary.Watch(GetTree(), demo.Key);
    }

    private void KeepDemo()
    {
        if (ChosenDemo() is not { } demo) return;
        if (demo.Online is { } online) StartDownload(online, keep: true);
        else if (demo.Local is { } local) Keep(local);
    }

    private void ShowDemoBoard()
    {
        if (ChosenDemo() is not { Local: { } local } demo || local.Index.Scoreboard is not { } board) return;
        RoundScoreboardDialog.Open(this, board, watch: demo.Playable ? () => DemoLibrary.Watch(GetTree(), local.Path) : null,
            replayStatus: demo.Playable ? "Replay saved on this computer" : "Replay requires its original game protocol", maps: _maps);
    }

    private string LightDeleteQuestion(LocalDemo entry) =>
        $"Delete this demo of {Spoken(entry.Header.Map)}?\n\n{entry.Recorded.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)}\n{entry.FileName}\n\nThis removes it from this PC for good.";

    private string LightDownload(long received, long total) =>
        total > 0 ? $"Downloading {_downloadMap}, {Bytes(received)} of {Bytes(total)}" : $"Downloading {_downloadMap}, {Bytes(received)}";

    // ---- layout and keys --------------------------------------------------------------------------------------------

    private void FocusDemo()
    {
        Control target = _demoRows.FirstOrDefault(r => r.Key == _chosenKey).Row ?? (_emptyAction!.IsVisibleInTree() ? _emptyAction : (Control)_library!.Current);
        target.GrabFocus();
    }

    private IEnumerable<(Control Entry, Control[] Parts)> DemoGroups()
    {
        yield return (_modeRows.FirstOrDefault(r => r.Visible && r.GetMeta("mode").AsString() == _lightMode) ?? _modeRows[0], [_modeScroll!]);
        yield return (_recentSelected ? _lightOrder! : _storageRow!, [_storageRow!, _lightOrder!, _recordRow!, _toolLine!]);
        yield return (_lightSearch!, [_searchLine!]);
        if (_demoRows.Count > 0)
        {
            yield return (_demoRows[_chosenAt].Row, [_matchScroll!]);
            if (_demoPanel!.Entry is { } action) yield return (action, [_demoPanel]);
        }

        yield return (_emptyAction!, [_emptyDemos!]);
        yield return (_pageOn!.Disabled ? _pageBack! : _pageOn, [_pageLine!]);
    }

    private void FitDemos()
    {
        bool changed = _library!.Fit(LayoutSize);
        PlayRowSize size = _library.Size!.Value;
        _demoPanel!.Fit(size, LayoutSize.Y);
        if (!changed) return;
        bool compact = size == PlayRowSize.Compact, medium = size == PlayRowSize.Medium;
        _lightBody!.AddThemeConstantOverride("separation", compact ? 10 : 28);
        var nav = (VBoxContainer)_modeScroll!.GetParent();
        nav.CustomMinimumSize = new Vector2(compact ? 172f : medium ? 216f : 226f, 0f);
        foreach (VBoxContainer list in new[] { nav, _modeList! }) list.AddThemeConstantOverride("separation", compact ? 2 : 4);
        foreach (LightValueRow row in _modeRows.Concat([_storageRow!, _lightOrder!, _recordRow!])) row.Fit(compact);
        foreach (LightButton button in new[] { _folderRow!, _lightRefresh!, _lightMore!, _resetButton!, _emptyAction!, _pageBack!, _pageOn! }) LightCareerFrame.FitButton(button, compact);
        _toolLine!.AddThemeConstantOverride("separation", compact ? 2 : 4);
        foreach (LightButton tool in new[] { _folderRow!, _lightRefresh! })
        {
            tool.Padding = compact ? 6f : 8f;
            tool.Relight();
        }

        _matchSide!.AddThemeConstantOverride("separation", compact ? 6 : 12);
        _matchList!.AddThemeConstantOverride("separation", compact ? 4 : 6);
        _searchLine!.AddThemeConstantOverride("separation", compact ? 4 : 6);
        _emptyDemos!.AddThemeConstantOverride("separation", compact ? 6 : 10);
        _lightSearch!.CustomMinimumSize = new Vector2(0f, compact ? 36f : 46f);
        _lightSearch.AddThemeFontSizeOverride("font_size", compact ? 15 : 18);
        _emptyTitle!.AddThemeFontSizeOverride("font_size", compact ? 18 : medium ? 22 : 26);
        foreach (Label label in new[] { _lightNote!, _status, _emptyWords!, _pageWords! }) label.AddThemeFontSizeOverride("font_size", compact ? 13 : medium ? 15 : 17);
        foreach ((_, LightLibraryRow row) in _demoRows) row.Fit(size);
    }
}
