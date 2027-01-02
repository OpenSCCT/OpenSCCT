using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Update;

/// <summary>The answer of an update check.</summary>
public sealed record UpdateCheck(
    ReleaseFeed Feed,
    VersionedRelease? Latest,
    SemVersion? Installed,
    bool GameUpdateAvailable,
    bool LauncherUpdateAvailable)
{
    /// <summary>The version of the launcher the latest release carries (its own, not the game's), or null.</summary>
    public SemVersion? LatestLauncher { get; init; }

    /// <summary>A release newer than <see cref="Latest"/> and the installed version that has no build for this system, or null.</summary>
    public SemVersion? WithoutBuild { get; init; }

    /// <summary><see cref="Latest"/> has a build for this system.</summary>
    public bool Installable { get; init; }

    /// <summary>The published release of a version, or null when the list does not have it.</summary>
    public VersionedRelease? ReleaseOf(SemVersion version) =>
        Feed.Releases.FirstOrDefault(r => !r.Draft && SemVersion.TryParse(r.TagName, out SemVersion? tag) && tag == version) is { } release
            ? new VersionedRelease(version, release) { Store = Latest?.Store } : null;

    /// <summary>The newest published version, when the installed one is newer and is not published, such as after it was withdrawn. Null otherwise.</summary>
    public SemVersion? InsteadOf(SemVersion? installed) => installed is not null && Installable && Latest is { } latest && latest.Version < installed
        && Feed is { Problem: null, Source: ReleaseFeedSource.Network or ReleaseFeedSource.NotModified } && ReleaseOf(installed) is null ? latest.Version : null;

    /// <summary>What the check found, in words.</summary>
    public CheckLine Line => CheckLine.For(Feed, ProductName, Installed is not null, Latest is not null, GameUpdateAvailable, WithoutBuild);

    /// <summary>Why there is nothing to install, for a player without the game.</summary>
    public string NothingToInstall => CheckLine.NothingToInstall(Feed, ProductName, WithoutBuild);

    /// <summary>
    /// The same answer after an install: no second check is needed for it, which could fail and hide that the install went
    /// well.
    /// </summary>
    public UpdateCheck AfterInstall(SemVersion? installed) => this with { Installed = installed, GameUpdateAvailable = false };

    private const string ProductName = "OpenSCCT";
}

/// <summary>What an update downloads, and how much of that an earlier try has kept.</summary>
public sealed record UpdateSize(long Total, long Kept);

public enum InstallOutcome
{
    /// <summary>Installed and made current.</summary>
    Activated,

    /// <summary>Installed; becomes current when the running game exits.</summary>
    WaitingForGameToClose,

    AlreadyCurrent,
}

/// <summary>Raised for an update that must not be installed: no checksum, a wrong checksum, no game build.</summary>
public class UpdateRejectedException(string message) : Exception(message);

/// <summary>The steps of an install, for a caller that names them to the player.</summary>
public enum UpdatePhase
{
    /// <summary>Reading the file list and hashing the installed files it could reuse.</summary>
    CheckingFiles,

    /// <summary>Downloading changed files or the whole ZIP.</summary>
    Downloading,

    /// <summary>Building the version folder: unpacking the downloaded ZIP, or copying the unchanged files.</summary>
    Installing,

    /// <summary>Making the new version current (or pending); too short and too final to cancel.</summary>
    Activating,
}

public static class UpdatePhases
{
    /// <summary>The step as a title, such as "Downloading OpenSCCT".</summary>
    public static string Title(this UpdatePhase phase, string product) => phase switch
    {
        UpdatePhase.CheckingFiles => "Checking installed files",
        UpdatePhase.Downloading => "Downloading " + product,
        _ => "Installing " + product,
    };
}

/// <summary>Check, download, verify, install and switch, with no UI.</summary>
public sealed class UpdateService
{
    private const long MaxChecksumFileBytes = 1 << 20;
    private const long MaxFileListBytes = 32 << 20;

