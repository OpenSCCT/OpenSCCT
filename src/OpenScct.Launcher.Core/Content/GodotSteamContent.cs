using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Retail;
using OpenScct.Launcher.Versioning;
using OpenScct.Maps;

namespace OpenScct.Launcher.Content;

/// <summary>
/// Godot's base game content, in a fresh generation: downloaded from OpenSCCT-Content on GitHub, or built from
/// Steam app 13570 when the player chooses their own install.
/// </summary>
public sealed class GodotSteamContent(LauncherLayout layout)
{
    public static SemVersion MinimumGameVersion { get; } = SemVersion.Parse("0.8.166");
    public static bool SupportsClient(SemVersion? version) => version >= MinimumGameVersion;

    private readonly object _cache = new();
    private long _validatedAt;
    private DateTime _pointerTime;
    private string? _root;
    private bool _validated;

    /// <summary>A cleanup holds the build lock for seconds. A download started meanwhile waits for it.</summary>
    private volatile Task _cleaning = Task.CompletedTask;

    public static string? FindSource(string? chosenFolder = null)
    {
        var install = string.IsNullOrWhiteSpace(chosenFolder) ? RetailGame.FindSteam() : RetailGame.Inspect(chosenFolder);
        if (install is not { HasVersus: true }) return null;
        var versus = new FileInfo(install.Executable).Directory?.Parent;
        return versus?.Parent is { } game && SteamLibraryManifest.IsManifestInstall(game) ? versus.FullName : null;
    }

    public string? ActiveRoot()
    {
        lock (_cache)
        {
            // Both desktop clients poll readiness while drawing their libraries. Limit filesystem probes to once a second.
            DateTime pointerTime = File.GetLastWriteTimeUtc(Path.Combine(layout.Content, SteamContentInstall.PointerFile));
            if (!_validated || pointerTime != _pointerTime || Environment.TickCount64 - _validatedAt >= 1000)
            {
                _root = SteamContentInstall.ActiveRoot(layout.Content);
                _validatedAt = Environment.TickCount64;
                _pointerTime = pointerTime;
                _validated = true;
            }
            return _root;
        }
    }

    /// <param name="version">The installed game's version. Its folder is called "current" and cannot tell.</param>
    public async Task<string> BuildAsync(string versionDirectory, string version, string steamVersusFolder, IProgress<ContentProgress>? progress,
        CancellationToken cancel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(steamVersusFolder);
        string source = FindSource(steamVersusFolder)
            ?? throw new InvalidOperationException("Choose the installed Steam copy of Splinter Cell Chaos Theory (app 13570).");
        foreach (string code in SteamVersusMaps.All)
        {
            if (!File.Exists(Path.Combine(source, "Packages", "Maps", code + ".sdc")))
                throw new InvalidOperationException($"The Steam installation is missing {code}.sdc. Verify the game's files in Steam, then rebuild.");
        }
        var gameRoot = Directory.GetParent(source)!.FullName;
        if (ContainsPath(gameRoot, layout.Content) || ContainsPath(layout.Content, gameRoot))
            throw new InvalidOperationException("Choose a launcher data folder separate from your Steam installation.");
        string tool = await SteamBuildTools.ResolveAsync(versionDirectory, layout, cancel).ConfigureAwait(false);
        string python = layout.Platform.IsLinux ? Path.Combine(tool, "python", "bin", "python3") : Path.Combine(tool, "python", "python.exe");
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        return await PublishAsync(async (output, token) =>
        {
            string logPath = Path.Combine(layout.Content, "steam-build.log");
            using var log = new StreamWriter(logPath) { AutoFlush = true };
            var state = await ContentBuilder.RunAsync(python, version, source, output, ContentBuildPlan.DefaultJobs, progress,
                log.WriteLine, token, steamBase: true, toolDirectory: Path.Combine(tool, "repo", "content")).ConfigureAwait(false);
            if (!state.Ok)
                throw new InvalidOperationException($"Building content from Steam failed. Details are in {logPath}.");
        }, cancel).ConfigureAwait(false);
    }

