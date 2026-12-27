using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;

namespace OpenScctGame.UI;

/// <summary>
/// What's new and the announcement in the "In the light" look (docs/MENUS.md): the releases at the left with the chosen
/// one's notes beside them, or the announcement alone.
/// </summary>
public partial class DashboardDetailsScreen
{
    private readonly List<LightReleaseRow> _releaseRows = [];
    private bool _light;
    private LightPageFrame? _frame;
    private VBoxContainer? _releaseList, _notesSide;
    private Label? _releaseTitle, _releaseFacts, _releaseNotes;
    private LightButton? _releaseLink, _allReleases;
    private ChangelogEntry[] _releases = [];
    private string _releaseTag = string.Empty;

    protected override Vector2 ResponsiveReference => _light ? new(1600f, 900f) : base.ResponsiveReference;

    /// <summary>Isolated runs: where the links go instead of the browser.</summary>
    internal Action<string>? PreviewLink { get; init; }

    private void BuildLight()
    {
        _light = true;
        BuildCanvas(responsive: true);
        _frame = new LightPageFrame(this, PageCanvas, IsAnnouncement ? "Announcement" : "What’s new", new LightTopBar(LightTab.Home, Back), Back,
            IsAnnouncement ? [("Page Up / Down", "Right stick", "Scroll")] : [("Page Up / Down", "Right stick", "Scroll"), ("Enter", "A", "Select"), ("Tab", string.Empty, "Next group")]);
        if (IsAnnouncement) BuildAnnouncement();
        else BuildReleases();
        AddChild(_frame);
        _data = MenuDashboardService.Get(GetTree());
        _data.Changed += Refresh;
        _watch = _data.Watch();
        Refresh();
        _frame.FitPage();
        _frame.Enter();
    }

