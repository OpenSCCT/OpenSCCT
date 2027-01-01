using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Content;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;
using OpenScct.Maps;

namespace OpenScct.Launcher.Editor;

/// <summary>Installs an optional editor once, then delegates updates to its own supported CLI protocol.</summary>
public sealed partial class EditorService
{
    public const string ExeName = "OpenSCCT Editor.exe";
    public const string ManagedMarker = ".launcher-managed";
    public const string ReleasesPage = "https://github.com/OpenSCCT/OpenSCCT-Editor/releases";
    public static readonly SemVersion MinimumGameVersion = GodotSteamContent.MinimumGameVersion;
    public static readonly SemVersion MinimumSteamEditorVersion = SemVersion.Parse("0.2.54");
    public static bool SupportsSteamContent(SemVersion? version) => version >= MinimumSteamEditorVersion;
    private readonly LauncherLayout _layout;
    private readonly GitHubReleaseClient _github;
    private readonly TimeProvider _time;
    /// <summary>Fetches every asset. Tests replace it with one that does not wait.</summary>
    internal ResumableDownloader Downloader { get; set; }
    internal Func<string, SemVersion, CancellationToken, Task>? ProbeOverride { get; set; }
    internal Func<string, bool>? RunningOverride { get; set; }
    internal Func<ProcessStartInfo, Task>? RunCliOverride { get; set; }

    /// <param name="limit">Shared with the other products' release lists.</param>
    public EditorService(LauncherLayout layout, HttpClient http, GitHubRateLimit? limit = null, TimeProvider? time = null)
    {
        _layout = layout;
        _time = time ?? TimeProvider.System;
        _github = new GitHubReleaseClient(http, new ReleaseSource(ReleaseSource.DefaultOwner, "OpenSCCT-Editor", null), layout.EditorCache, time, limit);
        Downloader = new ResumableDownloader(http);
    }

    /// <summary>The releases of the last answer, without asking GitHub.</summary>
    public IReadOnlyList<ReleaseInfo> KnownReleases() => _github.KnownReleases();

    public EditorInstallation? Installed()
    {
        try
        {
            if (!File.Exists(Path.Combine(_layout.Editor, ExeName)) || !File.Exists(Path.Combine(_layout.Editor, "ose", "ose.exe"))) return null;
            return EditorManifest.Read(_layout.Editor).Installation;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return null;
        }
    }

    public async Task<EditorCheck> CheckAsync(bool includePrereleases, CancellationToken cancel)
    {
        ReleaseFeed feed = await _github.GetReleasesAsync(cancel).ConfigureAwait(false);
        EditorInstallation? installed = Installed();
        bool previews = includePrereleases || installed?.Version.IsPrerelease == true;
        EditorOffer? latest = feed.Releases.Select(Offer).OfType<EditorOffer>()
            .Where(o => previews || (!o.Release.Release.Prerelease && !o.Version.IsPrerelease))
            .OrderByDescending(o => o.Version).FirstOrDefault();
        return new EditorCheck(feed, latest, installed, latest is not null && (installed is null || latest.Version > installed.Version));
    }

    public static EditorOffer? Offer(ReleaseInfo release)
    {
        if (release.Draft || !SemVersion.TryParse(release.TagName, out SemVersion? version)) return null;
        string name = $"OpenSCCT-Editor-{version}-win-x64.zip";
        ReleaseAsset? archive = release.Assets.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        ReleaseAsset? metadata = release.Assets.FirstOrDefault(a => a.Name.Equals(name[..^4] + ".launcher.json", StringComparison.OrdinalIgnoreCase));
        var vr = new VersionedRelease(version, release);
        ReleaseAsset? checksum = archive is null ? null : ReleasePicker.ChecksumAsset(vr, archive);
        return archive is null || checksum is null || metadata is null ? null : new(vr, archive, checksum, metadata);
    }

