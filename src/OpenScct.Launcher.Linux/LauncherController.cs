using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Settings;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;
using OpenScct.Maps;

namespace OpenScct.Launcher.Linux;

internal enum LauncherAction { ChooseSteam, Install, Update, FinishInstall, UpdateFiles, Play, Cancel, Waiting }

/// <summary>The Linux UI uses exactly the same release, download, content and install services as Windows.</summary>
internal sealed class LauncherController : IDisposable
{
    private readonly HttpClient _http;
    private readonly IGameProcessProbe _games;
    private readonly UpdateService _updates;
    private readonly LauncherSwap? _swap;
    private readonly GodotSteamContent _steamContent;
    private readonly PollSchedule _polls = new();
    private const string GameList = "game";
    /// <summary>The line the last check wrote: the next one in the background may replace it, and no other message.</summary>
    private string _checkStatus = string.Empty;
    private CancellationTokenSource? _work;
    private Task _activeWork = Task.CompletedTask;
    private bool _disposed;

    public LauncherController(LauncherLayout layout, HttpClient http, string? executable,
        IGameProcessProbe? games = null, bool discoverSteam = true)
    {
        Layout = layout;
        _http = http;
        _games = games ?? new GameProcessProbe(layout.Platform);
        Store = new VersionStore(layout, keepPrevious: true);
        Packs = new ContentStore(layout.Packs, http);
        Queue = new MapQueue(Packs, Path.Combine(layout.Cache, "map-queue.json"),
            () => GameRunning ? "Close OpenSCCT before changing its downloaded maps." : null);
        Settings = LauncherSettings.Load(layout.Settings);
        _steamContent = new GodotSteamContent(layout);
        GameFiles = _steamContent.Status(null);
        SteamSource = discoverSteam ? GodotSteamContent.FindSource(Settings.GodotSteamFolder) : null;
        _updates = new UpdateService(layout, Store, new GitHubReleaseClient(http, ReleaseSource.Official, layout.Cache), http, _games);
        Executable = executable;
        if (executable is not null) _swap = new LauncherSwap(executable, layout.Platform);
        string? info = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        LauncherVersion = SemVersion.TryParse(info, out SemVersion? version) ? version : null;
    }

    public event Action? Changed;
    public event Action? GameStarted;
    public event Action? Restarted;
    public LauncherLayout Layout { get; }
    public VersionStore Store { get; }
    public ContentStore Packs { get; }
    public MapQueue Queue { get; }
    public ContentIndex? Index { get; private set; }
    public GameFilesStatus GameFiles { get; private set; }
    public int MapUpdates { get; private set; }
    public string? SteamSource { get; private set; }
    public LauncherSettings Settings { get; private set; }
    public SemVersion? LauncherVersion { get; }
    public string? Executable { get; }
    public UpdateCheck? Check { get; private set; }
    public string Status { get; private set; } = string.Empty;
    public bool IsError { get; private set; }
    public string Operation { get; private set; } = string.Empty;
    public double? Progress { get; private set; }
    public bool Busy => _work is not null;
    public bool GameRunning => _updates.GameRunning;
    public LauncherStep LauncherStep => LauncherUpdate.Next(Check, _swap);
    public bool ContentReady => _steamContent.ActiveRoot() is not null;
    public bool ClientUpdateRequired => Store.Current() is { } current && !GodotSteamContent.SupportsClient(current);
    public bool Playable => GodotSteamContent.SupportsClient(Store.Current()) && ContentReady;
    public string? PendingJoin { get; private set; }
    public LauncherAction Next => Busy ? LauncherAction.Cancel
        : Store.Pending() is not null ? LauncherAction.Waiting
        : ClientUpdateRequired ? LauncherAction.Update
        : Store.Current() is null ? LauncherAction.Install
        : Check?.GameUpdateAvailable == true ? LauncherAction.Update
        : !ContentReady ? LauncherAction.FinishInstall
        : GameFiles.Update is not null && PendingJoin is null ? LauncherAction.UpdateFiles : LauncherAction.Play;

    public void Report(string message, bool error = false)
    {
        Status = message;
        IsError = error;
        Notify();
    }