    private readonly LauncherLayout _layout;
    private readonly VersionStore _store;
    private readonly GitHubReleaseClient _github;
    private readonly IGameProcessProbe _games;
    private readonly ReleaseNames _names;

    public UpdateService(LauncherLayout layout, VersionStore store, GitHubReleaseClient github, HttpClient http, IGameProcessProbe games)
        : this(layout, store, github, http, games, ReleaseNames.Game)
    {
    }

    /// <summary>An update service for the product whose assets <paramref name="names"/> describes. Only the game updates the launcher.</summary>
    internal UpdateService(LauncherLayout layout, VersionStore store, GitHubReleaseClient github, HttpClient http, IGameProcessProbe games, ReleaseNames names)
    {
        ArgumentNullException.ThrowIfNull(names);
        _names = names;
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(github);
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(games);
        _layout = layout;
        _store = store;
        _github = github;
        Downloader = new ResumableDownloader(http);
        _games = games;
    }

    /// <summary>Told when an install moves to its next step.</summary>
    internal Action<UpdatePhase>? PhaseChanged { get; set; }

    /// <summary>Fetches every asset. Tests replace it with one that does not wait.</summary>
    internal ResumableDownloader Downloader { get; set; }

    private bool IsGame => ReferenceEquals(_names, ReleaseNames.Game);

    public async Task<UpdateCheck> CheckAsync(bool includePrereleases, SemVersion? launcherVersion, CancellationToken cancel)
    {
        ReleaseFeed feed = await _github.GetReleasesAsync(cancel).ConfigureAwait(false);
        VersionedRelease? newest = ReleasePicker.Latest(feed.Releases, includePrereleases);
        VersionedRelease? latest = newest;
        if (newest is not null)
        {
            // The game files release: in the list, or asked for by tag once it is older than the list's first page.
            ReleaseInfo? files = feed.Releases.FirstOrDefault(r => string.Equals(r.TagName, _names.StoreTag, StringComparison.Ordinal) && !r.Draft)
                ?? (HasBuild(newest) ? null : await _github.GetReleaseByTagAsync(_names.StoreTag, cancel).ConfigureAwait(false));
            newest = newest with { Store = files };
            // A release need not carry a build for every system. Select the newest one that actually publishes this
            // platform's build or launcher, including manifests in game-files. When none does, the newest still has the
            // release notes.
            latest = (IsGame ? ReleasePicker.Latest(feed.Releases, includePrereleases, _layout.Platform, files) : null) ?? newest;
        }

        SemVersion? installed = _store.Current();
        // A version that waits for the game to close is downloaded already: only something newer than that is an update.
        SemVersion? have = _store.Pending() ?? installed;
        bool game = latest is not null && HasBuild(latest) && (have is null || latest.Version > have);
        SemVersion? withoutBuild = newest is not null && !HasBuild(newest) && (have is null || newest.Version > have) ? newest.Version : null;
        // The launcher updates itself only to a newer launcher: a game release usually carries the same one again.
        // Only game releases carry it.
        SemVersion? latestLauncher = latest is null || !IsGame ? null : ReleasePicker.LauncherVersion(latest, _layout.Platform);
        bool launcher = latestLauncher is not null && launcherVersion is not null && latestLauncher > launcherVersion;
        return new UpdateCheck(feed, latest, installed, game, launcher) { LatestLauncher = latestLauncher, WithoutBuild = withoutBuild, Installable = latest is not null && HasBuild(latest) };
    }