    /// <summary>Missing prerequisites only; optional updates do not prevent offline use.</summary>
    public string? PrerequisiteProblem()
    {
        var installed = Installed();
        if (installed is not null && !SupportsSteamContent(installed.Version))
            return $"Update the Editor to {MinimumSteamEditorVersion} or later to use the installed game files.";
        SemVersion minimum = installed?.MinimumGameVersion > MinimumGameVersion ? installed.MinimumGameVersion : MinimumGameVersion;
        SemVersion? game = new VersionStore(_layout).Current();
        if (game is null || game < minimum) return $"Editor needs OpenSCCT {minimum} or later. Set up Editor to install the game.";
        return SteamContentInstall.ActiveRoot(_layout.Content) is null ? "The maps and assets the Editor needs are not installed. Set up Editor to download them." : null;
    }

    public bool IsRunning => (RunningOverride?.Invoke(_layout.Editor) ?? RunningIn(_layout.Editor)) || UpdateInProgress;

    public bool SharedContentInUse(Func<int, bool> isLiveBridge)
    {
        string cli = Path.Combine(_layout.Editor, "ose", "ose.exe");
        return (RunningOverride?.Invoke(_layout.Editor) ?? RunningIn(_layout.Editor,
            (pid, exe) => string.Equals(exe, cli, StringComparison.OrdinalIgnoreCase) && isLiveBridge(pid))) || UpdateInProgress;
    }

    public bool NeedsRecovery => File.Exists(Path.Combine(_layout.Editor, ".update", "journal.json"));

    public bool UpdateInProgress => IsUpdateInProgress(_layout.Editor);

    internal static bool IsUpdateInProgress(string editor)
    {
        string path = Path.Combine(editor, ".update", "swap.lock");
        if (!File.Exists(path)) return false;
        try { using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
        catch (FileNotFoundException) { return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    internal static bool RunningIn(string folder, Func<int, string, bool>? ignore = null)
    {
        // Reading the path of every process takes about a tenth of a second, and nothing runs in a folder that is not there.
        if (!Directory.Exists(folder)) return false;
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId) continue;
                try
                {
                    string? exe = process.MainModule?.FileName;
                    if (exe is not null && exe.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                        && ignore?.Invoke(process.Id, exe) != true) return true;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // A known editor whose path cannot be inspected is conservatively considered in use.
                    try { if (process.ProcessName is "OpenSCCT Editor" or "ose") return true; }
                    catch (InvalidOperationException) { }
                }
            }
        }
        return false;
    }

    public ProcessStartInfo StartInfo()
    {
        if (Installed() is null) throw new InvalidOperationException("Install the editor first.");
        if (PrerequisiteProblem() is { } problem) throw new InvalidOperationException(problem);
        if (UpdateInProgress) throw new InvalidOperationException("The editor updater is finishing. Wait for it to complete before opening the editor.");
        if (NeedsRecovery)
            throw new InvalidOperationException("An editor update needs to finish recovery before opening. Check for updates and try again.");
        return CreateStartInfo(Path.Combine(_layout.Editor, ExeName), _layout.Editor);
    }

    private ProcessStartInfo CreateStartInfo(string exe, string directory)
    {
        var info = new ProcessStartInfo(exe) { WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true };
        foreach (string key in new[] { "OSE_GAME_EXE", "OPENSCCT_EXE", "OSE_CONTENT", "OSE_OPENSCCT", "OSE_OPENSCCT_GIT", "SVM_CONTENT", "SVM_GAME_ROOT" }) info.Environment.Remove(key);
        info.Environment["OSE_LAUNCHER_ROOT"] = _layout.Root;
        return info;
    }

    /// <summary>The launcher installed this Editor, and files it cannot run without are missing or unreadable.</summary>
    public bool Damaged => Directory.Exists(_layout.Editor) && Installed() is null && !NeedsRecovery && File.Exists(Path.Combine(_layout.Editor, ManagedMarker));

    /// <summary>Why the Editor cannot be installed or repaired here, or null. Asked before anything is downloaded for it.</summary>
    public string? InstallProblem()
    {
        if (!_layout.Platform.Equals(LauncherPlatform.WindowsX64)) return "Editor installation is currently supported on Windows only.";
        if (NeedsRecovery || Installed() is not null || !Directory.Exists(_layout.Editor)) return null;
        if ((File.GetAttributes(_layout.Editor) & FileAttributes.ReparsePoint) != 0 || !Damaged)
            return $"The editor folder exists but is incomplete, and the launcher did not install it. Move {_layout.Editor} aside before installing; your files have been kept.";
        return IsRunning ? "The editor is damaged. Save your work and close the editor and its command-line tools so it can be repaired." : null;
    }