    public void Cancel() => _work?.Cancel();
    public Task WaitForWorkAsync() => _activeWork;

    public Task InitializeAsync(bool network)
    {
        string? problem = _updates.Start(Settings.IncludePrereleases);
        _swap?.DiscardStale(LauncherVersion);
        _ = _steamContent.CleanAsync();
        if (problem is not null) Report(problem, true);
        else Notify();
        return network && Settings.CheckOnStart ? RunAsync("Checking for updates", CheckAllAsync) : Task.CompletedTask;
    }

    /// <summary>The game, the launcher, the game files and the downloaded maps. Without the map list the rest still counts.</summary>
    public async Task CheckAllAsync(CancellationToken cancel)
    {
        await CheckAsync(cancel);
        try { await LoadMapsAsync(cancel); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }

    private void RefreshFiles()
    {
        GameFiles = _steamContent.Status(Index);
        MapUpdates = MapListing.Updates(Index, Packs).Count;
    }

    public Task RunAsync(string operation, Func<CancellationToken, Task> work)
    {
        if (Busy || _disposed) return Task.CompletedTask;
        _activeWork = RunCoreAsync(operation, work);
        return _activeWork;
    }

    private async Task RunCoreAsync(string operation, Func<CancellationToken, Task> work)
    {
        using var cancel = new CancellationTokenSource();
        _work = cancel;
        Operation = operation;
        IsError = false;
        Progress = null;
        Notify();
        try { await work(cancel.Token); }
        catch (Exception ex) when (RunProblem.IsStop(ex, cancel.Token)) { Report("Stopped. You can continue setup when you are ready."); }
        catch (Exception ex) when (RunProblem.From(ex) is not null) { Report(RunProblem.From(ex)!.Message, true); }
        finally
        {
            _work = null;
            RefreshFiles();
            Operation = string.Empty;
            Progress = null;
            Notify();
        }
    }

    public async Task CheckAsync(CancellationToken cancel)
    {
        _polls.Read(GameList);
        Check = await _updates.CheckAsync(Settings.IncludePrereleases, LauncherVersion, cancel);
        Notify();
        if (LauncherStep == LauncherStep.Download)
        {
            try { await StageLauncherAsync(cancel); }
            catch (Exception ex) when (!RunProblem.IsStop(ex, cancel) && RunProblem.From(ex) is not null)
            { Report("The launcher could not update itself: " + RunProblem.From(ex)!.Message, true); return; }
        }
        ReportCheck(Check);
    }

    private void ReportCheck(UpdateCheck check) => Report(_checkStatus = check.Line.Text);

    /// <summary>
    /// Re-reads the release list when it is due, for a launcher left open. Quiet: a read that fails leaves the last good
    /// check in place, and nothing looks busy.
    /// </summary>
    public async Task PollAsync()
    {
        if (Busy || _disposed || !_polls.IsDue(GameList, Settings.CheckOnStart)) return;
        _polls.Read(GameList);
        UpdateCheck? before = Check;
        try
        {
            UpdateCheck check = await _updates.CheckAsync(Settings.IncludePrereleases, LauncherVersion, CancellationToken.None);
            if (Busy || _disposed || check.Feed.Problem is not null || !ReferenceEquals(before, Check)) return;
            Check = check;
            if (Status.Length == 0 || Status == _checkStatus) ReportCheck(check);
            else Notify();
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException or OperationCanceledException)
        {
            // The next poll tries again.
        }
    }

    public async Task InstallAsync(CancellationToken cancel)
    {
        bool updatingOlderClient = ClientUpdateRequired;
        if (Check is null || (Store.Current() is null || updatingOlderClient) && !Check.GameUpdateAvailable) await CheckAsync(cancel);
        if (Check is { GameUpdateAvailable: true, Latest: { } latest } && Store.Pending() is null)
        {
            if (!GodotSteamContent.SupportsClient(latest.Version))
                throw new InvalidOperationException("This release predates Steam content builds. Check for a newer Linux release.");
            InstallOutcome outcome = await _updates.InstallAsync(latest, DownloadReporter(), cancel, new Progress<UpdatePhase>(phase =>
            {
                if (!Busy) return;
                Operation = phase.Title("OpenSCCT " + latest.Version);
                Notify();
            }));
            Check = Check.AfterInstall(Store.Current());
            if (outcome == InstallOutcome.WaitingForGameToClose)
            {
                Report("The new build is installed. Close the running game to finish the update.");
                return;
            }
        }
        if (Store.Current() is null)
            throw new InvalidOperationException(Check!.NothingToInstall);
        if (ClientUpdateRequired) throw new InvalidOperationException("This client predates Steam content builds. Connect to the release channel and update Godot.");
        if (!ContentReady) await InstallContentAsync(cancel);
        else Report("OpenSCCT is ready to play.");
    }

    public void SelectSteam(string folder)
    {
        if (Busy || GameRunning) throw new InvalidOperationException("Finish the current operation and close Godot before changing its Steam source.");
        string source = GodotSteamContent.FindSource(folder) ?? throw new ArgumentException("Choose the stock Chaos Theory installation from Steam (app 13570).");
        SaveSettings(settings => settings.GodotSteamFolder = source);
        SteamSource = source;
        Report("Steam folder saved. Your game files stay as they are until you choose Build from Steam.");
    }

    public Task InstallContentAsync(CancellationToken cancel) => InstallContentAsync(cancel, again: false);

    /// <summary>Downloads or updates the game files (<see cref="GameFilesDownload"/>); <paramref name="again"/> fetches them even when nothing has changed.</summary>
    public async Task InstallContentAsync(CancellationToken cancel, bool again)
    {
        if (GameRunning) throw new InvalidOperationException("Close Godot before downloading its game content.");
        SemVersion current = Store.Current() ?? throw new InvalidOperationException("Install the Godot client before downloading its game content.");
        if (!GodotSteamContent.SupportsClient(current)) throw new InvalidOperationException("Update Godot before downloading its game content.");
        Operation = "Downloading game content";
        Progress = null;
        Notify();
        ContentIndex index = await Packs.FetchIndexAsync(cancel);
        Index = index;
        MapQueueResult? maps;
        using (var progress = ContentReporter())
            maps = await new GameFilesDownload(_steamContent, Packs, Queue).RunAsync(index, _http, progress, cancel, again);
        Report("Game content downloaded. OpenSCCT is ready to play." + (maps is { Success: false } ? " " + maps.Summary : string.Empty),
            maps is { Success: false, End: not MapQueueEnd.Stopped });
    }

    /// <summary>Builds the game content from the player's own Steam copy instead of downloading it.</summary>
    public async Task BuildSteamContentAsync(CancellationToken cancel)
    {
        if (GameRunning) throw new InvalidOperationException("Close Godot before building its game content.");
        string source = SteamSource ?? throw new InvalidOperationException("Choose the installed Steam copy of Chaos Theory first.");
        SemVersion current = Store.Current() ?? throw new InvalidOperationException("Install the Godot client before building Steam content.");
        if (!GodotSteamContent.SupportsClient(current)) throw new InvalidOperationException("Update Godot before building content from Steam.");
        Operation = "Building Steam content";
        Progress = null;
        Notify();
        using var progress = new UiProgress<ContentProgress>(p =>
        {
            if (!Busy || cancel.IsCancellationRequested) return;
            Progress = p.Total > 0 ? (double)p.Done / p.Total : null;
            Report(p.Line);
        });
        await _steamContent.BuildAsync(Store.DirOf(current), current.ToString(), source, progress, cancel);
        progress.Dispose();
        Report("Steam content built. OpenSCCT is ready to play.");
    }

    public async Task PlayAsync(bool skipUpdateCheck, Func<UpdateCheck, Task<PlayUpdateChoice>> choose, CancellationToken cancel)
    {
        string contentRoot = _steamContent.ActiveRoot() ?? throw new InvalidOperationException("Download the game content first.");
        if (!GodotSteamContent.SupportsClient(Store.Current())) throw new InvalidOperationException("Install or update Godot before playing.");
        if (!skipUpdateCheck)
        {
            UpdateCheck? check = null;
            _polls.Read(GameList);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                check = await _updates.CheckAsync(Settings.IncludePrereleases, LauncherVersion, timeout.Token);
                Check = check;
                Notify();
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException) { }
            cancel.ThrowIfCancellationRequested();
            if (check is { GameUpdateAvailable: true, Feed.Source: ReleaseFeedSource.Network or ReleaseFeedSource.NotModified })
            {
                PlayUpdateChoice choice = await choose(check);
                cancel.ThrowIfCancellationRequested();
                if (choice == PlayUpdateChoice.Cancel) return;
                if (choice == PlayUpdateChoice.Update) { await InstallAsync(cancel); return; }
            }
        }
        string? join = PendingJoin;
        cancel.ThrowIfCancellationRequested();
        if (join is not null && await WebJoinPipe.SendAsync(WebJoinPipe.GameName, join))
        {
            PendingJoin = null;
            Report("Join request sent. Continue in OpenSCCT; an active match will not be interrupted.");
            GameStarted?.Invoke();
            return;
        }
        if (!_updates.PrepareToPlay()) throw new InvalidOperationException(UpdateService.WaitingMessage);
        if (GameRunning) throw new InvalidOperationException("OpenSCCT is already running. Continue in the game, or close it before launching again.");
        SemVersion current = Store.Current()!;
        if (join is not null && current < WebJoinRequest.MinimumGameVersion)
            throw new InvalidOperationException("Update OpenSCCT before using website Join links.");
        cancel.ThrowIfCancellationRequested();
        using Process? process = Process.Start(GameStart.Create(Store.ExePath(current),
            join is null ? null : [WebJoinRequest.GameArgumentPrefix + join], contentRoot: contentRoot));
        if (process is null) throw new IOException("The game could not be started.");
        PendingJoin = null;
        Report("Started OpenSCCT " + current + ".");
        GameStarted?.Invoke();
    }

