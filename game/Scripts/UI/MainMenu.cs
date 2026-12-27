using System;
using System.Globalization;
using System.Linq;
using Godot;
using OpenScct.Project;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScctGame.Online;
using OpenScctGame.Options;

namespace OpenScctGame.UI;

/// <summary>A responsive briefing dashboard with direct play routes and live, optional information.</summary>
public partial class MainMenu : MenuPage
{
    private Label? _status, _account, _xpText, _unlockText, _releaseTitle, _releaseNotes, _releaseState;
    private Label? _playersOnline, _announcement, _announcementState;
    private RankBadge? _rank;
    private UiProgress? _xp;
    private Button? _unlockButton;
    private Control? _announcementFrame;
    private MenuDashboardService? _data;
    private IDisposable? _watch;
    private MenuUnlock? _unlock;
    private RejoinService? _rejoin;
    private Label? _recentResults;

    /// <summary>Restore information-card focus after returning from its details.</summary>
    public string? InitialFocus { get; init; }
    public Button? HostButton { get; private set; }
    public Button? FindButton { get; private set; }
    public Button? AccountButton { get; private set; }
    public Button? OptionsButton { get; private set; }
    public Button? HelpButton { get; private set; }
    internal ProjectLinkActions? HelpActions { get; init; }
    public Button? QuitButton { get; private set; }
    public Button? RejoinButton { get; private set; }
    public Button? WhatsNewButton { get; private set; }

    protected override bool CenterBodyVertically => true;

    protected override Vector2 ResponsiveReference => new(1600f, 900f);

    public override void _Ready()
    {
        BuildLightMenu();
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        ProcessLight(delta);
    }

    private void ShowInformation()
    {
        if (_data is null) return;
        bool signedIn = _data.SignedIn;
        AccountInfo? account = signedIn ? _data.Account : null;
        string playerName = SettingsStore.Current.PlayerName.Trim();
        string welcome = playerName.Length == 0 || playerName == "Player" ? "Welcome, agent" : $"Welcome, {playerName}";
        _account!.Text = signedIn ? account?.Name is { Length: > 0 } name ? name : "Signed in" : welcome;
        AccountButton!.Text = signedIn ? "Manage account" : "Sign in / Account";
        PlayerRank rank = RankBadge.OfAccount(account);
        _rank!.Show(rank, withTitle: true);
        _xp!.Visible = !rank.IsNone;
        _xp.Value = rank.Fraction;
        _xpText!.Text = !signedIn ? "Sign in to track your rank and unlocks." : rank.IsNone ? "Progress is currently unavailable."
            : rank.Level >= ProgressionK.MaxLevel ? "Maximum level reached for this prestige"
            : string.Create(CultureInfo.InvariantCulture, $"{rank.XpIntoLevel:N0} / {rank.XpForNext:N0} XP to level {rank.Level + 1}");
        if (signedIn && account is not null && _data.AccountStale) _xpText.Text += " · Last received";
        _recentResults!.Visible = account?.RecentResults is not null;
        _recentResults.Text = account?.RecentResults is { Count: > 0 } results
            ? "Recent: " + string.Join("-", results.Take(9)) : "Recent: —";
        _unlock = MenuDashboardModel.NextUnlock(account);
        _unlockText!.Visible = _unlock is not null;
        if (_unlock is { } unlock)
        {
            _unlockText.Text = $"Next unlock · {unlock.RewardName} · {unlock.Current:N0} / {unlock.Target:N0}";
        }
        _unlockButton!.Visible = _unlock is not null;
        _playersOnline!.Text = _data.Status is { Unavailable: false, Stale: false, Value.PlayersOnline: { } count }
            ? $"Players Online: {count:N0}" : "Players Online: —";
        ChangelogEntry? latest = _data.Changelog.Value?.Entries.FirstOrDefault();
        bool unavailable = _data.Changelog.Unavailable || _data.Changelog.Value?.Unavailable == true;
        _releaseTitle!.Text = latest is null ? "Latest update" : latest.Tag;
        _releaseNotes!.Text = latest is not null ? MenuDashboardModel.Preview(latest.Notes)
            : _data.Changelog.Loading ? "Checking release notes…" : unavailable ? "Release notes are currently unavailable." : "No published updates yet.";
        if (latest is not null && string.IsNullOrWhiteSpace(_releaseNotes.Text)) _releaseNotes.Text = "No release notes were provided for this version.";
        _releaseState!.Text = latest is not null ? latest.Published.ToString("d MMM yyyy", CultureInfo.InvariantCulture) +
            (unavailable ? " · Last received" : string.Empty) : "Read the latest features, improvements and fixes.";
        _announcement!.Text = _data.Announcement;
        _announcementState!.Text = _data.Status.Stale ? "Last received · Service unavailable" : string.Empty;
        _announcementState.Visible = _data.Status.Stale;
        bool hasAnnouncement = !string.IsNullOrWhiteSpace(_data.Announcement);
        if (!hasAnnouncement && GetViewport().GuiGetFocusOwner() is { } owner && _announcementFrame!.IsAncestorOf(owner)) FindButton?.GrabFocus();
        _announcementFrame!.Visible = hasAnnouncement;
    }

    private static VBoxContainer Column(string name, float minimum) => new()
    {
        Name = name, CustomMinimumSize = new Vector2(minimum, 0f), SizeFlagsHorizontal = SizeFlags.ExpandFill,
    };

    public override void _ExitTree()
    {
        LeaveLight();
        if (_data is not null) _data.Changed -= ShowInformation;
        _watch?.Dispose();
        if (_rejoin is not null) _rejoin.Changed -= ShowRejoin;
    }

    [OpenScct.Provenance.PortOf("uc:GUI.ConfirmQuitPage:YesButtonClick", Spec = "spec/game/lobby-and-match-creation.md#front-end-pages")]
    [OpenScct.Provenance.PortOf("uc:GUI.ConfirmQuitPage:NoButtonClick", Spec = "spec/game/lobby-and-match-creation.md#front-end-pages")]
    private void AskQuit()
    {
        const string section = "ConfirmQuitPage";
        ConfirmBox.Open(PageCanvas, new ConfirmBox
        {
            Name = "ConfirmQuit",
            Question = OpenScctGame.Tutorials.TutorialText.Lines(
                OpenScctGame.Tutorials.TutorialText.Caption(section, "LabelCaption", "Are you sure|you want to quit?")),
            NoCaption = OpenScctGame.Tutorials.TutorialText.Caption(section, "sBT_Cancel", "Cancel"),
            YesCaption = OpenScctGame.Tutorials.TutorialText.Caption(section, "sBT_Yes", "Quit Game").Trim(),
            Yes = () => GetTree().Quit(), No = () => QuitButton?.GrabFocus(),
        });
    }

    private void ShowRejoin()
    {
    }

    public void ShowStatus(string text)
    {
        if (_status is null) return;
        _status.Text = text;
        _status.Visible = !string.IsNullOrWhiteSpace(text);
    }
}