    /// <param name="offered">The version that is to be installed, or null.</param>
    public string? InstallProblem(SemVersion? offered) => InstallProblem()
        ?? (!NeedsRecovery && Installed() is { } installed && offered > installed.Version && !File.Exists(Path.Combine(_layout.Editor, ManagedMarker))
            ? $"The launcher did not install this Editor, so it cannot update it. Update it from the Editor itself, or move {_layout.Editor} aside first." : null);

    /// <returns>Where the damaged editor folder that was replaced is kept, or null.</returns>
    public async Task<string?> InstallOrUpdateAsync(EditorOffer offer, IProgress<EditorProgress>? progress, CancellationToken cancel)
    {
        if (!_layout.Platform.Equals(LauncherPlatform.WindowsX64)) throw new InvalidOperationException("Editor installation is currently supported on Windows only.");
        if (NeedsRecovery) await RecoverAsync(progress, cancel).ConfigureAwait(false);
        EditorInstallation? installed = Installed();
        if (installed is not null)
        {
            if (offer.Version <= installed.Version) return null;
            if (!File.Exists(Path.Combine(_layout.Editor, ManagedMarker)))
                throw new InvalidOperationException("This editor folder is not managed by the launcher. Keep it separate from the launcher installation.");
            if (IsRunning) throw new InvalidOperationException("Save your work and close the editor and its command-line tools before updating here. The editor can also update itself.");
            await UpdateAsync(offer, progress, cancel).ConfigureAwait(false);
            return null;
        }

        if (InstallProblem() is { } refused) throw new InvalidOperationException(refused);

        progress?.Report(new("Downloading editor"));
        string metadata = await SmallAssetAsync(offer.Metadata, cancel).ConfigureAwait(false);
        ValidateMetadata(metadata);
        string expected = Checksums.FindExpected(await SmallAssetAsync(offer.Checksum, cancel).ConfigureAwait(false), offer.Archive.Name)
            ?? throw new InvalidDataException("The editor archive has no valid published checksum.");
        string zip = Path.Combine(_layout.EditorDownloads, offer.Archive.Name);
        await Downloader.DownloadAsync(() => _github.CreateAssetRequest(offer.Archive), zip,
            new(offer.Archive.Id, offer.Archive.Size, offer.Archive.UpdatedAt),
            new InlineProgress<DownloadProgress>(p => progress?.Report(new("Downloading editor", p.Received, p.Total, p.BytesPerSecond))), cancel).ConfigureAwait(false);
        if (!await Checksums.VerifyAsync(zip, expected, cancel).ConfigureAwait(false))
        {
            File.Delete(zip);
            throw new InvalidDataException("The editor download did not match its published checksum. Try again.");
        }
        Directory.CreateDirectory(_layout.Root);
        string staging = Path.Combine(_layout.Root, ".editor-install-" + Guid.NewGuid().ToString("N"));
        try
        {
            progress?.Report(new("Verifying editor"));
            await ExtractAndValidateAsync(zip, staging, offer.Version, cancel).ConfigureAwait(false);
            EditorManifest package = EditorManifest.Read(staging);
            using (JsonDocument meta = JsonDocument.Parse(metadata))
            {
                if (package.MinimumGameVersion != meta.RootElement.GetProperty("minimumGameVersion").GetString())
                    throw new InvalidDataException("Editor package requirements do not match its release metadata.");
            }
            File.WriteAllText(Path.Combine(staging, ManagedMarker), "1");
            progress?.Report(new("Checking editor startup"));
            await (ProbeOverride is { } probe ? probe(staging, offer.Version, cancel) : ProbeAsync(staging, offer.Version, cancel)).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            string? kept = null;
            if (Directory.Exists(_layout.Editor))
            {
                // The download took a while: ask again. The folder can hold projects, so it is moved and never deleted.
                if (InstallProblem() is { } changed) throw new InvalidOperationException(changed);
                kept = Path.Combine(_layout.Root, "editor-preserved-" + Guid.NewGuid().ToString("N"));
                Directory.Move(_layout.Editor, kept);
            }
            try { Directory.Move(staging, _layout.Editor); }
            catch when (kept is not null)
            {
                Directory.Move(kept, _layout.Editor);
                throw;
            }
            progress?.Report(new("Editor installed"));
            try { File.Delete(zip); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Still being scanned. Only its room is lost. */ }
            return kept;
        }
        finally
        {
            if (Directory.Exists(staging)) SafeDelete.Tree(staging, _layout.Root);
        }
    }