    public void QueueJoin(string serverId)
    {
        if (!WebJoinRequest.IsValidServerId(serverId)) return;
        PendingJoin = serverId;
        Report(Busy ? "Your Join request is waiting for the current operation to finish."
            : Playable ? "Your Join request is ready. Choose JOIN SESSION." : "Install OpenSCCT to continue with your Join request.");
    }

    public void Tick()
    {
        if (Busy) return;
        try
        {
            if (_updates.TryFinishPending() is InstallOutcome.Activated) Report("The new game build is ready.");
            else Notify();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file is in use: the next tick tries again.
            Report("Could not switch versions yet: " + ex.Message, true);
        }
    }

    public async Task StageLauncherAsync(CancellationToken cancel)
    {
        if (_swap is null || Check?.Latest is not { } latest) return;
        if (!_swap.CanWriteFolder()) throw new IOException("The launcher folder is read only. Move the launcher to a folder you own to enable self-updates.");
        Operation = "Updating launcher";
        await _updates.StageLauncherAsync(latest, _swap, DownloadReporter(), cancel);
        Report("A launcher update is ready. Choose Restart to finish.");
    }

    public void RestartLauncher()
    {
        if (_swap is not { HasStaged: true }) return;
        string target = _swap.Swap();
        var start = new ProcessStartInfo(target) { UseShellExecute = false };
        start.ArgumentList.Add(Program.AfterUpdateArg);
        if (PendingJoin is { } join) start.ArgumentList.Add(WebJoinRequest.UriPrefix + join);
        try
        {
            using Process? process = Process.Start(start);
            if (process is null) throw new IOException("The updated launcher did not start.");
            Restarted?.Invoke();
        }
        catch
        {
            // Keep a usable launcher at the original path when the replacement cannot execute.
            _swap.Undo(target);
            throw;
        }
    }

