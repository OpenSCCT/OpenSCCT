using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Maps;
using OpenScct.Launcher.Settings;
using OpenScct.Launcher.Unreal;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.App;

/// <summary>
/// A play-first launcher: one action installs, updates or starts OpenSCCT. Setup phases share a status panel;
/// release highlights and less common tools stay available below it.
/// </summary>
internal sealed partial class MainForm : Form
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        // Covers the time to the response headers; a download body is read without this limit.
        Timeout = TimeSpan.FromSeconds(60),
    };

    /// <summary>What the big button does now.</summary>
    private readonly ContentStore _packs;
    private readonly MapQueue _mapQueue;
    private GameFilesStatus _gameFiles = new(GameFilesSource.None, null, null, null, null, null);

    private enum NextAction
    {
        None,
        Check,
        Install,
        Update,
        BuildFiles,
        Play,
        Cancel,
    }

    private readonly LauncherLayout _layout;
    private readonly bool _discoverRetail;
    private readonly VersionStore _store;
    private readonly IGameProcessProbe _games = new GameProcessProbe();
    private readonly LauncherSwap? _swap;
    private readonly SemVersion? _launcherVersion;
    private LauncherSettings _settings;
    private UpdateService _service;
    private UpdateCheck? _lastCheck;
    private CancellationTokenSource? _work;
    private readonly GodotSteamContent _steamContent;
    private Lazy<string?> _steamSource;
    private string? _steamContentRoot;
    private NextAction _next;
    private string _notesTitle = "What's new";
    private string _notesText = "Checking for releases...";
    private string _operationTitle = "Getting ready";
    private TableLayoutPanel? _mainLayout;
    private Panel? _releasePreview;
    private TableLayoutPanel? _releaseNotes;
    private FlowLayoutPanel? _tools;
    private readonly Label _heading = Theme.Wrapping(Theme.Label("Install OpenSCCT", Theme.Status));
    private readonly Label _installedInfo = Theme.Wrapping(Theme.Label(string.Empty, Theme.Small, Theme.Muted));
    private readonly Label _launchDetail = Theme.Wrapping(Theme.Label(string.Empty, Theme.Body, Theme.Muted));
    private readonly Label _previewTitle = Theme.Wrapping(Theme.Label("Latest release", Theme.Heading));
    private readonly Label[] _previewItems = new Label[3];
    private readonly GreenProgressBar _progress = new();
    private readonly Label _progressText = Theme.Label(string.Empty, Theme.Small, Theme.Muted);
    private readonly Button _main = Theme.Button("PLAY", primary: true);
    private readonly Button _playCurrent = Theme.QuietButton("Play current version", onPanel: true);
    private readonly LinkLabel _status = new()
    {
        AutoSize = true, Font = Theme.Body, ForeColor = Theme.Muted, BackColor = Color.Transparent,
        LinkColor = Theme.Accent, ActiveLinkColor = Theme.Text, VisitedLinkColor = Theme.Accent, UseMnemonic = false,
    };
    private readonly Button _forceClose = Theme.Button("Force close all…");
    private readonly Button _whatsNew = Theme.QuietButton("Full changelog", onPanel: true);
    private readonly Button _check = Theme.QuietButton("Check for updates");
    private readonly Button _website = Theme.QuietButton("Website");
    private readonly Button _mapsButton = Theme.QuietButton("Maps");
    private readonly Button _settingsButton = Theme.QuietButton("Settings");
    private readonly Button _launcherButton = Theme.Button("Restart to finish");
    private readonly System.Windows.Forms.Timer _pendingTimer = new() { Interval = 3000 };
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 60 * 1000 };
    private readonly PollSchedule _polls = new();
    private const string GameList = "game", EditorList = "editor", UnrealList = "unreal";
    private CancellationTokenSource? _backgroundUpdate;
    /// <summary>The status lines the last check of each product wrote; the next check may replace those, and no others.</summary>
    private readonly Dictionary<Product, ProductStatus> _checkStatus = [];
    private readonly ToolTip _tips = new();

    public MainForm(string? joinServerId = null, string? protocolProblem = null)
        : this(new LauncherLayout(LauncherLayout.DefaultRoot), joinServerId, protocolProblem, Program.ExePath, true)
    {
    }

    // Also used by the offscreen smoke harness, with an isolated installation and launcher path.
    internal MainForm(LauncherLayout layout, string? joinServerId, string? protocolProblem, string? launcherPath)
        : this(layout, joinServerId, protocolProblem, launcherPath, false)
    {
    }

    private MainForm(LauncherLayout layout, string? joinServerId, string? protocolProblem, string? launcherPath, bool discoverRetail)
    {
        _discoverRetail = discoverRetail;
        _layout = layout;
        _pendingWebJoin = joinServerId;
        _protocolProblem = protocolProblem;
        _store = new VersionStore(_layout);
        _settings = LauncherSettings.Load(_layout.Settings);
        _steamContent = new GodotSteamContent(_layout);
        _packs = new ContentStore(_layout.Packs, Http);
        _mapQueue = new MapQueue(_packs, System.IO.Path.Combine(_layout.Cache, "map-queue.json"), () => MapFilesInUse() ? MapBrowser.ContentBusyMessage : null);
        _steamSource = new Lazy<string?>(() => discoverRetail || _settings.GodotSteamFolder is not null
            ? GodotSteamContent.FindSource(_settings.GodotSteamFolder) : null);
        _service = CreateService();
        _editor = new OpenScct.Launcher.Editor.EditorService(_layout, Http);
        _unreal = new UnrealService(_layout, Http, _settings.UnrealRepository);
        // A website Join always opens the Game tab.
        _selected = joinServerId is not null ? Product.Game
            : ParseProduct(_settings.SelectedProduct);
        if (launcherPath is { } exe)
        {
            _swap = new LauncherSwap(exe);
        }

        string? info = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        _launcherVersion = SemVersion.TryParse(info, out SemVersion? v) ? v : null;

        BuildUi();
        ApplyProductTheme();
        _updateTimer.Tick += async (_, _) => await PollUpdatesAsync();
        _pendingTimer.Tick += (_, _) => OnPendingTick();
    }

    private UpdateService CreateService()
    {
        var github = new GitHubReleaseClient(Http, ReleaseSource.Official, _layout.Cache);
        return new UpdateService(_layout, _store, github, Http, _games);
    }

    private void BuildUi()
    {
        Text = "OpenSCCT Launcher";
        Icon = Theme.LoadIcon(32);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(1200, 782);
        MinimumSize = new Size(600, 420);
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        Padding = new Padding(14, 10, 20, 12);

        _tips.SetToolTip(_launcherButton, $"OpenSCCT Launcher {_launcherVersion}");
        _launcherButton.Text = "Updates";
        _launcherButton.Anchor = AnchorStyles.Right;
        _launcherButton.Name = "UpdateLauncher";
        _launcherButton.Visible = false;

        _heading.Name = "LaunchHeading";
        _heading.Font = Theme.Heading;
        _heading.Margin = new Padding(0);
        _installedInfo.Name = "InstalledVersion";
        _installedInfo.Margin = new Padding(0, 6, 0, 0);
        _launchDetail.Margin = new Padding(0, 8, 0, 0);
        TableLayoutPanel summary = Theme.Grid(Theme.Fill());
        _brandSubtitle = Theme.Wrapping(Theme.Label("", Theme.Mono, Theme.Accent));
        _brandSubtitle.Margin = new Padding(0, 0, 0, 4);
        _editionTitle.Margin = new Padding(0, 0, 0, 10);
        Theme.AddRow(summary, _brandSubtitle);
        Theme.AddRow(summary, _editionTitle);
        Theme.AddRow(summary, _heading);
        Theme.AddRow(summary, _installedInfo);
        Theme.AddRow(summary, _launchDetail);
        summary.Margin = new Padding(0, 0, 16, 0);

        _main.Name = "LaunchAction";
        _main.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        _main.Margin = new Padding(0);
        _main.TabIndex = 0;
        _playCurrent.Name = "PlayCurrent";
        _playCurrent.Anchor = AnchorStyles.Right;
        _playCurrent.Margin = new Padding(0, 4, 0, 0);
        _playCurrent.Visible = false;
        TableLayoutPanel actions = Theme.Grid(Theme.Auto());
        _moreActions.Name = "EditionActions";
        _moreActions.AccessibleName = "More edition actions";
        _moreActions.Click += (_, _) => OpenEditionActions();
        _moreActions.Margin = new Padding(6, 0, 0, 0);
        _tips.SetToolTip(_moreActions, _moreActions.AccessibleName);
        Theme.AddRow(actions, Theme.Flow(false, _main, _moreActions));
        Theme.AddRow(actions, _playCurrent);
        Theme.AddRow(actions, _retailSecondary);
        actions.Anchor = AnchorStyles.Right | AnchorStyles.Top;

        Theme.Wrapping(_status);
        _status.Name = "OperationStatus";
        _status.AccessibleRole = AccessibleRole.Alert;
        _status.Margin = new Padding(0, 12, 0, 0);
        _status.Visible = false;
        _status.LinkClicked += (_, e) => ShowInExplorer(e.Link?.LinkData as string);
        _forceClose.Name = "ForceCloseProcesses";
        _forceClose.Anchor = AnchorStyles.Left;
        _forceClose.Margin = new Padding(0, 6, 0, 0);
        _forceClose.Visible = false;
        _forceClose.Click += async (_, _) =>
        {
            switch (_selected)
            {
                case Product.Editor: await ForceCloseAndUpdateEditorAsync(); break;
                case Product.Unreal: await ForceCloseAndUpdateUnrealAsync(); break;
                default: await ForceCloseAndRemoveAsync(); break;
            }
        };
        _progress.Name = "DownloadProgress";
        _progress.Visible = false;
        // The library tab of the running operation shows the same progress as a percentage.
        _progress.Changed += (_, _) => RefreshOperationTab();
        _progress.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _progress.Margin = new Padding(0, 14, 0, 0);
        Theme.Wrapping(_progressText);
        _progressText.Margin = new Padding(0, 6, 0, 0);
        _progressText.Visible = false;

        var launch = _banner = new LibraryBanner { Name = "EditionBanner" };
        launch.TabIndex = 0;
        Theme.AddRow(launch, summary, actions);
        foreach (Control row in new Control[] { _status, _forceClose, _progress, _progressText })
        {
            Theme.AddRow(launch, row);
            launch.SetColumnSpan(row, 2);
        }
        _milestones.Name = "SetupMilestones";
        _milestones.WrapContents = true;
        _milestones.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _milestones.Margin = new Padding(0, 18, 0, 0);
        foreach (Label step in _setupSteps) _milestones.Controls.Add(step);
        Theme.AddRow(launch, _milestones);
        launch.SetColumnSpan(_milestones, 2);

        _whatsNew.Name = "FullChangelog";
        _whatsNew.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _whatsNew.Margin = new Padding(12, 0, 0, 0);
        _previewTitle.Name = "ReleaseTitle";
        _previewTitle.UseMnemonic = false;
        _previewTitle.Margin = new Padding(0, 6, 0, 0);
        TableLayoutPanel notesHeader = Theme.Grid(Theme.Fill(), Theme.Auto());
        Theme.AddRow(notesHeader, _previewTitle, _whatsNew);
        TableLayoutPanel notes = Theme.Grid(Theme.Fill());
        notes.Dock = DockStyle.Top;
        Theme.AddRow(notes, notesHeader);
        for (int i = 0; i < _previewItems.Length; i++)
        {
            Label item = Theme.Wrapping(Theme.Label(string.Empty));
            item.Name = "ReleaseHighlight" + (i + 1);
            item.UseMnemonic = false;
            item.Margin = new Padding(0, 10, 0, 0);
            _previewItems[i] = item;
            Theme.AddRow(notes, item);
        }
        var preview = new Panel
        {
            Name = "ReleasePreview",
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Theme.Panel,
            Padding = new Padding(16, 10, 16, 16),
            Margin = new Padding(0, 16, 0, 0),
            TabIndex = 1,
        };
        preview.Controls.Add(notes);
        _releasePreview = preview;
        _releaseNotes = notes;
        RefreshReleasePreview();

        FlowLayoutPanel more = Theme.Flow(false, _check, _mapsButton);
        more.Name = "LauncherTools";
        more.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        more.WrapContents = true;
        more.Padding = new Padding(0, 10, 0, 0);
        more.TabIndex = 1;
        _tools = more;
        foreach (Control tool in more.Controls) tool.Margin = new Padding(0, 0, 6, 0);

        BuildLibraryShell(launch, preview, more);

        _tips.SetToolTip(_website, "Visit the OpenSCCT website in your browser.");
        _tips.SetToolTip(_mapsButton, "Download new maps made by the community.");

        _retailSecondary.Click += (_, _) => RetailSecondaryAction();
        _main.Click += async (_, _) => await DoNextAsync();
        _playCurrent.Click += async (_, _) =>
        {
            switch (_selected)
            {
                case Product.Editor: OpenEditor(); break;
                case Product.Unreal: await OpenUnrealAsync(); break;
                default: await PlayOrJoinAsync(checkFirst: false); break;
            }
        };
        _whatsNew.Click += async (_, _) => await OpenChangelogAsync();
        _check.Click += async (_, _) => await RunAsync(CheckSelectedAsync);
        _website.Click += (_, _) => OpenLink(_selected switch
        {
            Product.Editor => EditorPage,
            Product.Unreal => _unreal.ReleasesPage,
            _ => "https://master.lumbridge.co.uk/",
        });
        _settingsButton.Click += (_, _) => SelectPage(LibraryPage.Settings);
        _mapsButton.Click += (_, _) => OpenMaps();
        _launcherButton.Click += async (_, _) =>
        {
            switch (LauncherUpdate.Next(_lastCheck, _swap))
            {
                case LauncherStep.DownloadByHand:
                    OpenLink("https://github.com/OpenSCCT/OpenSCCT/releases/latest");
                    break;
                case LauncherStep.Download:
                    await RunAsync(UpdateLauncherAsync);
                    break;
                case LauncherStep.Restart:
                    await RunAsync(_ => { RestartIntoNewLauncher(); return Task.CompletedTask; });
                    break;
                default:
                    await RunAsync(CheckLauncherAsync);
                    break;
            }
        };
    }

    private void RefreshReleasePreview()
    {
        ReleaseInfo? release = SelectedRelease;
        IReadOnlyList<string> highlights = ReleaseNotesPreview.Create(release?.Body);
        string when = release?.PublishedAt?.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) ?? string.Empty;
        _previewTitle.Text = release is null ? "Latest release" : "Latest: " + (release.Name ?? release.TagName)
            + (when.Length == 0 ? string.Empty : " · " + when);
        for (int i = 0; i < _previewItems.Length; i++)
        {
            Label item = _previewItems[i];
            item.Visible = i < highlights.Count || (i == 0 && highlights.Count == 0);
            item.ForeColor = highlights.Count == 0 ? Palette.Muted : Palette.Text;
            item.Text = i < highlights.Count ? "•  " + highlights[i]
                : !HasChecked(_selected) ? "Check for updates to load release notes."
                : release is null ? "No release information available." : "No release notes available.";
        }
    }

    // Native child windows share one composited frame during library layout changes.
    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_COMPOSITED = 0x02000000;
            var parameters = base.CreateParams;
            parameters.ExStyle |= WS_EX_COMPOSITED;
            return parameters;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Keep the window on-screen when Windows scales it for a smaller working area.
        Rectangle work = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, work.Width), Math.Min(MinimumSize.Height, work.Height));
        Size = new Size(Math.Min(Width, work.Width), Math.Min(Height, work.Height));
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        string? startProblem = _service.Start(_settings.IncludePrereleases);
        _swap?.DiscardStale(_launcherVersion);
        FinishUnrealSwitch();
        if (startProblem is not null) _gameStatus = new(startProblem, StatusKind.Warning);
        RefreshLocal();
        _ = _steamContent.CleanAsync();
        _pendingTimer.Start();
        _updateTimer.Start();
        Product started = _selected;
        bool checkedOnStart = SelectedCheckOnStart;
        if (checkedOnStart)
        {
            await RunAsync(CheckSelectedAsync);
        }
        else
        {
            _notesText = "Update checks on start are off. Use Check for updates.";
        }
        if (IsDisposed || Disposing || _closeAfterWork) return;
        _webJoinReady = true;
        if (_pendingWebJoin is not null) await TryWebJoinAsync();
        else if (_protocolProblem is not null) SetStatus(_protocolProblem, Theme.Warning);
        // A tab chosen while the startup check ran was not checked (SelectProduct waits for _webJoinReady).
        if (checkedOnStart) await CheckSwitchedTabAsync(started);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_work is not null)
        {
            _closeAfterWork = true;
            e.Cancel = true;
            if (_operationCanCancel) _work.Cancel();
            SetStatus(_operationCanCancel ? "Stopping safely before closing…" : "Finishing the current operation before closing…", Theme.Muted);
        }
        else if (_maps.Busy)
        {
            // Close once the stopped download has cleaned up after itself.
            _closeAfterWork = true;
            e.Cancel = true;
            _maps.Stop();
        }
        else _pendingTimer.Stop();
        base.OnFormClosing(e);
    }

    // ---- launch state ---------------------------------------------------------------------------------------------

    private bool _unrealWasRunning;

    private void RefreshLocal()
    {
        SemVersion? current = _store.Current();
        bool busy = _work is not null;

        _unrealWasRunning = _unreal.IsRunning;
        _steamContentRoot = _steamContent.ActiveRoot();
        if (!busy) _gameFiles = _steamContent.Status(_maps.Index);
        _mapsButton.Text = _maps.UpdateCount > 0 ? $"Maps  ·  {_maps.UpdateCount} to update" : "Maps";
        RenderProductStatus();
        _retailSecondary.Visible = false;
        switch (_selected)
        {
            case Product.Ps2:
            case Product.Retail: RefreshOriginalPanel(busy); break;
            case Product.Editor: RefreshEditorPanel(busy); break;
            case Product.Unreal: RefreshUnrealPanel(busy); break;
            default: RefreshLaunchPanel(current, busy); break;
        }

        _check.Enabled = !busy;
        _settingsButton.Enabled = !busy;
        _mapsButton.Enabled = !busy;
        _launcherButton.Enabled = !busy;
        RefreshLauncherButton();

        if (_selected == Product.Game) RefreshMainButton(current, busy);
        UpdateLibraryState(busy);
    }

    private void RefreshLauncherButton()
    {
        LauncherStep step = LauncherUpdate.Next(_lastCheck, _swap);
        (string text, string tip) = step switch
        {
            LauncherStep.Restart => ("Restart to finish", "A new version of this launcher is ready."),
            LauncherStep.Download => ("Update launcher", $"Launcher {_lastCheck!.LatestLauncher} is available. You can update it when you are ready."),
            LauncherStep.DownloadByHand => ("Download update", $"Launcher {_lastCheck!.LatestLauncher} is available. Download it from the OpenSCCT releases page (this folder is read only)."),
            _ => ("Updates", _lastCheck?.Feed.Problem ?? $"OpenSCCT Launcher {_launcherVersion}"),
        };
        _tips.SetToolTip(_launcherButton, tip);
        _launcherButton.Text = text;
        _launcherButton.Visible = step != LauncherStep.None;
    }

    private void RefreshLaunchPanel(SemVersion? current, bool busy)
    {
        _launchDetail.Visible = !busy && (_status.Text.Length == 0 || (VisibleStatus.Kind is not (StatusKind.Warning or StatusKind.Error)));
        bool compatible = GodotSteamContent.SupportsClient(current);
        bool playable = compatible && _steamContentRoot is not null;
        SemVersion? pending = _store.Pending();
        VersionedRelease? latest = _lastCheck?.Latest;
        bool update = GodotUpdateAvailable(current);
        bool checkedOnline = _lastCheck is { Feed.Source: ReleaseFeedSource.Network or ReleaseFeedSource.NotModified };
        _installedInfo.Text = current is not null
            ? $"Version {current}" + (playable ? "  ·  game files ready" : " installed")
            : latest is not null ? $"Latest version {latest.Version}" : "Godot client and its game files";

        if (busy)
        {
            _heading.Text = VisibleOperationTitle;
        }
        else if (current is not null && !compatible)
        {
            _heading.Text = pending is null ? "Godot client update required" : "Update ready";
            _launchDetail.Text = pending is null
                ? "Update the Godot client to download its game files and play."
                : $"Close the running game to activate version {pending}.";
        }
        else if (current is null)
        {
            _heading.Text = "Install OpenSCCT";
            _launchDetail.Text = _lastCheck is { GameUpdateAvailable: false } nothing
                ? nothing.NothingToInstall
                : "Download the Godot client and its game files from GitHub.";
        }
        else if (pending is not null)
        {
            _heading.Text = "Update ready";
            _launchDetail.Text = $"Version {pending} will become active after the running game closes.";
        }
        else if (update)
        {
            _heading.Text = "Update available";
            _launchDetail.Text = $"Version {latest!.Version} is ready to download.";
        }
        else if (!playable)
        {
            _heading.Text = _gameFiles.Unfinished is null ? "Game files needed" : "Finish the download";
            _launchDetail.Text = _gameFiles.Unfinished is { } u
                ? $"{u.Done} of {u.Total} downloads are complete." + (u.BytesLeft is long left ? $" {Mb(left)} to go." : string.Empty)
                : "Download the maps, characters and sounds from GitHub. Find additional maps under Mods.";
        }
        else if (_gameFiles.Update is { } files && _pendingWebJoin is null)
        {
            _heading.Text = "Game file update";
            _launchDetail.Text = $"{files.Titles.Count} of the game files have changed: {Mb(files.Bytes)} to download. You can play without them.";
        }
        else
        {
            _heading.Text = _pendingWebJoin is null ? "Ready to play" : "Ready to join";
            _launchDetail.Text = _mapQueue is { Left: > 0, Running: false } ? "Some maps are still waiting to be downloaded. Resume them under Maps."
                : _maps.UpdateCount > 0 ? $"{_maps.UpdateCount} of your maps have an update. Find them under Maps."
                : checkedOnline ? _lastCheck!.WithoutBuild is null ? "You're up to date." : _lastCheck.Line.Text
                : "Your installed game is ready. Updates are checked before launch.";
        }
    }

    private void SetOperation(string title)
    {
        _operationTitle = title;
        if (_work is not null) _heading.Text = VisibleOperationTitle;
        RefreshOperationTab();
    }

    private bool GodotUpdateAvailable(SemVersion? current) => current is not null && _store.Pending() is null
        && _lastCheck is { GameUpdateAvailable: true, Latest: { } latest } && latest.Version > current
        && GodotSteamContent.SupportsClient(latest.Version);

    private void RefreshMainButton(SemVersion? current, bool busy)
    {
        bool update = GodotUpdateAvailable(current);
        bool compatible = GodotSteamContent.SupportsClient(current);
        bool playable = compatible && _steamContentRoot is not null;
        SemVersion? pending = _store.Pending();
        (NextAction next, string text, bool enabled) = busy
            ? (NextAction.Cancel, "Cancel", true)
            : GameSteps.Next(current, pending, compatible, update, playable) switch
            {
                GameStep.WaitForGame => (NextAction.None, "Waiting for game to close", false),
                GameStep.Install => (NextAction.Install, "Install", true),
                GameStep.Update => (NextAction.Update, "Update", true),
                GameStep.Check => (NextAction.Check, "Check for updates", true),
                GameStep.GetFiles => (NextAction.BuildFiles, _gameFiles.Unfinished is null ? "Download game files" : "Continue download", true),
                _ when _gameFiles.Update is not null && _pendingWebJoin is null => (NextAction.BuildFiles, "Update game files", true),
                _ => (NextAction.Play, "PLAY", true),
            };
        if (!busy && _pendingWebJoin is not null && current is not null)
        {
            if (current < WebJoinRequest.MinimumGameVersion && next == NextAction.Play)
                (next, text, enabled) = (NextAction.Check, "Check for updates", true);
            // The running game can take the request, even while an update waits for it to close.
            else if (next == NextAction.Play || (pending is not null && playable && current >= WebJoinRequest.MinimumGameVersion))
                (next, text, enabled) = (NextAction.Play, "JOIN SESSION", true);
        }
        _next = next;
        _playCurrent.Visible = !busy && (update || next == NextAction.BuildFiles) && playable
            && (_pendingWebJoin is null || current! >= WebJoinRequest.MinimumGameVersion);
        _playCurrent.Enabled = !busy;
        _playCurrent.Text = _pendingWebJoin is null ? "Play current version" : "Join with current version";
        _check.Visible = true;
        Theme.SetButtonEmphasis(_main, !busy, Palette);
        _tips.SetToolTip(_main, busy && _operationCanCancel ? "Cancel this operation." : null);
        _main.Text = text;
        _main.Enabled = enabled && (!busy || _operationCanCancel);
        if (busy && !_operationCanCancel) _main.Text = "Please wait";
    }

    private async Task DoNextAsync()
    {
        if (IsOriginalEdition)
        {
            if (_work is not null) { if (_operationCanCancel) _work.Cancel(); }
            else if (_selected == Product.Ps2) Ps2Action();
            else RetailAction();
            return;
        }
        if (_selected == Product.Editor) { await DoEditorActionAsync(); return; }
        if (_selected == Product.Unreal) { await DoUnrealActionAsync(); return; }
        switch (_next)
        {
            case NextAction.Cancel:
                if (_operationCanCancel) _work?.Cancel();
                break;
            case NextAction.Check:
                await RunAsync(CheckAsync);
                break;
            case NextAction.Install:
                await RunAsync(async cancel =>
                {
                    if (_lastCheck is not { Latest: not null, GameUpdateAvailable: true }) await CheckAsync(cancel);
                    await UpdateGameAsync(cancel);
                });
                break;
            case NextAction.Update:
                await RunAsync(UpdateGameAsync);
                break;
            case NextAction.BuildFiles:
                await RunAsync(DownloadGameFilesAsync);
                break;
            case NextAction.Play:
                await PlayOrJoinAsync();
                break;
        }
    }

    /// <param name="checkFirst">False starts the installed version at once: the player has already chosen it over the update.</param>
    private async Task PlayOrJoinAsync(bool checkFirst = true)
    {
        if (_pendingWebJoin is not null) await TryWebJoinAsync(checkFirst);
        else if (checkFirst) await RunAsync(cancel => PlayWithUpdateCheckAsync(cancel));
        else if (_work is null) Play();
    }

    private async Task OpenChangelogAsync()
    {
        // The website changelog covers the game and editor; the Unreal build's notes live on its releases page.
        string url = _selected switch
        {
            Product.Editor => "https://master.lumbridge.co.uk/changelog#editor-latest",
            Product.Unreal => _unreal.ReleasesPage,
            _ => "https://master.lumbridge.co.uk/changelog#game-latest",
        };
        _whatsNew.Enabled = false;
        try
        {
            // Opening the browser alone cannot detect an offline connection.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (IsDisposed || Disposing) return;
            if (response.IsSuccessStatusCode)
            {
                using Process? browser = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                return;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or Win32Exception or InvalidOperationException)
        {
            // Keep release notes available offline or if the browser cannot open.
        }
        finally
        {
            if (!IsDisposed && !Disposing) _whatsNew.Enabled = true;
        }

        if (!IsDisposed && !Disposing) ShowWhatsNew();
    }

    private void ShowWhatsNew()
    {
        using var dialog = new Form
        {
            Text = _selected switch
            {
                Product.Editor => "OpenSCCT Editor — What’s new",
                Product.Unreal => $"{UnrealService.DisplayName} — What’s new",
                _ => _notesTitle,
            },
            Icon = Icon,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(560, 420),
            BackColor = Theme.Background,
            ForeColor = Theme.Text,
            Font = Theme.Body,
            AutoScaleMode = AutoScaleMode.Dpi,
            AutoScaleDimensions = new SizeF(96f, 96f),
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            Padding = new Padding(16),
        };
        // The notes are GitHub markdown: shown formatted (headings, bullets, bold, code, links that open the browser).
        var frame = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = new Padding(10, 8, 4, 8), BorderStyle = BorderStyle.FixedSingle };
        var notes = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Panel,
            ForeColor = Theme.Text,
            Font = Theme.Body,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            DetectUrls = false,
            WordWrap = true,
            TabStop = false,
        };
        string body = _selected switch
        {
            Product.Editor => SelectedRelease?.Body ?? "No editor release notes cached.",
            Product.Unreal => SelectedRelease?.Body ?? $"No {UnrealService.DisplayName} release notes cached.",
            _ => _notesText,
        };
        notes.Rtf = ReleaseNotesRtf.Convert(body, Rgb(Palette.Text), Rgb(Palette.Accent), Rgb(Palette.Muted), Theme.Body.SizeInPoints);
        notes.LinkClicked += (_, e) => OpenLink(e.LinkText);
        frame.Controls.Add(notes);
        dialog.Controls.Add(frame);
        Theme.Apply(dialog, Palette);
        dialog.Shown += (_, _) => notes.Select(0, 0);
        dialog.ShowDialog(this);
    }

    private static int Rgb(Color c) => (c.R << 16) | (c.G << 8) | c.B;

    /// <summary>Opens a website or release notes link in the browser (http and https only).</summary>
    private void OpenLink(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception e)
        {
            SetStatus("Could not open the link: " + e.Message, Theme.Warning);
        }
    }

    /// <summary>The Maps page offers additional downloads for the selected product.</summary>
    private void OpenMaps() => SelectPage(LibraryPage.Maps);

    // ---- the work ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Re-reads the release lists that are due, for a launcher left open: the game's, which has the launcher's own updates
    /// too, and the selected product's. A read that fails leaves the last good check in place.
    /// </summary>
    private async Task PollUpdatesAsync()
    {
        bool checksOn = SelectedCheckOnStart;
        Product product = _selected;
        string? own = product switch { Product.Editor => EditorList, Product.Unreal => UnrealList, _ => null };
        bool game = _polls.IsDue(GameList, checksOn), other = own is not null && _polls.IsDue(own, checksOn);
        if (!_webJoinReady || _work is not null || _backgroundUpdate is not null || _closeAfterWork || (!game && !other)) return;
        using var stop = new CancellationTokenSource();
        _backgroundUpdate = stop;
        bool Wanted(ReleaseFeed feed) => !IsDisposed && !Disposing && !_closeAfterWork && _work is null && feed.Problem is null;
        try
        {
            if (game)
            {
                _polls.Read(GameList);
                var previous = _lastCheck;
                UpdateCheck check = await _service.CheckAsync(_settings.IncludePrereleases, _launcherVersion, stop.Token);
                if (Wanted(check.Feed) && ReferenceEquals(previous, _lastCheck))
                {
                    ShowReleaseCheck(check);
                    ShowPolledStatus(Product.Game, GameCheckStatus(check));
                }
            }
            if (other) _polls.Read(own!);
            if (other && product == Product.Editor)
            {
                var previous = _editorCheck;
                var check = await _editor.CheckAsync(_settings.EditorIncludePrereleases, stop.Token);
                if (Wanted(check.Feed) && ReferenceEquals(previous, _editorCheck))
                {
                    _editorCheck = check;
                    ShowPolledStatus(Product.Editor, EditorCheckStatus(check));
                }
            }
            else if (other)
            {
                var previous = _unrealCheck;
                var check = await _unreal.CheckAsync(_settings.UnrealIncludePrereleases, stop.Token);
                if (Wanted(check.Feed) && ReferenceEquals(previous, _unrealCheck))
                {
                    _unrealCheck = check;
                    ShowPolledStatus(Product.Unreal, UnrealCheckStatus(check));
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException or UnauthorizedAccessException)
        {
            // The next poll tries again.
        }
        finally { _backgroundUpdate = null; }
        if (!IsDisposed && !Disposing && _work is null)
        {
            RefreshReleasePreview();
            RefreshLocal();
        }
    }

    /// <summary>Lets a background check replace the line of the check before it, and no other message.</summary>
    private void ShowPolledStatus(Product product, ProductStatus status)
    {
        ProductStatus shown = product switch { Product.Editor => _editorStatus, Product.Unreal => _unrealStatus, _ => _gameStatus };
        if (shown.Text.Length > 0 && (!_checkStatus.TryGetValue(product, out ProductStatus? last) || shown != last)) return;
        _checkStatus[product] = status;
        switch (product)
        {
            case Product.Editor: _editorStatus = status; break;
            case Product.Unreal: _unrealStatus = status; break;
            default: _gameStatus = status; break;
        }
    }

    /// <summary>The status line for a check of the game. The panel above it already says the rest.</summary>
    private static ProductStatus GameCheckStatus(UpdateCheck check) => check.Line.Result switch
    {
        CheckResult.Problem => new(check.Line.Text, StatusKind.Warning),
        CheckResult.UpdateAvailable => new(check.Line.Text, StatusKind.Normal),
        _ => new(string.Empty, StatusKind.Normal),
    };

    private void ShowCheckStatus(Product product, ProductStatus status)
    {
        SetStatus(status.Text, status.Kind == StatusKind.Warning ? Theme.Warning : Theme.Muted);
        _checkStatus[product] = status;
    }

    private void ShowReleaseCheck(UpdateCheck check)
    {
        _lastCheck = check;

        if (check.Latest is { } latest)
        {
            ReleaseInfo r = latest.Release;
            string when = r.PublishedAt?.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) ?? string.Empty;
            _notesTitle = $"What's new: {r.Name ?? r.TagName}  {when}";
            _notesText = (string.IsNullOrWhiteSpace(r.Body) ? "(No notes for this release.)" : r.Body).ReplaceLineEndings("\r\n");
        }
        else
        {
            _notesTitle = "What's new";
            _notesText = check.Feed.Source == ReleaseFeedSource.None
                ? "No release information yet."
                : "No release was found.";
        }

        RefreshReleasePreview();

        RefreshLauncherButton();
    }

    private async Task CheckAsync(CancellationToken cancel)
    {
        SetOperation("Checking for updates");

        SetStatus("Looking for updates...", Theme.Muted);
        _polls.Read(GameList);
        UpdateCheck check = await _service.CheckAsync(_settings.IncludePrereleases, _launcherVersion, cancel);
        ShowReleaseCheck(check);
        ShowCheckStatus(Product.Game, GameCheckStatus(check));

        // The launcher fetches its own update at once (verified, staged as .new); the swap waits for "Restart to
        // finish" so a running download is never cut off. A newer launcher can read newer release formats.
        if (LauncherUpdate.Next(check, _swap) == LauncherStep.Download)
        {
            try
            {
                await UpdateLauncherAsync(cancel);
                ShowCheckStatus(Product.Game, GameCheckStatus(check));
            }
            catch (Exception ex) when (!RunProblem.IsStop(ex, cancel) && RunProblem.From(ex) is not null)
            {
                SetStatus("The launcher could not update itself: " + RunProblem.From(ex)!.Message, Theme.Warning);
            }
        }
    }

    private async Task UpdateGameAsync(CancellationToken cancel)
    {
        if (_lastCheck?.Latest is { } candidate && !GodotSteamContent.SupportsClient(candidate.Version))
            throw new InvalidOperationException("A newer Godot client is required for its game files. Check for updates again.");
        await UpdateGameBinaryAsync(cancel);
        if (GodotSteamContent.SupportsClient(_store.Current()) && _steamContent.ActiveRoot() is null)
            await DownloadGameFilesAsync(cancel);
    }

    private async Task UpdateGameBinaryAsync(CancellationToken cancel)
    {
        SemVersion? current = _store.Current();
        if (_lastCheck is { GameUpdateAvailable: true, Latest: { } latest } && _store.Pending() is null
            && (current is null || latest.Version > current))
        {
            SetOperation("Downloading OpenSCCT");
            SetStatus($"Getting OpenSCCT {latest.Version}...", Theme.Muted);
            InstallOutcome outcome = await _service.InstallAsync(latest, ProgressReporter(), cancel,
                new Progress<UpdatePhase>(phase => { if (_work is not null) SetOperation(phase.Title("OpenSCCT")); }));
            // No second check: it could fail, hide this result and stop the game files that come next.
            _lastCheck = _lastCheck.AfterInstall(_store.Current());
            SetStatus(outcome switch
            {
                InstallOutcome.Activated => $"OpenSCCT {latest.Version} is installed.",
                InstallOutcome.WaitingForGameToClose => $"OpenSCCT {latest.Version} is ready and starts once you close the game.",
                _ => $"OpenSCCT {latest.Version} is already installed.",
            }, Theme.Accent);
        }
        else if (current is null && _lastCheck is { } check)
        {
            SetStatus(check.NothingToInstall, Theme.Warning);
        }
    }

    private async Task UpdateLauncherAsync(CancellationToken cancel)
    {
        if (_swap is null)
        {
            return;
        }

        if (_lastCheck?.Latest is not { } latest)
        {
            return;
        }

        if (!_swap.CanWriteFolder())
        {
            SetStatus("The launcher's folder is read only. Move OpenSCCT.Launcher.exe to a folder you own to let it update itself.", Theme.Warning);
            return;
        }

        SemVersion? launcher = ReleasePicker.LauncherVersion(latest);
        SetOperation("Updating launcher");
        SetStatus($"Downloading launcher {launcher}...", Theme.Muted);
        await _service.StageLauncherAsync(latest, _swap, ProgressReporter(), cancel);
        RefreshLauncherButton();
        SetStatus(string.Empty, Theme.Muted);
    }

    private void RestartIntoNewLauncher()
    {
        if (_swap is null)
        {
            return;
        }

        string? started = null;
        try
        {
            started = _swap.Swap();
            var start = new ProcessStartInfo(started) { UseShellExecute = false };
            start.ArgumentList.Add(Program.AfterUpdateArg);
            if (_pendingWebJoin is not null) start.ArgumentList.Add(WebJoinRequest.UriPrefix + _pendingWebJoin);
            using Process process = Process.Start(start) ?? throw new IOException("The updated launcher did not start.");
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            try
            {
                if (started is not null) _swap.Undo(started);
            }
            catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
            {
                SetStatus("The update is in place but did not start. Close the launcher and open it again.", Theme.Error);
                return;
            }

            SetStatus("Could not replace the launcher: " + ex.Message, Theme.Error);
        }
    }

    /// <summary>Returns whether an update completed, so a waiting website Join can resume afterwards.</summary>
    private async Task<bool> PlayWithUpdateCheckAsync(CancellationToken cancel, string? joinServerId = null)
    {
        bool updated = false;
        bool play = await PlayUpdateFlow.RunAsync(async checkCancel =>
        {
            SetOperation("Checking for updates");
            SetStatus("Checking for updates before starting...", Theme.Muted);
            _polls.Read(GameList);
            UpdateCheck check = await _service.CheckAsync(_settings.IncludePrereleases, _launcherVersion, checkCancel);
            ShowReleaseCheck(check);
            return check;
        }, check =>
        {
            if (IsDisposed || (joinServerId is not null && _pendingWebJoin != joinServerId)) return PlayUpdateChoice.Cancel;
            return ChoosePlayUpdate(check);
        }, async updateCancel =>
        {
            await UpdateGameAsync(updateCancel);
            updated = true;
        }, cancel);

        if (!play || IsDisposed || (joinServerId is not null && _pendingWebJoin != joinServerId)) return updated;
        if (Play(joinServerId) && joinServerId is not null && _pendingWebJoin == joinServerId) _pendingWebJoin = null;
        return updated;
    }

    private PlayUpdateChoice ChoosePlayUpdate(UpdateCheck check)
    {
        var update = new TaskDialogButton("Update now");
        var play = new TaskDialogButton("Play current version");
        var page = new TaskDialogPage
        {
            Caption = "OpenSCCT update available",
            Heading = $"OpenSCCT {check.Latest!.Version} is available",
            Text = $"You have version {check.Installed}. Update now, or keep playing your installed version and update later.",
            Icon = TaskDialogIcon.Information,
            AllowCancel = true,
            DefaultButton = update,
            Buttons = { update, play, TaskDialogButton.Cancel },
        };
        TaskDialogButton choice = TaskDialog.ShowDialog(this, page);
        if (choice == update) return PlayUpdateChoice.Update;
        if (choice == play) return PlayUpdateChoice.PlayCurrent;
        SetStatus("Launch cancelled. You can update or play later.", Theme.Muted);
        return PlayUpdateChoice.Cancel;
    }

    private bool Play(string? joinServerId = null)
    {
        if (!_service.PrepareToPlay())
        {
            SetStatus(UpdateService.WaitingMessage, Theme.Warning);
            return false;
        }

        SemVersion? current = _store.Current();
        if (current is null)
        {
            return false;
        }

        if (!GodotSteamContent.SupportsClient(current))
        {
            SetStatus("Update the Godot client to play with its game files.", Theme.Warning);
            return false;
        }
        string? contentRoot = _steamContent.ActiveRoot();
        if (contentRoot is null)
        {
            SetStatus("Download the Godot game files first.", Theme.Warning);
            return false;
        }

        string exe = _store.ExePath(current);
        try
        {
            using Process? process = Process.Start(GameStart.Create(exe,
                extraUserArgs: joinServerId is null ? null : [WebJoinRequest.GameArgumentPrefix + joinServerId],
                graphicsDriver: GameRendererSettings.Load(LauncherLayout.GameUserData), contentRoot: contentRoot));
            if (process is null) throw new IOException("The game process did not start.");
            SetStatus(joinServerId is null ? $"Started OpenSCCT {current}." : "Started OpenSCCT with your Join request. Continue in the game.", Theme.Accent);
            WindowState = FormWindowState.Minimized;
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            SetStatus("Could not start the game: " + ex.Message, Theme.Error);
            return false;
        }
    }

    private void OpenSettings()
    {
        string renderer = GameRendererSettings.Vulkan;
        int monitor = 1;
        string? enhancedImport = null;
        try
        {
            if (_selected == Product.Game)
            {
                renderer =GameRendererSettings.Load(LauncherLayout.GameUserData);
                monitor = GameMonitorSettings.Load(LauncherLayout.GameUserData);
                enhancedImport = EnhancedImportRequest.Pending(LauncherLayout.GameUserData);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("Could not read the game renderer: " + ex.Message, Theme.Error);
            return;
        }

        string? unrealRepository = _settings.UnrealRepository;
        using var dialog = new SettingsForm(_settings, _layout, Palette, renderer, _games.Running().Count > 0, monitor, enhancedImport);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            if (dialog.CanChangeRenderer)
            {
                // The game keeps settings in memory and could overwrite a change made while it is running.
                if (_games.Running().Count == 0)
                    GameRendererSettings.Save(LauncherLayout.GameUserData, dialog.GraphicsDriver);
                else if (dialog.GraphicsDriver != renderer)
                {
                    SetStatus("Close OpenSCCT before changing its renderer.", Theme.Warning);
                    return;
                }
            }
            if (dialog.MonitorChanged)
            {
                // As with the renderer: a running game would write its own value back over this one.
                if (_games.Running().Count > 0)
                {
                    SetStatus("Close OpenSCCT before changing its monitor.", Theme.Warning);
                    return;
                }

                GameMonitorSettings.Save(LauncherLayout.GameUserData, dialog.Monitor);
            }

            // The game reads the request when it starts, so a running game takes it at its next start.
            if (_selected == Product.Game && dialog.EnhancedImport != enhancedImport)
                EnhancedImportRequest.Save(LauncherLayout.GameUserData, dialog.EnhancedImport);
            dialog.Result.Save(_layout.Settings);
            _settings = dialog.Result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus("Could not save settings: " + ex.Message, Theme.Error);
            return;
        }
        switch (_selected)
        {
            case Product.Editor:
                _editorCheck = null;
                break;
            case Product.Unreal:
                _unrealCheck = null;
                break;
            default:
                _service = CreateService();
                _lastCheck = null;
                try { _service.DiscardWaitingPreview(_settings.IncludePrereleases); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    SetStatus("Could not remove the waiting preview yet: " + ex.Message, Theme.Warning);
                }
                break;
        }
        // The Unreal release repository has no control in the dialog, but a changed value needs a new service.
        if (!string.Equals(unrealRepository, _settings.UnrealRepository, StringComparison.Ordinal))
        {
            _unreal = new UnrealService(_layout, Http, _settings.UnrealRepository);
            _unrealCheck = null;
        }
        if (dialog.UninstallEditorRequested)
        {
            _ = RunAsync(UninstallEditorAsync);
            return;
        }
        if (dialog.UninstallUnrealRequested)
        {
            RefreshLocal();
            _ = UninstallUnrealAsync();
            return;
        }
        if (dialog.RemoveGameFilesRequested)
        {
            _ = RemoveGameFilesAsync();
            return;
        }

        RefreshLocal();

        _ = RunAsync(CheckSelectedAsync);
    }

    private async Task ForceCloseAndRemoveAsync()
    {
        if (_work is not null || !VisibleStatus.CanForceClose) return;
        if (MessageBox.Show(this,
            $"Force close all running OpenSCCT games ({UnrealService.DisplayName} included), the installed editor and its command-line tools, then retry removing the game and shared files?\n\nUnsaved work will be lost.",
            "Force close OpenSCCT", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            return;

        await RunAsync(async cancel =>
        {
            _operationCanCancel = false;
            SetOperation("Closing OpenSCCT processes");
            RefreshLocal();
            try
            {
                await InstallReset.ForceCloseProcessesAsync(_layout);
                // Unreal can hold the Steam generation open while it runs.
                await _unreal.ForceCloseAsync(cancel);
                await RemoveGameFilesCoreAsync(forceCloseAttempted: true);
            }
            catch (Win32Exception ex)
            {
                SetStatus("Could not check running OpenSCCT processes: " + ex.Message, Theme.Warning, canForceClose: true);
            }
        });
    }

    /// <summary>
    /// Deletes what the launcher installed once the game and editor release their files. The OpenSCCT Unreal
    /// install and its map packs are kept (they have their own uninstall on the Unreal tab).
    /// </summary>
    private Task RemoveGameFilesAsync(bool forceCloseAttempted = false) => RunAsync(_ => RemoveGameFilesCoreAsync(forceCloseAttempted));

    /// <summary>Runs inside <see cref="RunAsync"/>, which refuses while maps are downloading.</summary>
    private async Task RemoveGameFilesCoreAsync(bool forceCloseAttempted)
    {
        _operationCanCancel = false;
        SetOperation("Removing game files");
        // Unreal and the editor both read these generated files.
        if (_editor.IsRunning || _games.Running().Count > 0 || _unreal.IsRunning)
        {
            string warning = _editor.UpdateInProgress
                ? "Wait for the editor update to finish before removing game and shared files."
                : forceCloseAttempted
                    ? "Some OpenSCCT processes are still running. Close them before removing game and shared files."
                    : $"Close OpenSCCT, {UnrealService.DisplayName}, the editor and its command-line tools before removing game and shared files.";
            SetStatus(warning, Theme.Warning, canForceClose: true);
            return;
        }

        RefreshLocal();
        IReadOnlyList<string> failed = await Task.Run(() => InstallReset.Run(_layout, Program.ExePath));
        _mapQueue.Clear();
        _maps.Rescan();
        SetStatus(
            failed.Count == 0
                ? "Game and shared files removed. Choose Install to set up Godot again."
                : "Some game files are in use and were kept: " + string.Join(", ", failed),
            failed.Count == 0 ? Theme.Accent : Theme.Warning);
    }

    private void OnPendingTick()
    {
        if (_work is not null)
        {
            return;
        }

        var previousGameStatus = _gameStatus;
        var previousUnrealStatus = _unrealStatus;
        bool activated = false;
        try
        {
            if (_service.TryFinishPending() == InstallOutcome.Activated)
            {
                _gameStatus = new($"Now on version {_store.Current()}.", StatusKind.Success);
                activated = true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _gameStatus = new("Could not switch versions yet: " + ex.Message, StatusKind.Warning);
        }
        bool unrealPending = _unreal.Pending is not null;
        FinishUnrealSwitch();
        if (activated || previousGameStatus != _gameStatus || previousUnrealStatus != _unrealStatus ||
            (unrealPending && _unreal.Pending is null) || _unrealWasRunning != _unreal.IsRunning)
            RefreshLocal();
    }

    private Progress<DownloadProgress> ProgressReporter()
    {
        _progress.Fraction = 0;
        _progress.Visible = true;
        _progressText.Visible = true;
        return new Progress<DownloadProgress>(p =>
        {
            // Reports are posted to the window: the last ones can arrive after the work has ended.
            if (IsDisposed || _work is null) return;
            _progress.Visible = p.Total > 0;
            _progress.Fraction = p.Total > 0 ? (double)p.Received / p.Total : 0;
            _progressText.Text = ByteSize.Progress(p.Received, p.Total, p.BytesPerSecond);
        });
    }

    private static string Mb(double bytes) => ByteSize.Mb(bytes);

    private async Task RunAsync(Func<CancellationToken, Task> work)
    {
        if (_work is not null)
        {
            return;
        }
        if (_maps.Busy)
        {
            SetStatus(MapsBusyMessage, Theme.Warning);
            return;
        }

        _operationTitle = "Getting ready";
        _operationProduct = _selected;
        Product started = _selected;
        _operationCanCancel = true;
        _operationStatus = new(string.Empty, StatusKind.Normal);
        _work = new CancellationTokenSource();
        CancellationToken player = _work.Token;
        bool completed = false;
        RefreshLocal();
        try
        {
            await work(player);
            completed = true;
        }
        catch (Exception ex) when (RunProblem.IsStop(ex, player))
        {
            SetStatus("Stopped. Press the button to carry on.", Theme.Muted);
        }
        catch (Exception ex) when (RunProblem.From(ex) is not null)
        {
            RunProblem problem = RunProblem.From(ex)!;
            SetStatus(problem.Message + (problem.CanRetry ? " Press the button to try again." : string.Empty), Theme.Error);
        }
        finally
        {
            _work.Dispose();
            _work = null;
            _progress.Visible = false;
            _progressText.Text = string.Empty;
            _progressText.Visible = false;
            if (!IsDisposed)
            {
                RefreshLocal();
            }
        }
        if (_closeAfterWork && !IsDisposed) { Close(); return; }
        if (completed && !IsDisposed && _webJoinReady && _pendingWebJoin is not null) await TryWebJoinAsync();
        if (_webJoinReady) await CheckSwitchedTabAsync(started);
    }

    /// <summary>
    /// SelectProduct skips its check while other work runs: once that work ends, checks the tab the player switched to
    /// during it, when that tab checks on start and has not been checked yet.
    /// </summary>
    private async Task CheckSwitchedTabAsync(Product started)
    {
        if (IsDisposed || Disposing || _closeAfterWork || _work is not null || _selected == started) return;
        if (SelectedCheckOnStart && !HasChecked(_selected)) await RunAsync(CheckSelectedAsync);
    }

    private void SetStatus(string text, Color color, string? path = null, bool canForceClose = false)
    {
        StatusKind kind = color == Theme.Warning ? StatusKind.Warning : color == Theme.Error ? StatusKind.Error
            : color == Theme.Accent || color == Palette.Accent ? StatusKind.Success : StatusKind.Normal;
        var state = new ProductStatus(text, kind, path, canForceClose);
        switch (_work is not null ? _operationProduct : _selected)
        {
            case Product.Ps2: _ps2ActionStatus = state; break;
            case Product.Retail: _retailActionStatus = state; break;
            case Product.Editor: _editorStatus = state; break;
            case Product.Unreal: _unrealStatus = state; break;
            default: _gameStatus = state; break;
        }
        if (_work is not null) _operationStatus = state;
        RenderProductStatus();
        _launchDetail.Visible = _work is null && kind is not (StatusKind.Warning or StatusKind.Error);
    }

    private static void ShowInExplorer(string? path)
    {
        if (path is null)
        {
            return;
        }

        string folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
        string args = File.Exists(path) ? "/select,\"" + path + "\"" : "\"" + folder + "\"";
        if (File.Exists(path) || Directory.Exists(folder))
        {
            using Process? explorer = Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = false });
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _editionActions.Dispose();
            _updateTimer.Dispose();
            _backgroundUpdate?.Cancel();
            _pendingTimer.Dispose();
            _tips.Dispose();
            if (_brandLogo is { } logo)
            {
                Image? image = logo.Image;
                logo.Image = null;
                image?.Dispose();
            }
            _work?.Dispose();
        }

        base.Dispose(disposing);
        // The library entries draw this artwork, so release it only once they are gone: a repaint during
        // teardown would otherwise read a disposed bitmap and throw.
        if (disposing)
        {
            foreach (Image image in _artwork.Values) image.Dispose();
            _artwork.Clear();
        }
    }
}