    private static void ValidateMetadata(string text)
    {
        JsonDocument parsed;
        try { parsed = JsonDocument.Parse(text); }
        catch (JsonException ex) { throw new InvalidDataException("Editor release metadata could not be read.", ex); }
        using JsonDocument doc = parsed;
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("launcherProtocol", out JsonElement protocol) || protocol.ValueKind != JsonValueKind.Number || !protocol.TryGetInt32(out int value) || value != 1
            || !doc.RootElement.TryGetProperty("minimumGameVersion", out JsonElement minimum) || minimum.ValueKind != JsonValueKind.String
            || !SemVersion.TryParse(minimum.GetString(), out _))
            throw new InvalidDataException("This editor release does not support this launcher's integration protocol.");
    }

    private Task<string> SmallAssetAsync(ReleaseAsset asset, CancellationToken cancel) =>
        Downloader.GetTextAsync(() => _github.CreateAssetRequest(asset), 65536, cancel);

    internal static async Task ExtractAndValidateAsync(string zip, string folder, SemVersion expected, CancellationToken cancel)
    {
        Directory.CreateDirectory(folder);
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (ZipArchive archive = ZipFile.OpenRead(zip))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                cancel.ThrowIfCancellationRequested();
                string name = entry.FullName;
                const string prefix = "OpenSCCT Editor/";
                if (!name.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException("Editor archive must contain one OpenSCCT Editor folder.");
                name = name[prefix.Length..];
                if (name.Length == 0) continue;
                bool directory = name.EndsWith('/');
                string relative = directory ? name.TrimEnd('/') : name;
                if (!EditorManifest.SafeRelative(relative) || (entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
                    throw new InvalidDataException("The editor archive contains an unsafe path.");
                if (!directory && !extracted.Add(relative)) throw new InvalidDataException("The editor archive contains duplicate files.");
                string target = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
                if (directory) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await using Stream source = entry.Open();
                await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await source.CopyToAsync(output, cancel).ConfigureAwait(false);
            }
        }
        EditorManifest manifest = EditorManifest.Read(folder);
        if (manifest.Installation.Version != expected) throw new InvalidDataException("The editor package version does not match its release.");
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "version.json" };
        foreach (EditorFile file in manifest.Files)
        {
            if (file is null || !EditorManifest.SafeRelative(file.Path) || file.Size < 0 || string.IsNullOrEmpty(file.Sha256) || !Checksums.IsSha256Hex(file.Sha256) || !listed.Add(file.Path)
                || !manifest.Entries.Contains(file.Path.Split('/')[0], StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("The editor file manifest is invalid.");
            string path = Path.Combine(folder, file.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path) || new FileInfo(path).Length != file.Size || !await Checksums.VerifyAsync(path, file.Sha256, cancel).ConfigureAwait(false))
                throw new InvalidDataException("An editor package file is missing or damaged: " + file.Path);
        }
        if (!listed.SetEquals(extracted) || !new HashSet<string>(manifest.Entries, StringComparer.OrdinalIgnoreCase).SetEquals(extracted.Select(p => p.Split('/')[0]))
            || !listed.Contains(ExeName) || !listed.Contains("ose/ose.exe")
            || !listed.Contains("data_OpenScctEditor_windows_x86_64/OpenScctEditor.dll"))
            throw new InvalidDataException("The editor package is incomplete or contains unlisted files.");
    }

    private async Task ProbeAsync(string folder, SemVersion version, CancellationToken cancel)
    {
        string answer = Path.Combine(folder, ".update", "bootstrap-probe.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(answer)!);
        ProcessStartInfo start = CreateStartInfo(Path.Combine(folder, ExeName), folder);
        foreach (string argument in new[] { "--headless", "--", "--update-probe=" + answer }) start.ArgumentList.Add(argument);
        using Process process = StartProcess(start, "The editor startup check did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            // Only this private headless probe is terminated, never a user's editor session.
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false); }
            cancel.ThrowIfCancellationRequested();
            throw new IOException("The editor startup check timed out. The editor was not installed.");
        }
        if (process.ExitCode != 0 || !File.Exists(answer) || !SemVersion.TryParse(File.ReadAllText(answer).Trim(), out SemVersion? actual) || actual != version)
            throw new IOException("The downloaded editor did not pass its startup check. The editor was not installed.");
        File.Delete(answer);
    }

    private async Task UpdateAsync(EditorOffer offer, IProgress<EditorProgress>? progress, CancellationToken cancel)
    {
        ValidateMetadata(await SmallAssetAsync(offer.Metadata, cancel).ConfigureAwait(false));
        Directory.CreateDirectory(_layout.EditorDownloads);
        // Nothing of the editor runs now, so an older request to stop has nobody left to read it.
        foreach (string old in Directory.GetFiles(_layout.EditorDownloads, "cancel-*")) TryDelete(old);
        string cancellation = Path.Combine(_layout.EditorDownloads, "cancel-" + Guid.NewGuid().ToString("N"));
        Task stage = Task.CompletedTask;
        try
        {
            progress?.Report(new("Downloading editor update"));
            using (cancel.Register(() => { try { File.WriteAllText(cancellation, "cancel"); } catch (IOException) { } catch (UnauthorizedAccessException) { } }))
            {
                var shown = new InlineProgress<EditorProgress>(p => { if (!cancel.IsCancellationRequested) progress?.Report(p); });
                stage = RunCliAsync(["stage", "--version", offer.Version.ToString(), "--cancel-file", cancellation], shown, canCancel: true);
                await StopsAsync(stage, progress, cancel).ConfigureAwait(false);
            }
            cancel.ThrowIfCancellationRequested();
            // install-staged checks for running editor processes under the updater's locks.
            // The launcher's scan can still see the stage helper that just exited.
            progress?.Report(new("Installing editor update", CanCancel: false));
            string helper = Path.Combine(_layout.EditorDownloads, "cli-" + Guid.NewGuid().ToString("N"));
            Task install = Task.CompletedTask;
            try
            {
                CopyCli(Path.Combine(_layout.Editor, "ose"), helper);
                install = RunCliAsync(["install-staged", "--version", offer.Version.ToString()], progress, canCancel: false, Path.Combine(helper, "ose.exe"));
                await FinishesAsync(install).ConfigureAwait(false);
            }
            finally { After(install, () => CleanupUpdateHelper(helper)); }
            if (Installed() is not { } finished || finished.Version < offer.Version)
                throw new IOException("The editor updater did not finish on the requested version. Check the editor update log.");
        }
        finally { After(stage, () => TryDelete(cancellation)); }
    }

    /// <summary>The updater answers a stop within a second as a rule. After this long the player hears that it has not.</summary>
    private static readonly TimeSpan StopNotice = TimeSpan.FromSeconds(10);

    /// <summary>After this long nobody waits for a stopped updater any more. It gives up on a silent server after a minute.</summary>
    private static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(80);

    /// <summary>Far longer than a swap takes. It only keeps a hung updater from holding the launcher for good.</summary>
    private static readonly TimeSpan InstallLimit = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Waits for an updater that was asked to stop when <paramref name="cancel"/> was. It is never ended by force, since it
    /// may be in the middle of the files. When it takes too long it finishes on its own.
    /// </summary>
    private async Task StopsAsync(Task run, IProgress<EditorProgress>? progress, CancellationToken cancel)
    {
        try
        {
            await run.WaitAsync(cancel).ConfigureAwait(false);
            return;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested && !run.IsCompleted) { }

        try
        {
            await run.WaitAsync(StopNotice, _time, CancellationToken.None).ConfigureAwait(false);
            return;
        }
        catch (TimeoutException) when (!run.IsCompleted) { progress?.Report(new("Stopping editor update")); }

        try { await run.WaitAsync(StopLimit, _time, CancellationToken.None).ConfigureAwait(false); }
        catch (TimeoutException) when (!run.IsCompleted) { throw new OperationCanceledException("The editor updater is still finishing.", cancel); }
    }

    /// <summary>Waits for an updater that must not be stopped, and not for ever.</summary>
    private async Task FinishesAsync(Task run)
    {
        try { await run.WaitAsync(InstallLimit, _time).ConfigureAwait(false); }
        catch (TimeoutException) when (!run.IsCompleted) { throw new IOException("The Editor’s updater has not finished yet. Leave it running, and try again in a few minutes."); }
    }

    /// <summary>Cleans up when the updater has ended: now, or later when nobody waits for it any more.</summary>
    private static void After(Task run, Action clean)
    {
        if (run.IsCompleted) clean();
        else run.ContinueWith(ended => { _ = ended.Exception; clean(); }, TaskScheduler.Default);
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* The next update deletes it. */ }
    }

    /// <summary>Sentences of the updater that tell the player what to do. Everything else it writes is for the log.</summary>
    private static readonly string[] Told = ["folder is read-only", "Not enough disk space", "Save your work"];

    [DoesNotReturn]
    internal static void Fail(string own, string? said) => throw (said is not { Length: > 0 } ? new IOException(own)
        : Told.Any(t => said.Contains(t, StringComparison.OrdinalIgnoreCase)) ? new IOException(said) : new IOException(own, new IOException("The updater said: " + said)));

    internal void CleanupUpdateHelper(string helper)
    {
        // Windows/security scanners can briefly hold the copied executable after the CLI exits.
        // Cleanup must not replace the updater's result (including an actual install failure).
        try { SafeDelete.Tree(helper, _layout.EditorDownloads); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not remove temporary editor updater '{0}': {1}", helper, ex.Message);
        }
    }

    private static void CopyCli(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException("The editor helper contains a linked file.");
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }
        foreach (string directory in Directory.EnumerateDirectories(source))
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new IOException("The editor helper contains a linked folder.");
            CopyCli(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }

    /// <summary>Recover an interrupted swap without requiring a newer release or a working installed executable.</summary>
    public async Task RecoverAsync(IProgress<EditorProgress>? progress, CancellationToken cancel)
    {
        if (!NeedsRecovery) return;
        cancel.ThrowIfCancellationRequested();
        if (IsRunning) throw new InvalidOperationException("Wait for the editor updater to finish, or close the editor before recovering its installation.");
        string source = RecoveryCli(_layout.Editor)
            ?? throw new IOException("The interrupted editor update has no usable recovery helper. Keep the editor folder and restore its release package before retrying.");
        string helper = Path.Combine(_layout.EditorDownloads, "recovery-" + Guid.NewGuid().ToString("N"));
        bool started = false, recovered = false;
        try
        {
            CopyCli(source, helper);
            cancel.ThrowIfCancellationRequested();
            progress?.Report(new("Recovering editor update", CanCancel: false));
            ProcessStartInfo start = CreateStartInfo(Path.Combine(helper, "ose.exe"), helper);
            foreach (string argument in new[] { "update", "recover", "--install", _layout.Editor, "--no-restart" }) start.ArgumentList.Add(argument);
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            Process process = StartProcess(start, "The editor recovery helper did not start.");
            started = true;
            Task<(int Code, string Detail)> run = ReadAsync(process);
            await FinishesAsync(run).ConfigureAwait(false);
            (int code, string detail) = await run.ConfigureAwait(false);
            if (code == 2) throw new InvalidOperationException("Another editor updater is recovering this installation. Wait for it to finish.");
            if (code != 0 || NeedsRecovery || Installed() is null)
                Fail("The editor could not recover the interrupted update. Its files have been kept.", detail.Trim());
            recovered = true;
            progress?.Report(new("Editor recovered"));
        }
        // A failed recovery may register this executable to retry at sign-in. Keep it until recovery succeeds.
        finally { if ((!started || recovered) && Directory.Exists(helper)) SafeDelete.Tree(helper, _layout.EditorDownloads); }

        static async Task<(int, string)> ReadAsync(Process process)
        {
            using (process)
            {
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> error = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                await output.ConfigureAwait(false);
                return (process.ExitCode, await error.ConfigureAwait(false));
            }
        }
    }

    internal static string? RecoveryCli(string install)
    {
        // Do not trust journal paths: only consider known package locations under this installation.
        var candidates = new List<string> { Path.Combine(install, "ose") };
        string update = Path.Combine(install, ".update");
        if (Directory.Exists(update))
        {
            candidates.AddRange(Directory.EnumerateDirectories(update)
                .Where(d => (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Select(d => Path.Combine(d, "ose")));
        }
        return candidates.FirstOrDefault(c => Directory.Exists(c) && (File.GetAttributes(c) & FileAttributes.ReparsePoint) == 0
            && File.Exists(Path.Combine(c, "ose.exe")) && (File.GetAttributes(Path.Combine(c, "ose.exe")) & FileAttributes.ReparsePoint) == 0);
    }

    private async Task RunCliAsync(string[] arguments, IProgress<EditorProgress>? progress, bool canCancel, string? helperExe = null)
    {
        string executable = helperExe ?? Path.Combine(_layout.Editor, "ose", "ose.exe");
        ProcessStartInfo start = CreateStartInfo(executable, Path.GetDirectoryName(executable)!);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.ArgumentList.Add("update");
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        start.ArgumentList.Add("--install"); start.ArgumentList.Add(_layout.Editor); start.ArgumentList.Add("--json");
        if (RunCliOverride is { } run)
        {
            await run(start).ConfigureAwait(false);
            return;
        }
        using Process process = StartProcess(start, "The editor updater did not start.");
        Task<string> error = process.StandardError.ReadToEndAsync();
        string? status = null, problem = null;
        while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            try
            {
                using JsonDocument json = JsonDocument.Parse(line);
                JsonElement root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.String) continue;
                if (type.GetString() == "progress")
                {
                    long received = root.TryGetProperty("received", out JsonElement r) && r.ValueKind == JsonValueKind.Number && r.TryGetInt64(out long rv) ? rv : 0;
                    long total = root.TryGetProperty("total", out JsonElement t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt64(out long tv) ? tv : 0;
                    double rate = root.TryGetProperty("bytesPerSecond", out JsonElement b) && b.ValueKind == JsonValueKind.Number && b.TryGetDouble(out double bv) ? bv : 0;
                    progress?.Report(new(canCancel ? "Downloading editor update" : "Installing editor update", received, total, rate, canCancel));
                }
                else if (type.GetString() == "result")
                {
                    status = root.TryGetProperty("status", out JsonElement state) && state.ValueKind == JsonValueKind.String ? state.GetString() : null;
                    problem = root.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.String ? message.GetString() : null;
                    problem ??= root.TryGetProperty("problem", out JsonElement issue) && issue.ValueKind == JsonValueKind.String ? issue.GetString() : null;
                }
            }
            catch (JsonException) { /* Older helper logs may accompany the structured terminal result. */ }
        }
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        string stderr = await error.ConfigureAwait(false);
        if (status == "cancelled") throw new OperationCanceledException("Editor update cancelled.");
        if (process.ExitCode == 2 || status == "busy") throw new InvalidOperationException("Another editor update is running. Let it finish, then try again.");
        if (process.ExitCode != 0 || status is not ("staged" or "current" or "installed"))
            Fail("The editor update did not complete. Your existing files were kept.", problem ?? stderr.Trim());
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private static Process StartProcess(ProcessStartInfo start, string problem)
    {
        try { return Process.Start(start) ?? throw new IOException(problem); }
        catch (Win32Exception ex) { throw new IOException(problem + " " + ex.Message, ex); }
    }
}