    public void SaveSettings(bool checkOnStart, bool previews)
    {
        SaveSettings(settings =>
        {
            settings.CheckOnStart = checkOnStart;
            settings.IncludePrereleases = previews;
        });
        Check = null;
        _updates.DiscardWaitingPreview(previews);
        Notify();
    }

    public void SaveSettings(Action<LauncherSettings> edit)
    {
        LauncherSettings changed = Settings.Copy();
        edit(changed);
        changed.Save(Layout.Settings);
        Settings = changed;
    }

    /// <summary>Does nothing while a download or another change runs.</summary>
    public Task ResetAsync() => RunAsync("Removing the installation", _ => ResetCoreAsync());

    private async Task ResetCoreAsync()
    {
        if (GameRunning) throw new InvalidOperationException("Close OpenSCCT before resetting the installation.");
        IReadOnlyList<string> failed = await Task.Run(() => InstallReset.Run(Layout, Executable));
        Queue.Clear();
        Check = null;
        Report(failed.Count == 0 ? "Installation reset. Game settings and saves were kept."
            : "Some files could not be removed: " + string.Join(", ", failed), failed.Count != 0);
    }

    public void Rollback()
    {
        bool switched = _updates.Rollback();
        Check = null;
        Report(switched ? "Switched to the previous installed game build." : "No previous build is available.");
    }