    /// <summary>Opens the store a download goes into. Test hook for its waits.</summary>
    internal Func<string, HttpClient, ContentStore> OpenStore { get; set; } = (root, http) => new ContentStore(root, http);

    /// <summary>Test hook: the free bytes of a path's drive.</summary>
    internal Func<string, long?>? FreeSpaceOverride { get; set; }

    /// <summary>Test hook: whether a program reads the game files, in place of the process list.</summary>
    internal Func<bool>? InUseOverride { get; set; }

    private string Builds => Path.Combine(layout.Content, SteamContentInstall.BuildsDirectory);

    /// <summary>
    /// Where a download from GitHub grows. It has no generation's name, so the game never reads it, and it stays after a
    /// stop, a lost connection or a full disk.
    /// </summary>
    private string Unfinished => Path.Combine(Builds, "unfinished");

    /// <summary>In <see cref="Unfinished"/>: some packs were taken over from the installed files instead of downloaded.</summary>
    private const string ReusedMark = ".reused";

    /// <summary>The shared packs and base maps of the catalogue. Throws with a reason for the player when it has not all of them.</summary>
    private static List<Part> Parts(ContentIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        // The maps are left out of a list this launcher cannot read.
        if (index.Problem is { } problem) throw new InvalidDataException(problem);
        foreach (string id in PackedContent.SharedIds)
        {
            if (!index.Shared.Any(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"The OpenSCCT-Content list has no {id} pack. Try again later.");
        }

        return [.. index.Shared.Select(p => new Part(p, null)), .. BaseMaps(index).Select(m => new Part(null, m))];
    }

    /// <summary>The base maps every generation holds, as the GitHub catalogue has them.</summary>
    public static IReadOnlyList<ContentMap> BaseMaps(ContentIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        return SteamVersusMaps.All.Select(code => index.FindMap(code)
            ?? throw new InvalidDataException(index.Problem ?? $"The OpenSCCT-Content map list has no download for {code}.")).ToList();
    }

    /// <summary>Bytes a GitHub download of the base content takes.</summary>
    public static long DownloadSize(ContentIndex index) => Parts(index).Sum(p => p.Size);

    /// <summary>One archive of the base content: a shared pack or a base map.</summary>
    private sealed record Part(ContentSharedPack? Shared, ContentMap? Map)
    {
        public string Title => Shared is { } pack ? pack.Title.Length > 0 ? pack.Title : pack.Id : MapListing.CleanTitle(Map!.DisplayTitle);
        public long Size => Shared?.Download.Size ?? Map!.DownloadSize();
        /// <summary>As <c>installed.json</c> records it: the id and the archive's checksum.</summary>
        public string Identity => Shared is { } pack ? $"shared/{pack.Id}/{pack.Download.Sha256}" : $"{Map!.Id}/{Map.FullInstallHash}";
        public long Room => Shared is not null ? ContentSpace.Shared(Size) : ContentSpace.Map(Size);

        /// <summary>The store has it as the catalogue does, with every file the game cannot start without.</summary>
        public bool In(ContentStore store) => (Shared is { } pack ? store.HasSharedFiles(pack) : store.Has(Map!)) &&
            SteamContentInstall.RequiredFiles().Where(Holds).All(f => new FileInfo(Path.Combine(store.Root, f)) is { Exists: true, Length: > 0 });

        private bool Holds(string file) => Shared is { } pack
            ? pack.Contents.Any(c => file.Equals("shared/" + c, StringComparison.OrdinalIgnoreCase) || file.StartsWith("shared/" + c + "/", StringComparison.OrdinalIgnoreCase))
            : file.StartsWith("svmap/" + Map!.Code + "/", StringComparison.OrdinalIgnoreCase);

        public long PartialBytes(ContentStore store) => (Shared?.Download ?? Map!.Full) is { } archive ? store.PartialBytes(archive) : 0;
    }

    /// <summary>
    /// What game files there are, whether a stopped download waits, and with an <paramref name="index"/> from GitHub
    /// whether newer ones are out. Files built from Steam have no update.
    /// </summary>
    public GameFilesStatus Status(ContentIndex? index)
    {
        // Nothing is offered from a list that cannot be downloaded from now.
        List<Part>? parts = null;
        try { if (index is { FromOfflineCache: false }) parts = Parts(index); }
        catch (InvalidDataException) { /* The download says why. */ }

        string? root = ActiveRoot();
        ContentState? state = root is null ? null : ContentState.Load(root);
        GameFilesSource source = root is null ? GameFilesSource.None : BuiltFromSteam(root) ? GameFilesSource.Steam : GameFilesSource.GitHub;
        GameFilesUpdate? update = null;
        if (source == GameFilesSource.GitHub && parts is not null && Downloaded(root!))
        {
            HashSet<string> have = new ContentStore(root!, Offline).Installed().Select(c => c.Id + "/" + c.Sha256).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<Part> changed = parts.Where(p => !have.Contains(p.Identity)).ToList();
            if (changed.Count > 0) update = new GameFilesUpdate(changed.Select(p => p.Title).ToList(), changed.Sum(p => p.Size));
        }

        UnfinishedGameFiles? unfinished = null;
        if (Directory.Exists(Unfinished))
        {
            var store = new ContentStore(Unfinished, Offline);
            List<Part>? missing = parts?.Where(p => !p.In(store)).ToList();
            int total = parts?.Count ?? PackedContent.SharedIds.Count + SteamVersusMaps.All.Count;
            unfinished = new UnfinishedGameFiles(missing is null ? Math.Min(total, store.Installed().Count) : total - missing.Count, total,
                missing?.Select(p => p.Title).ToList() ?? [], missing?.Sum(p => Math.Max(0, p.Size - p.PartialBytes(store))));
        }

        return new GameFilesStatus(source, root, state?.Game, state?.Version, unfinished, update);
    }

    private static bool BuiltFromSteam(string root) => File.Exists(Path.Combine(root, ContentState.FileName));

    private static bool Downloaded(string root) => !BuiltFromSteam(root) && File.Exists(Path.Combine(root, "installed.json"));

    /// <summary>For stores that are only read.</summary>
    private static readonly HttpClient Offline = new();

    /// <summary>
    /// The player never had game files, so the other stock maps come along. Later downloads leave out the maps that
    /// were removed since.
    /// </summary>
    public bool IsFirstDownload(ContentStore packs) =>
        !File.Exists(Pointer) && !PackedContent.Installed(packs);

    /// <summary>
    /// Downloads the shared packs and the base maps from OpenSCCT-Content into a new generation and selects it once it is
    /// complete. The installed generation stays as it is until then. A download that ended early goes on where it was.
    /// </summary>
    /// <param name="again">
    /// Fetch everything, also what the installed files have. Otherwise a pack or map that has not changed is taken over
    /// from them.
    /// </param>
    public Task<string> DownloadAsync(ContentIndex index, HttpClient http, IProgress<ContentDownloadProgress>? progress, CancellationToken cancel,
        bool again = false)
    {
        ArgumentNullException.ThrowIfNull(http);
        List<Part> parts = Parts(index);
        cancel.ThrowIfCancellationRequested();
        // Copying, hashing and deleting gigabytes stays off the window's thread.
        return Task.Run(async () =>
        {
            await _cleaning.ConfigureAwait(false);
            Directory.CreateDirectory(Builds);
            using var buildLock = AcquireBuildLock();
            CleanGenerations();
            if (again && File.Exists(Path.Combine(Unfinished, ReusedMark))) SafeDelete.Tree(Unfinished, Builds);
            ContentStore store = OpenStore(Unfinished, http);
            var tally = new DownloadTally(progress);
            List<Part> missing = parts.Where(p => !p.In(store)).ToList();
            // Also when a file of it went missing: what is whole need not come again.
            if (!again && PointedGeneration() is { } id && Path.Combine(Builds, id) is var current && Downloaded(current))
            {
                tally.Check("the installed game files");
                var installed = new ContentStore(current, http);
                missing.RemoveAll(p => Adopt(p, installed, store, cancel));
            }

            long left = missing.Sum(p => p.Size);
            if (missing.Count > 0)
                ContentSpace.Ensure(Unfinished, missing.Sum(p => p.Room) + missing.Max(p => p.Size) - missing.Sum(p => p.PartialBytes(store)),
                    "The download of the game files", FreeSpaceOverride);
            for (int i = 0; i < missing.Count; i++)
            {
                Part part = missing[i];
                left -= part.Size;
                tally.Expect(missing.Count - i - 1, left);
                IProgress<PackProgress> report = tally.Start(part.Title, part.Size);
                if (part.Shared is { } pack) await store.InstallSharedAsync(pack, report, cancel).ConfigureAwait(false);
                else
                {
                    // A recorded map that lost a file would be taken for complete.
                    if (store.Has(part.Map!)) store.RemoveMap(part.Map!.Code);
                    await store.InstallMapAsync(part.Map!, ContentKind.Full, report, cancel).ConfigureAwait(false);
                }

                tally.Finish();
            }

            cancel.ThrowIfCancellationRequested();
            if (SteamContentInstall.MissingFile(Unfinished) is { } file)
                throw new InvalidDataException($"The game files on GitHub are incomplete: {file} is missing. Try again later, or build them from Steam.");
            return Publish();
        }, CancellationToken.None);
    }

    /// <summary>Takes a part over from the installed files. They stay untouched: the store never writes into an existing file.</summary>
    private bool Adopt(Part part, ContentStore installed, ContentStore store, CancellationToken cancel)
    {
        if (!part.In(installed)) return false;
        string mark = Path.Combine(Unfinished, ReusedMark);
        Directory.CreateDirectory(Unfinished);
        if (!File.Exists(mark)) File.WriteAllText(mark, string.Empty);
        return part.Shared is { } pack ? store.TryAdoptShared(installed, pack, LinkOrCopy, cancel) : store.TryAdoptMap(installed, part.Map!, LinkOrCopy, cancel);
    }

    /// <summary>A second name for the same file takes no room. Not every file system has them.</summary>
    private static void LinkOrCopy(string from, string to)
    {
        try { File.CreateHardLink(to, from); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { File.Copy(from, to, overwrite: false); }
    }

    /// <summary>Gives the complete download a generation's name and selects it.</summary>
    private string Publish()
    {
        foreach (string scratch in new[] { "downloads", ".staging", "cache", "replaced" }) TryDelete(Path.Combine(Unfinished, scratch), Unfinished);
        File.Delete(Path.Combine(Unfinished, ReusedMark));
        string id = Guid.NewGuid().ToString("N");
        string output = Path.Combine(Builds, id);
        Move(Unfinished, output);
        try { Select(id); }
        catch
        {
            Move(output, Unfinished);
            throw;
        }

        CleanGenerations();
        return output;
    }

    private static void Move(string from, string to)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A virus scanner reads new files for a moment.
                if (attempt >= 20) throw new IOException("The game files are downloaded, but another program has them open. Try again in a moment.", ex);
                Thread.Sleep(150);
            }
        }
    }

    private void Select(string id)
    {
        AtomicFile.WriteAllText(Pointer, JsonSerializer.Serialize(new { format = SteamContentInstall.Format, build = id }));
        lock (_cache) _validated = false;
    }

    /// <summary>Runs a conversion into a new generation and selects it when it is complete. A failed one leaves nothing.</summary>
    internal async Task<string> PublishAsync(Func<string, CancellationToken, Task> convert, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        return await Task.Run(async () =>
        {
            await _cleaning.ConfigureAwait(false);
            Directory.CreateDirectory(Builds);
            using var buildLock = AcquireBuildLock();
            // The active generation stays throughout the conversion. Earlier and interrupted ones make room for it.
            CleanGenerations();
            string id = Guid.NewGuid().ToString("N");
            string output = Path.Combine(Builds, id);
            Directory.CreateDirectory(output);
            bool published = false;
            try
            {
                await convert(output, cancel).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                if (SteamContentInstall.MissingFile(output) is { } missing)
                    throw new InvalidDataException("The game files are incomplete: " + missing + " is missing. Try again, or download them from GitHub.");
                Select(id);
                published = true;
            }
            finally
            {
                if (!published) TryDelete(output, Builds);
            }

            // A download that was stopped before is not wanted any more.
            TryDelete(Unfinished, Builds);
            CleanGenerations();
            return output;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes the generations that an earlier download or build left behind. Does nothing while a program that reads
    /// game files runs, or while another launcher prepares some.
    /// </summary>
    public Task CleanAsync() => _cleaning = Task.Run(() =>
    {
        try
        {
            if (!Directory.Exists(Builds)) return;
            using var buildLock = AcquireBuildLock();
            CleanGenerations();
            // A stopped update that nobody went on with for a week. Without playable files it stays.
            if (ActiveRoot() is not null && Directory.Exists(Unfinished) && new[] { Unfinished, Path.Combine(Unfinished, "downloads"), Path.Combine(Unfinished, "installed.json") }
                .Max(File.GetLastWriteTimeUtc) < DateTime.UtcNow.AddDays(-7)) TryDelete(Unfinished, Builds);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start tries again.
        }
    });

    private void CleanGenerations()
    {
        // The pointer's own text counts: its generation stays even when a file of it is missing.
        string? named = PointedGeneration();
        if (named is null && File.Exists(Pointer)) return;
        List<string> old = Directory.EnumerateDirectories(Builds)
            .Where(d => Guid.TryParseExact(Path.GetFileName(d), "N", out Guid id) && id.ToString("N") != named).ToList();
        if (old.Count == 0 || ContentInUse()) return;
        foreach (string dir in old) TryDelete(dir, Builds);
    }

    private string Pointer => Path.Combine(layout.Content, SteamContentInstall.PointerFile);

    /// <summary>The generation the pointer names, complete or not.</summary>
    private string? PointedGeneration()
    {
        try
        {
            if (!File.Exists(Pointer)) return null;
            using JsonDocument file = JsonDocument.Parse(File.ReadAllText(Pointer));
            return file.RootElement.ValueKind == JsonValueKind.Object && file.RootElement.TryGetProperty("build", out JsonElement build)
                && build.ValueKind == JsonValueKind.String && Guid.TryParseExact(build.GetString(), "N", out Guid id) ? id.ToString("N") : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private FileStream AcquireBuildLock()
    {
        try { return new FileStream(Path.Combine(layout.Content, "steam-build.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException("Could not prepare the Godot game files. Another launcher may already be preparing them.", ex); }
    }

    /// <summary>A game, the Editor, its tools or a server on this PC may read any generation.</summary>
    private bool ContentInUse()
    {
        if (InUseOverride is { } fake) return fake();
        if (new GameProcessProbe(layout.Platform).Running().Count > 0) return true;
        foreach (string name in new[] { "OpenSCCT Editor", "ose", "svm-server", "OpenSCCTUnreal", "OpenSCCTUnreal-Win64-Shipping" })
        {
            var processes = Process.GetProcessesByName(name);
            bool found = processes.Length > 0;
            foreach (var process in processes) process.Dispose();
            if (found) return true;
        }
        return false;
    }

    private static bool ContainsPath(string parent, string path)
    {
        string relative = Path.GetRelativePath(parent, path);
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private static void TryDelete(string dir, string builds)
    {
        try { SafeDelete.Tree(dir, builds); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* A running reader can still hold the retired generation. */ }
    }
}