    private void BuildAnnouncement()
    {
        _frame!.Behind.AddChild(new LightBackdrop(MainMenu.LightPicture(GetTree())));
        var column = new VBoxContainer { Name = "Announcement", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _announcement = _frame.Text(column, "AnnouncementText", string.Empty, (18, 22, 26), UiLight.Text);
        _status = _frame.Note(column, "FeedStatus", string.Empty);
        _frame.Gap(column, 12, 16, 20);
        _scroll = new LightScroll("NoticeScroll", column) { SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        _frame.Fit(s => _scroll.CustomMinimumSize = new Vector2(LightPageFrame.Pick(s, 560f, 680f, 820f), 0f));
        _frame.Add(_scroll);
        _frame.Enter = () => _frame.Keys.BackButton.GrabFocus();
    }

    private void BuildReleases()
    {
        var body = new HBoxContainer { Name = "Changelog" };
        _frame!.Gap(body, 12, 24, 28);
        _frame.Add(body);
        var nav = new VBoxContainer { Name = "ReleaseNav" };
        _frame.Gap(nav, 2, 4, 4);
        _frame.Fit(s => nav.CustomMinimumSize = new Vector2(LightPageFrame.Pick(s, 196f, 250f, 330f), 0f));
        body.AddChild(nav);
        _releaseList = new VBoxContainer { Name = "Releases" };
        _frame.Gap(_releaseList, 2, 4, 4);
        nav.AddChild(_releaseList);
        _status = _frame.Note(nav, "FeedStatus", string.Empty);
        nav.AddChild(new Control { Name = "Gap", SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });
        _allReleases = _frame.Button(nav, "AllReleases", "All releases on GitHub", () => OpenPage(ReleasesUrl));
        _allReleases.Alignment = HorizontalAlignment.Left;
        _allReleases.TooltipText = "Opens your browser";

        _notesSide = _frame.Panel(body, "ReleasePanel");
        ((Control)_notesSide.GetParent()).SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _releaseTitle = _frame.Text(_notesSide, "ReleaseTitle", string.Empty, (19, 24, 28), UiLight.Text, UiLight.Bold);
        _releaseFacts = _frame.Text(_notesSide, "ReleaseFacts", string.Empty, (14, 16, 18), UiLight.Dim);
        var words = new VBoxContainer { Name = "Notes", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _releaseNotes = _frame.Text(words, "ReleaseNotes", string.Empty, (15, 17, 20), UiLight.Text);
        _scroll = new LightScroll("NotesScroll", _frame.Measured(words, 630, 715, 840));
        _notesSide.AddChild(_scroll);
        _releaseLink = _frame.Button(_notesSide, "ReleaseLink", "View on GitHub", () => OpenPage(ReleasesUrl + "/tag/" + Uri.EscapeDataString(_releaseTag)), UiLight.Line);
        _releaseLink.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _releaseLink.TooltipText = "Opens your browser";
        _frame.Enter = () => ((Control?)_releaseRows.FirstOrDefault(r => r.Tag == _releaseTag) ?? _frame.Keys.BackButton).GrabFocus();
        _frame.Groups = ReleaseGroups;
    }

    private IEnumerable<(Control Entry, Control[] Parts)> ReleaseGroups()
    {
        if (_releaseRows.Count > 0)
        {
            yield return (_releaseRows.FirstOrDefault(r => r.Tag == _releaseTag) ?? _releaseRows[0], [_releaseList!]);
            yield return (_releaseLink!, [_notesSide!]);
        }

        yield return (_allReleases!, [_allReleases!]);
    }

    private void OpenPage(string url)
    {
        if (PreviewLink is { } preview) preview(url);
        else OS.ShellOpen(url);
    }

    private void RefreshLight()
    {
        if (IsAnnouncement)
        {
            MenuDashboardFeed<MasterStatus> status = _data!.Status;
            bool any = !string.IsNullOrWhiteSpace(_data.Announcement);
            _announcement!.Text = any ? _data.Announcement : status.Loading ? "Looking for announcements…"
                : status.Unavailable ? "Announcements are out of reach right now." : "There are no announcements right now.";
            _status!.Text = status.Stale ? "This is the last one received. The server does not answer right now." : string.Empty;
            _status.Visible = _status.Text.Length > 0;
            return;
        }

        MenuDashboardFeed<ChangelogResponse> feed = _data!.Changelog;
        bool unavailable = feed.Unavailable || feed.Value?.Unavailable == true;
        if (!ReferenceEquals(_shown, feed.Value) || _releases.Length == 0) ShowReleases([.. feed.Value?.Entries.Take(5) ?? []]);
        _shown = feed.Value;
        _status!.Text = unavailable && _releases.Length > 0 ? "These are the last notes received. The server does not answer right now." : string.Empty;
        if (_releases.Length == 0) _releaseTitle!.Text = unavailable ? "Release notes are out of reach right now." : feed.Loading ? "Looking for updates…" : "No updates have been published yet.";
        _status.Visible = _status.Text.Length > 0;
    }

    private void ShowReleases(ChangelogEntry[] releases)
    {
        _releases = releases;
        bool focused = _releaseRows.Any(r => r.HasFocus()) || _releaseRows.Count == 0;
        foreach (LightReleaseRow row in _releaseRows)
        {
            _releaseList!.RemoveChild(row);
            row.QueueFree();
        }

        _releaseRows.Clear();
        foreach (ChangelogEntry release in releases)
        {
            var row = new LightReleaseRow("Release" + _releaseRows.Count, release.Tag, () => ShowRelease(release));
            row.Set(release.Tag, release.Published.ToString("d MMM yyyy", CultureInfo.InvariantCulture));
            row.AccessibilityDescription = release.Published.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
            row.Fit(_frame!.Size == PlayRowSize.Compact);
            _releaseRows.Add(row);
            _releaseList!.AddChild(row);
        }

        _releaseFacts!.Visible = _releaseLink!.Visible = _releaseNotes!.Visible = releases.Length > 0;
        if (releases.Length == 0) return;
        ShowRelease(releases.FirstOrDefault(r => r.Tag == _releaseTag) ?? releases[0]);
        // Notes that arrive late take the focus from Back, where it waited for them.
        if (focused && (GetViewport().GuiGetFocusOwner() is not { } owner || owner == _frame!.Keys.BackButton)) _frame!.Enter();
    }

    private void ShowRelease(ChangelogEntry release)
    {
        foreach (LightReleaseRow row in _releaseRows) row.Mark(row.Tag == release.Tag ? LightEdge.Left : LightEdge.None);
        if (_releaseTag != release.Tag) _scroll!.ScrollVertical = 0;
        _releaseTag = release.Tag;
        _releaseTitle!.Text = string.IsNullOrWhiteSpace(release.Name) ? release.Tag : release.Name;
        _releaseFacts!.Text = release.Tag + ", " + release.Published.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        string text = MenuDashboardModel.PlainNotes(release.Notes);
        _releaseNotes!.Text = text.Length == 0 ? "This version came without release notes." : text;
    }

    private void ProcessLight()
    {
        foreach (LightReleaseRow row in _releaseRows) row.FitTo(_frame!.Size == PlayRowSize.Compact);
        _frame!.Keys.Unused = _scroll!.IsVisibleInTree() && _scroll.GetVScrollBar().Visible ? string.Empty : "Page Up / Down";
    }
}

/// <summary>A release in the list. Keys show it as they reach it. A pointer that only crosses it changes nothing.</summary>
public partial class LightReleaseRow : LightValueRow
{
    private bool _hovering;
    private bool? _compact;

    public LightReleaseRow() : this("LightReleaseRow", string.Empty, static () => { }) { }

    public LightReleaseRow(string name, string tag, Action show) : base(name, show)
    {
        Tag = tag;
        FocusEntered += () =>
        {
            if (!_hovering) show();
        };
    }

    public string Tag { get; }

    public void FitTo(bool compact)
    {
        if (_compact == compact) return;
        _compact = compact;
        Fit(compact);
    }

    protected override void Hovered()
    {
        _hovering = true;
        GrabFocus();
        _hovering = false;
    }
}