    /// <summary>
    /// How much an install of <paramref name="release"/> would download. Reads the release's file list and the installed
    /// files and changes nothing. Not while an install runs.
    /// </summary>
    public async Task<UpdateSize> DownloadSizeAsync(VersionedRelease release, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (ReleasePicker.FilesAsset(release, _layout.Platform, _names) is { } list)
        {
            string expected = await ExpectedHashAsync(release, list, cancel).ConfigureAwait(false);
            string text = await Downloader.GetTextAsync(() => _github.CreateAssetRequest(list), MaxFileListBytes, cancel).ConfigureAwait(false);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))), expected, StringComparison.OrdinalIgnoreCase))
                throw new UpdateRejectedException($"{list.Name} does not match its published SHA-256.");
            var delta = new DeltaInstaller(_layout, _store, _github, Downloader);
            DeltaInstaller.Plan plan = await delta.PlanAsync(BuildFiles.Parse(text), _github.KnownReleases(), cancel).ConfigureAwait(false);
            return new UpdateSize(plan.DownloadBytes, delta.BytesKept(plan));
        }

        ReleaseAsset? zip = ReleasePicker.GameAsset(release, _layout.Platform, _names);
        return zip is null ? new UpdateSize(0, 0) : new UpdateSize(zip.Size, ResumableDownloader.BytesOnDisk(DownloadPath(release, zip), zip.Size));
    }

    private bool HasBuild(VersionedRelease release) =>
        ReleasePicker.FilesAsset(release, _layout.Platform, _names) is not null || ReleasePicker.GameAsset(release, _layout.Platform, _names) is not null;

    /// <summary>Folders a running game uses. A game whose exe path cannot be read counts as using every version.</summary>
    public IReadOnlyCollection<string> VersionDirsInUse()
    {
        IReadOnlyList<RunningGame> running = _games.Running();
        if (running.Count == 0)
        {
            return [];
        }

        if (running.Any(g => g.ExePath is null))
        {
            return _store.Installed().Select(_store.DirOf).ToList();
        }

        return running.Select(g => _store.VersionDirOf(g.ExePath!)).OfType<string>().Distinct(_layout.Platform.PathComparer).ToList();
    }

    /// <summary>Any copy of the game runs. Another copy uses the same game files, maps and settings.</summary>
    public bool GameRunning => _games.Running().Count > 0;

    /// <summary>The installed game runs. Only that one holds the program files.</summary>
    public bool OwnGameRunning => _games.Running().Any(IsOwn);

    /// <summary>The game was started from this installation. One whose exe path cannot be read counts as that.</summary>
    public bool IsOwn(RunningGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return game.ExePath is null || _store.VersionDirOf(game.ExePath) is not null;
    }

    /// <summary>
    /// Downloads, verifies and installs the game build of <paramref name="release"/>, then switches to it. With the
    /// release's file list only the files the player does not already have are downloaded; the whole zip is the
    /// fallback for a release without one, or when a file's asset can no longer be found.
    /// </summary>
    /// <param name="repair">Build the installed version again. Its good files are used, and the folder is replaced when the new one is complete.</param>
    public async Task<InstallOutcome> InstallAsync(VersionedRelease release, IProgress<DownloadProgress>? progress, CancellationToken cancel, IProgress<UpdatePhase>? phases = null,
        bool repair = false)
    {
        if (phases is null)
        {
            return await InstallCoreAsync(release, progress, repair, cancel).ConfigureAwait(false);
        }

        PhaseChanged = phases.Report;
        try
        {
            return await InstallCoreAsync(release, progress, repair, cancel).ConfigureAwait(false);
        }
        finally
        {
            PhaseChanged = null;
        }
    }

    private async Task<InstallOutcome> InstallCoreAsync(VersionedRelease release, IProgress<DownloadProgress>? progress, bool repair, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(release);
        cancel.ThrowIfCancellationRequested();
        LastZip = null;
        if (repair && OwnGameRunning)
        {
            throw new InvalidOperationException("Close OpenSCCT so that it can be repaired.");
        }

        if (!repair && _store.Current() is { } current && current == release.Version)
        {
            return InstallOutcome.AlreadyCurrent;
        }

        if (repair || !_store.IsInstalled(release.Version))
        {
            if (!await TryInstallChangedFilesAsync(release, progress, cancel).ConfigureAwait(false))
            {
                ReleaseAsset asset = ReleasePicker.GameAsset(release, _layout.Platform, _names)
                    ?? throw new UpdateRejectedException($"Release {release.Version} has no game build ({ReleasePicker.GameAssetName(release.Version, _layout.Platform, _names)}).");
                // Room for the ZIP and the folder it unpacks to, before anything is downloaded: the file list's size
                // when there is one, else at least the ZIP's own size again.
                // What an earlier try already downloaded needs no room again.
                DiskSpace.Ensure(_layout.Root,
                    asset.Size - ResumableDownloader.BytesOnDisk(DownloadPath(release, asset), asset.Size) + (_listedBuildSize ?? asset.Size), FreeSpaceProbe);
                PhaseChanged?.Invoke(UpdatePhase.Downloading);
                string zip = await DownloadVerifiedAsync(release, asset, progress, cancel).ConfigureAwait(false);
                PhaseChanged?.Invoke(UpdatePhase.Installing);
                // The ZIP is on disk now: its unpacked size is known exactly.
                DiskSpace.Ensure(_layout.Root, UnpackedSize(zip), FreeSpaceProbe);
                if (repair)
                {
                    _store.SetAside(release.Version);
                }

                _store.InstallFromZip(zip, release.Version);
                TryDeleteFile(zip);
                LastZip = asset.Size;
            }
        }

        // The version folder is complete: a stop from here on would only leave it behind for the next start to delete.
        PhaseChanged?.Invoke(UpdatePhase.Activating);
        RemoveOldDownloads(v => v <= release.Version);
        return FinishSwitch(release.Version);
    }

    /// <summary>Bytes the last install downloaded through the file list, and the build's full size (for the status line).</summary>
    public (long Downloaded, long BuildSize)? LastDelta { get; private set; }

    /// <summary>Bytes of the ZIP the last install downloaded, or null when it used the file list or downloaded nothing.</summary>
    internal long? LastZip { get; private set; }

    /// <summary>Test hook: the free bytes of a path's drive (null when unknown), in place of the drive's.</summary>
    internal Func<string, long?>? FreeSpaceProbe { get; set; }

    /// <summary>The build's size from the file list of the install in progress, when it has one (for the ZIP fallback's space check).</summary>
    private long? _listedBuildSize;

    /// <summary>The total size of the files in a downloaded ZIP; 0 when it cannot be read (the unpack then reports why).</summary>
    private static long UnpackedSize(string zip)
    {
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(zip);
            return archive.Entries.Sum(e => e.Length);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>
    /// The update through the file list. False when the release has none, or a file's asset is gone and the zip
    /// can stand in; a file list that is there but wrong is an error.
    /// </summary>
    private async Task<bool> TryInstallChangedFilesAsync(VersionedRelease release, IProgress<DownloadProgress>? progress, CancellationToken cancel)
    {
        LastDelta = null;
        _listedBuildSize = null;
        if (ReleasePicker.FilesAsset(release, _layout.Platform, _names) is not { } listAsset)
        {
            return false;
        }

        PhaseChanged?.Invoke(UpdatePhase.CheckingFiles);
        string listFile = await DownloadVerifiedAsync(release, listAsset, null, cancel).ConfigureAwait(false);
        BuildFiles files;
        try
        {
            files = BuildFiles.Parse(await File.ReadAllTextAsync(listFile, cancel).ConfigureAwait(false));
        }
        finally
        {
            TryDeleteFile(listFile);
        }

        _listedBuildSize = files.Files.Sum(f => f.Size);
        var delta = new DeltaInstaller(_layout, _store, _github, Downloader)
        {
            FreeSpaceProbe = FreeSpaceProbe,
            Copying = () => PhaseChanged?.Invoke(UpdatePhase.Installing),
        };
        DeltaInstaller.Plan plan;
        try
        {
            // The list of the check that offered this release. Reading it again would cost another request.
            plan = await delta.PlanAsync(files, _github.KnownReleases(), cancel).ConfigureAwait(false);
            PhaseChanged?.Invoke(plan.DownloadBytes > 0 ? UpdatePhase.Downloading : UpdatePhase.Installing);
            await delta.InstallAsync(release.Version, files, plan, progress, cancel).ConfigureAwait(false);
        }
        catch (BlobUnavailableException) when (ReleasePicker.GameAsset(release, _layout.Platform, _names) is not null)
        {
            return false;
        }

        LastDelta = (plan.DownloadBytes, files.Files.Sum(f => f.Size));
        return true;
    }

    /// <summary>Makes a pending version current once no game is running. Call on start and on a timer.</summary>
    public InstallOutcome? TryFinishPending()
    {
        SemVersion? pending = _store.Pending();
        return pending is null ? null : FinishSwitch(pending);
    }

    /// <summary>
    /// The housekeeping of a launcher start: a waiting version becomes current, a preview the player no longer wants is
    /// dropped and leftovers are deleted. Never throws, since a locked file must not keep the launcher from starting.
    /// Returns what went wrong, for the status line, or null.
    /// </summary>
    public string? Start(bool includePrereleases)
    {
        try
        {
            DiscardWaitingPreview(includePrereleases);
            TryFinishPending();
            RemoveOldVersions();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Could not finish the last update yet: " + ex.Message;
        }
    }

    /// <summary>
    /// Call before the game starts. Makes a waiting version current at once when the game has closed since the last look.
    /// False when it is still waiting: the game runs, and another start would be a second copy of the old version.
    /// </summary>
    public bool PrepareToPlay()
    {
        try
        {
            return TryFinishPending() is not InstallOutcome.WaitingForGameToClose;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file is in use. The current version is whole, and the next look tries the switch again.
            return true;
        }
    }

    /// <summary>What to say when <see cref="PrepareToPlay"/> is false.</summary>
    public const string WaitingMessage = "An update is ready. Close the running game to finish it, then play.";

    /// <summary>
    /// Without previews, a preview that waits for the game to close does not become current: it is deleted. True when there
    /// was one. Call when the setting changes.
    /// </summary>
    public bool DiscardWaitingPreview(bool includePrereleases)
    {
        if (includePrereleases || _store.Pending() is not { } pending)
        {
            return false;
        }

        // A release can also be a preview by its mark on GitHub alone.
        if (!pending.IsPrerelease && !_github.KnownReleases().Any(r => r.Prerelease && SemVersion.TryParse(r.TagName, out SemVersion? v) && v == pending))
        {
            return false;
        }

        _store.ClearPending();
        _store.Prune(VersionDirsInUse());
        return true;
    }

    /// <summary>
    /// Deletes the versions nothing needs any more, such as one an older launcher kept or one a game still used at the
    /// last update. A current version still in a folder of its own moves to the fixed one. Call on start, before any
    /// install.
    /// </summary>
    public void RemoveOldVersions()
    {
        if (!OwnGameRunning)
        {
            _store.Settle();
        }

        _store.Prune(VersionDirsInUse());
        if (_store.Current() is { } current)
        {
            // The current version's own folder may hold an unfinished launcher download.
            RemoveOldDownloads(v => v < current);
        }
    }

    /// <summary>
    /// Deletes what was downloaded for the versions <paramref name="done"/> names. Downloads for a newer one stay, so that
    /// an update given up half-way goes on where it stopped.
    /// </summary>
    private void RemoveOldDownloads(Func<SemVersion, bool> done)
    {
        try
        {
            if (!Directory.Exists(_layout.Downloads))
            {
                return;
            }

            foreach (string dir in Directory.GetDirectories(_layout.Downloads))
            {
                if (SemVersion.TryParse(Path.GetFileName(dir), out SemVersion? version) && done(version))
                {
                    SafeDelete.Tree(dir, _layout.Downloads);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftover downloads only cost disk space.
        }
    }

    /// <summary>Downloads and verifies the launcher exe of <paramref name="release"/> and stages it for the swap on restart.</summary>
    public async Task StageLauncherAsync(VersionedRelease release, LauncherSwap swap, IProgress<DownloadProgress>? progress, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(swap);
        if (!IsGame)
        {
            throw new InvalidOperationException("The launcher updates itself only from game releases.");
        }

        ReleaseAsset asset = ReleasePicker.LauncherAsset(release, _layout.Platform)
            ?? throw new UpdateRejectedException($"Release {release.Version} has no launcher ({_layout.Platform.LauncherFileName}).");
        // A folder of its own: the launcher's update runs beside an install, which clears the version folders.
        string folder = Path.Combine(_layout.Downloads, "launcher");
        DeleteOthers(folder, Path.GetFileName(asset.Name));
        string file = await DownloadVerifiedAsync(release, asset, progress, cancel, Path.Combine(folder, Path.GetFileName(asset.Name))).ConfigureAwait(false);
        swap.Stage(file, ReleasePicker.LauncherVersion(release, _layout.Platform));
        TryDeleteFile(file);
    }

    /// <summary>An older launcher that was never finished is not wanted any more.</summary>
    private static void DeleteOthers(string folder, string wanted)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (string file in Directory.GetFiles(folder).Where(f => !Path.GetFileName(f).StartsWith(wanted, StringComparison.OrdinalIgnoreCase))) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftover downloads only cost disk space.
        }
    }

    public bool Rollback()
    {
        if (OwnGameRunning)
        {
            throw new InvalidOperationException("Close OpenSCCT before switching versions.");
        }

        return _store.Rollback();
    }

    private InstallOutcome FinishSwitch(SemVersion version)
    {
        if (OwnGameRunning)
        {
            // The new folder is complete; the running game keeps its own. Switch when it exits.
            _store.MarkPending(version);
            return InstallOutcome.WaitingForGameToClose;
        }

        _store.Activate(version);
        _store.Prune(VersionDirsInUse());
        return InstallOutcome.Activated;
    }

    private string DownloadPath(VersionedRelease release, ReleaseAsset asset) =>
        Path.Combine(_layout.Downloads, release.Version.ToString(), Path.GetFileName(asset.Name));

    /// <summary>
    /// Downloads <paramref name="asset"/> and checks it against its published SHA-256. A mismatch is fetched once more, its
    /// checksum too: an earlier try may have left a damaged file, or the asset was replaced between the two requests.
    /// </summary>
    private async Task<string> DownloadVerifiedAsync(VersionedRelease release, ReleaseAsset asset, IProgress<DownloadProgress>? progress, CancellationToken cancel,
        string? target = null)
    {
        target ??= DownloadPath(release, asset);
        for (bool again = false; ; again = true)
        {
            string expected = await ExpectedHashAsync(release, asset, cancel).ConfigureAwait(false);
            await Downloader.DownloadAsync(
                () => _github.CreateAssetRequest(asset),
                target,
                new DownloadIdentity(asset.Id, asset.Size, asset.UpdatedAt),
                progress,
                cancel).ConfigureAwait(false);

            if (await Checksums.VerifyAsync(target, expected, cancel).ConfigureAwait(false))
            {
                return target;
            }

            TryDeleteFile(target);
            if (again)
            {
                throw new UpdateRejectedException($"{asset.Name} does not match its published SHA-256. The download was deleted; try again.");
            }
        }
    }

    private async Task<string> ExpectedHashAsync(VersionedRelease release, ReleaseAsset asset, CancellationToken cancel)
    {
        ReleaseAsset sums = ReleasePicker.ChecksumAsset(release, asset, _layout.Platform)
            ?? throw new UpdateRejectedException($"Release {release.Version} publishes no checksum for {asset.Name}; it will not be installed.");
        if (sums.Size > MaxChecksumFileBytes)
        {
            throw new UpdateRejectedException($"{sums.Name} is too large to be a checksum file.");
        }

        string text = await Downloader.GetTextAsync(() => _github.CreateAssetRequest(sums), MaxChecksumFileBytes, cancel).ConfigureAwait(false);
        return Checksums.FindExpected(text, asset.Name)
            ?? throw new UpdateRejectedException($"{sums.Name} has no SHA-256 for {asset.Name}; it will not be installed.");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
            string? dir = Path.GetDirectoryName(path);
            if (dir is not null && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover zip only costs disk space.
        }
    }
}