    public async Task<ContentIndex> LoadMapsAsync(CancellationToken cancel)
    {
        ContentIndex index = await Packs.FetchIndexAsync(cancel);
        Index = index;
        RefreshFiles();
        if (index.Problem is { } problem) Report(problem);
        else Notify();
        return index;
    }

    /// <summary>Adds maps to the queue and works through it. Maps that fail or wait stay in it.</summary>
    public async Task DownloadMapsAsync(IEnumerable<ContentMap> maps, CancellationToken cancel)
    {
        List<ContentMap> wanted = maps.ToList();
        if (wanted.FirstOrDefault(m => !MapListing.IsExtra(m.Code)) is { } stock)
            throw new InvalidOperationException($"{stock.Code} comes with the game files. Choose Download again for those.");
        if (GameRunning) throw new InvalidOperationException("Close OpenSCCT before changing its downloaded maps.");
        Queue.Add(wanted);
        await ResumeMapsAsync(cancel);
    }

    public Task UpdateMapsAsync(CancellationToken cancel) => DownloadMapsAsync(MapListing.Updates(Index, Packs), cancel);

    public async Task ResumeMapsAsync(CancellationToken cancel)
    {
        ContentIndex index = Index is { FromOfflineCache: false } ? Index : await LoadMapsAsync(cancel);
        MapQueueResult result;
        using (var progress = ContentReporter()) result = await Queue.RunAsync(index, progress, cancel);
        Report(result.Summary, !result.Success && result.End != MapQueueEnd.Stopped);
    }

    public Task RemoveMapsAsync(IEnumerable<string> codes) => RunAsync("Removing maps", async _ =>
    {
        if (GameRunning) throw new InvalidOperationException("Close OpenSCCT before removing maps.");
        string[] extra = codes.Where(MapListing.IsExtra).ToArray();
        await Task.Run(() => { foreach (string code in extra) Packs.RemoveMap(code); });
        foreach (string code in extra) Queue.Remove(code);
        Report("Selected maps removed.");
    });

    private IProgress<DownloadProgress> DownloadReporter() => new Progress<DownloadProgress>(p =>
    {
        // Reports are posted to the window: the last ones can arrive after the work has ended.
        if (!Busy) return;
        Progress = p.Total > 0 ? (double)p.Received / p.Total : null;
        Report(ByteSize.Progress(p.Received, p.Total, p.BytesPerSecond));
    });

    private UiProgress<ContentDownloadProgress> ContentReporter() => new(p =>
    {
        Progress = p.Total > 0 ? p.Fraction : null;
        Report(p.Heading + (p.Total > 0 ? $": {Size(p.Received)} of {Size(p.Total)}" : "…")
            + (p.BytesPerSecond > 0 ? $" · {Size((long)p.BytesPerSecond)}/s" : string.Empty));
    });

    public static string Size(long bytes) => ByteSize.Mb(bytes);
    private void Notify() { if (!_disposed) Changed?.Invoke(); }
    public void Dispose() { _disposed = true; _work?.Cancel(); }
}
