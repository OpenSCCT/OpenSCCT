using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OpenScct.Maps;

/// <summary>Which archive of a map: everything the game needs, or what a server needs (manifest and sim).</summary>
public enum ContentKind
{
    Full = 0,
    Sim = 1,
}

/// <summary>One pack installed from the content index (<c>installed.json</c>).</summary>
public sealed record InstalledContent
{
    /// <summary>The map's id (<c>stock/AquaE</c>) or <c>shared/&lt;id&gt;</c>.</summary>
    public required string Id { get; init; }

    /// <summary>The map's code, or the shared pack's id.</summary>
    public required string Code { get; init; }

    public string Version { get; init; } = string.Empty;

    /// <summary>SHA-256 of the archive it came from.</summary>
    public string Sha256 { get; init; } = string.Empty;

    public ContentKind Kind { get; init; }

    public string ContentHash { get; init; } = string.Empty;

    public DateTimeOffset InstalledAt { get; init; }

    public bool IsShared => Id.StartsWith("shared/", StringComparison.Ordinal);
}

/// <summary>How far an install is: bytes received of the archive, then the extracting step.</summary>
public readonly record struct PackProgress(long Received, long Total, bool Extracting);

/// <summary>
/// Packs downloaded from OpenSCCT-Content (docs/CONTENT-PACKS.md) into one folder laid out like converted content:
/// <c>svmap/&lt;code&gt;/</c>, <c>shared/</c>, <c>installed.json</c>, <c>downloads/</c> and <c>cache/</c>. Every archive
/// is checked against the index's size and SHA-256, every extracted file against the map's manifest, and a map
/// replaces its old folder only once it is complete. Thread-safe; one install per code at a time.
/// </summary>
public sealed partial class ContentStore
{
    public const string Owner = "OpenSCCT";
    public const string Repo = "OpenSCCT-Content";
    public const string IndexUrl = $"https://raw.githubusercontent.com/{Owner}/{Repo}/main/index.json";
    public const string WebUrl = $"https://github.com/{Owner}/{Repo}";

    /// <summary>Largest index accepted.</summary>
    public const int MaxIndexBytes = 16 * 1024 * 1024;

    private const string InstalledFile = "installed.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly HttpClient _http;
    private readonly object _gate = new();
    private readonly Dictionary<string, SemaphoreSlim> _busy = new(StringComparer.OrdinalIgnoreCase);

    public ContentStore(string root, HttpClient http)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        _http = http ?? throw new ArgumentNullException(nameof(http));
        Root = Path.GetFullPath(root);
    }

    /// <summary>The game's packs folder: <c>%LOCALAPPDATA%\OpenSCCT\packs</c>.</summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenSCCT", "packs");

    public string Root { get; }

    /// <summary>The installed maps (a map root for MapCatalog).</summary>
    public string SvMapRoot => Path.Combine(Root, "svmap");

    public string SharedRoot => Path.Combine(Root, "shared");

    /// <summary>The index URL (tests and servers may point elsewhere).</summary>
    public string Source { get; init; } = IndexUrl;

    /// <summary>Browser mirror paths may resolve against Source; normal desktop indexes require absolute HTTPS URLs.</summary>
    public bool AllowRelativeDownloads { get; init; }

    private ContentIndex ReadIndex(string json) => ContentIndex.Parse(json, AllowRelativeDownloads ? new Uri(Source) : null).Downloads();

    /// <summary>The installed packs.</summary>
    public IReadOnlyList<InstalledContent> Installed()
    {
        lock (_gate)
        {
            return ReadInstalled();
        }
    }

    /// <summary>The installed entry of a map code, or null.</summary>
    public InstalledContent? InstalledMap(string code)
    {
        foreach (InstalledContent c in Installed())
        {
            if (!c.IsShared && string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(Path.Combine(SvMapRoot, c.Code, "manifest.json")))
            {
                return c;
            }
        }

        return null;
    }

    /// <summary>The map is installed as the index has it now (and at least as <paramref name="kind"/>).</summary>
    public bool Has(ContentMap map, ContentKind kind = ContentKind.Full)
    {
        ArgumentNullException.ThrowIfNull(map);
        return InstalledMap(map.Code) is { } c && IsCurrent(c, map, kind);
    }

    /// <summary>
    /// <see cref="Has"/> for an entry already read from <see cref="Installed"/>: a list of maps is compared without
    /// reading the file once a map.
    /// </summary>
    public bool Has(ContentMap map, InstalledContent entry)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(entry);
        return IsCurrent(entry, map, ContentKind.Full) && File.Exists(Path.Combine(SvMapRoot, entry.Code, "manifest.json"));
    }

    private static bool IsCurrent(InstalledContent c, ContentMap map, ContentKind kind)
    {
        if (c.Kind != ContentKind.Full && kind == ContentKind.Full) return false;
        if (string.Equals(c.Sha256, map.FullInstallHash, StringComparison.OrdinalIgnoreCase)) return true;
        // Gameplay compatibility does not imply current visuals/audio: a full pack can change without changing
        // the multiplayer ContentHash. Only a simulation-only request may reuse that compatible older install.
        return kind == ContentKind.Sim && (string.Equals(c.Sha256, map.Sim?.Sha256, StringComparison.OrdinalIgnoreCase) ||
            c.ContentHash.Length > 0 && string.Equals(c.ContentHash, map.ContentHash, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The index: fetched (sending the cached ETag), else the cached copy when offline. Throws
    /// <see cref="IOException"/> with a reason a player can read when there is neither.
    /// </summary>
    public async Task<ContentIndex> FetchIndexAsync(CancellationToken cancel)
    {
        string cacheDir = Path.Combine(Root, "cache");
        string cacheFile = Path.Combine(cacheDir, "index.json");
        string etagFile = Path.Combine(cacheDir, "index.etag");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            HttpResponseMessage answer = await AskForIndexAsync(ReadTag(cacheFile, etagFile), timeout.Token).ConfigureAwait(false);
            if (answer.StatusCode == HttpStatusCode.NotModified)
            {
                answer.Dispose();
                if (await ReadCachedIndexAsync(cacheFile, cancel).ConfigureAwait(false) is { } same) return same;
                // The cached copy is damaged or locked: fetch the whole list.
                answer = await AskForIndexAsync(null, timeout.Token).ConfigureAwait(false);
            }

            using HttpResponseMessage response = answer;
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxIndexBytes)
            {
                throw new IOException("The content index is too large.");
            }

            string text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            ContentIndex index = ReadIndex(text);
            SaveIndex(cacheFile, text, etagFile, response.Headers.ETag?.ToString());
            return index;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException
            && !cancel.IsCancellationRequested)
        {
            if (await ReadCachedIndexAsync(cacheFile, cancel).ConfigureAwait(false) is { } cached)
            {
                return cached with { FromOfflineCache = true };
            }

            throw e is OperationCanceledException
                ? new IOException("The map list did not load in time. Check your internet connection and try again.", e)
                : new IOException("The map list could not be loaded: " + e.Message, e);
        }
    }

    private async Task<HttpResponseMessage> AskForIndexAsync(string? etag, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Source);
        request.Headers.UserAgent.ParseAdd("OpenSCCT");
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
    }

    /// <summary>The ETag of the cached list, or null without one.</summary>
    private static string? ReadTag(string cacheFile, string etagFile)
    {
        try
        {
            return File.Exists(cacheFile) && File.Exists(etagFile) && File.ReadAllText(etagFile).Trim() is { Length: > 0 } etag ? etag : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The cached list, or null when there is none this game can read.</summary>
    private async Task<ContentIndex?> ReadCachedIndexAsync(string cacheFile, CancellationToken cancel)
    {
        try
        {
            return File.Exists(cacheFile) ? ReadIndex(await File.ReadAllTextAsync(cacheFile, cancel).ConfigureAwait(false)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Keeps the list for the next start and for offline play. Each file is replaced whole, and the old ETag goes first, so
    /// that it never stands beside another list. The cache is a help only: a list that loaded counts without it.
    /// </summary>
    private static void SaveIndex(string cacheFile, string text, string etagFile, string? etag)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
            File.Delete(etagFile);
            Replace(cacheFile, text);
            if (etag is not null) Replace(etagFile, etag);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A scanner has the file open, or the disk is full.
        }

        static void Replace(string file, string text)
        {
            string temp = file + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            try
            {
                File.WriteAllText(temp, text);
                File.Move(temp, file, overwrite: true);
            }
            finally
            {
                TryDelete(temp);
            }
        }
    }

    /// <summary>
    /// Downloads and installs a map (replacing an older copy of the same code once the new one is complete). A
    /// <see cref="ContentKind.Sim"/> install is for servers: manifest.json and sim/ only.
    /// </summary>
    public async Task<InstalledContent> InstallMapAsync(ContentMap map, ContentKind kind, IProgress<PackProgress>? progress, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (!ContentIndex.IsSafeCode(map.Code))
        {
            throw new InvalidDataException($"The map code {map.Code} is not a valid folder name.");
        }

        if (!map.CanDistribute)
            throw new InvalidDataException($"The catalogue has no download for {map.Code}.");

        SemaphoreSlim busy = Busy(map.Code);
        await busy.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (Has(map, kind) && InstalledMap(map.Code) is { } already)
            {
                return already;
            }

            CleanLeftovers();
            CheckLocalMap(map.Code);
            string stage = Staging("map-" + map.Code);
            try
            {
                string incoming;
                bool full;
                string identity;
                if (map.SteamRecipe is { } recipe)
                {
                    incoming = await BuildCommunityMapAsync(map, recipe, stage, progress, cancel).ConfigureAwait(false);
                    full = true;
                    identity = recipe.Fingerprint;
                }
                else
                {
                    var download = (kind == ContentKind.Sim ? map.Sim : map.Full)!;
                    string archive = await DownloadAsync(download, progress, cancel).ConfigureAwait(false);
                    try
                    {
                        progress?.Report(new PackProgress(download.Size, download.Size, true));
                        incoming = Path.Combine(stage, "map");
                        Extract(archive, incoming, cancel);
                    }
                    catch (Exception e) when (KeepsArchive(e))
                    {
                        KeepArchive(archive, download);
                        throw;
                    }
                    finally { TryDelete(archive); }
                    full = kind == ContentKind.Full || ReferenceEquals(map.Sim, map.Full);
                    identity = download.Sha256;
                }
                VerifyMap(incoming, requireAll: full);
                cancel.ThrowIfCancellationRequested();
                var entry = new InstalledContent
                {
                    Id = map.Id, Code = map.Code, Version = map.Version, Sha256 = identity,
                    Kind = full ? ContentKind.Full : ContentKind.Sim, ContentHash = map.ContentHash, InstalledAt = DateTimeOffset.UtcNow,
                };
                PublishMap(incoming, entry);
                return entry;
            }
            finally { TryDeleteDirectory(stage); }
        }
        finally
        {
            busy.Release();
        }
    }

    /// <summary>Downloads and installs a shared pack: each of its contents replaces the same name under shared/.</summary>
    public async Task<InstalledContent> InstallSharedAsync(ContentSharedPack pack, IProgress<PackProgress>? progress, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(pack);
        if (!ContentIndex.IsSafeCode(pack.Id))
        {
            throw new InvalidDataException($"The shared pack id {pack.Id} is not valid.");
        }

        SemaphoreSlim busy = Busy("shared/" + pack.Id);
        await busy.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            string archive = await DownloadAsync(pack.Download, progress, cancel).ConfigureAwait(false);
            string incoming = Staging("shared-" + pack.Id);
            try
            {
                progress?.Report(new PackProgress(pack.Download.Size, pack.Download.Size, true));
                Extract(archive, incoming, cancel);
                cancel.ThrowIfCancellationRequested();
                return PublishShared(incoming, pack);
            }
            catch (Exception e) when (KeepsArchive(e))
            {
                KeepArchive(archive, pack.Download);
                throw;
            }
            finally
            {
                TryDeleteDirectory(incoming);
                TryDelete(archive);
            }
        }
        finally
        {
            busy.Release();
        }
    }

    /// <summary>Moves a pack's extracted contents into shared/ and records it.</summary>
    private InstalledContent PublishShared(string incoming, ContentSharedPack pack)
    {
        var entry = new InstalledContent
        {
            Id = "shared/" + pack.Id, Code = pack.Id, Version = pack.Version, Sha256 = pack.Download.Sha256,
            Kind = ContentKind.Full, InstalledAt = DateTimeOffset.UtcNow,
        };
        using var lease = LockLibrary();
        Directory.CreateDirectory(SharedRoot);
        foreach (string name in pack.Contents.Count > 0 ? pack.Contents : Directory.EnumerateFileSystemEntries(incoming).Select(Path.GetFileName).OfType<string>())
        {
            MapPaths.ValidateRelative(name);
            string from = Path.Combine(incoming, name);
            string to = Path.Combine(SharedRoot, name);
            if (Directory.Exists(from))
            {
                ReplaceDirectory(from, to);
            }
            else if (File.Exists(from))
            {
                File.Move(from, to, overwrite: true);
            }
        }
        Record(entry);
        return entry;
    }

    /// <summary>Puts <paramref name="from"/> at <paramref name="to"/>, restoring the old folder if the move fails.</summary>
    private void ReplaceDirectory(string from, string to)
    {
        string? aside = null;
        if (Directory.Exists(to))
        {
            aside = Staging("old-shared-" + Path.GetFileName(to));
            MoveInUse(to, aside, "The shared game files are");
        }
        try
        {
            MoveInUse(from, to, "The new shared game files are");
        }
        catch
        {
            if (aside is not null && !Directory.Exists(to)) Directory.Move(aside, to);
            throw;
        }
        if (aside is not null) TryDeleteDirectory(aside);
    }

    /// <summary>Navigation is shared by matching converted and downloaded maps and survives map pack updates.</summary>
    public static string? BotNavigationPath(string root, string simHash, int formatVersion) =>
        ContentIndex.IsSha256(simHash) && formatVersion > 0
            ? Path.Combine(root, "bot-nav", $"{simHash}-v{formatVersion}.zip") : null;

    public async Task InstallBotNavigationAsync(ContentBotNavigation nav, Func<string, bool> matches,
        IProgress<PackProgress>? progress, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(nav);
        ArgumentNullException.ThrowIfNull(matches);
        string path = BotNavigationPath(Root, nav.SimHash, nav.FormatVersion)
            ?? throw new InvalidDataException("Invalid bot navigation identity.");
        if (!ContentDistribution.Matches(nav.ApprovedSha256, nav.Download.Sha256))
            throw new InvalidDataException("The catalogue has no valid checksum for this bot navigation.");

        SemaphoreSlim busy = Busy(path);
        await busy.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            if (matches(path)) return;

            string archive = await DownloadAsync(nav.Download, progress, cancel).ConfigureAwait(false);
            try
            {
                if (!matches(archive)) throw new InvalidDataException("The downloaded bot navigation is for a different map or game version.");
                cancel.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Move(archive, path, overwrite: true);
            }
            finally
            {
                TryDelete(archive);
            }
        }
        finally
        {
            busy.Release();
        }
    }

    /// <summary>The shared pack is installed as the index has it now.</summary>
    public bool HasShared(ContentSharedPack pack) =>
        Installed().Any(c => c.IsShared && string.Equals(c.Code, pack.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(c.Sha256, pack.Download.Sha256, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Removes an installed map (its folder and its entry). A map with a file open somewhere stays whole, with its
    /// entry, and an <see cref="IOException"/> says so.
    /// </summary>
    public void RemoveMap(string code)
    {
        if (!ContentIndex.IsSafeCode(code))
        {
            return;
        }

        string? gone = null;
        using (LockLibrary())
        {
            string folder = Path.Combine(SvMapRoot, code);
            if (Directory.Exists(folder))
            {
                // Moved first: a folder in use refuses the move as a whole instead of being half deleted, which left a
                // folder without an entry that no later download could replace.
                gone = Staging("removed-" + code);
                MoveInUse(folder, gone, $"The map {code} is");
            }

            try
            {
                lock (_gate)
                {
                    List<InstalledContent> list = ReadInstalled(strict: true);
                    list.RemoveAll(c => !c.IsShared && string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase));
                    WriteInstalled(list);
                }
            }
            catch
            {
                if (gone is not null) Directory.Move(gone, folder);
                throw;
            }
        }

        if (gone is not null) TryDeleteDirectory(gone);
    }

    /// <summary>The installed maps' folders and how much room they take. Maps put there by hand are not counted.</summary>
    public long InstalledMapBytes(Func<string, bool>? keep = null) =>
        Installed().Where(c => Clears(c, keep)).Sum(c => FolderBytes(Path.Combine(SvMapRoot, c.Code)));

    /// <summary>
    /// Removes every installed map, except the codes <paramref name="keep"/> names. Maps put in the folder by hand have
    /// no entry and stay. A map another program has open stays whole, with its entry. Returns how many went and stayed.
    /// </summary>
    public (int Removed, int InUse) ClearMaps(Func<string, bool>? keep = null)
    {
        using var lease = LockLibrary();
        var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var aside = new List<string>();
        int inUse = 0;
        lock (_gate)
        {
            List<InstalledContent> list = ReadInstalled(strict: true);
            foreach (InstalledContent entry in list.Where(c => Clears(c, keep)))
            {
                string folder = Path.Combine(SvMapRoot, entry.Code);
                try
                {
                    if (Directory.Exists(folder))
                    {
                        // Moved first: a folder in use refuses the move as a whole instead of being half deleted.
                        string gone = Staging("cleared-" + entry.Code);
                        Directory.Move(folder, gone);
                        aside.Add(gone);
                    }

                    removed.Add(entry.Id);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    inUse++;
                }
            }

            if (removed.Count > 0)
            {
                list.RemoveAll(c => removed.Contains(c.Id));
                WriteInstalled(list);
            }
        }

        foreach (string folder in aside) TryDeleteDirectory(folder);
        return (removed.Count, inUse);
    }

    private static bool Clears(InstalledContent entry, Func<string, bool>? keep) =>
        !entry.IsShared && ContentIndex.IsSafeCode(entry.Code) && keep?.Invoke(entry.Code) != true;

    /// <summary>The bytes of every file under a folder; 0 when there is none.</summary>
    public static long FolderBytes(string? folder)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return 0;
        try
        {
            return new DirectoryInfo(folder)
                .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0; // Something is changing the folder right now.
        }
    }

    private SemaphoreSlim Busy(string key)
    {
        lock (_gate)
        {
            if (!_busy.TryGetValue(key, out SemaphoreSlim? s))
            {
                s = new SemaphoreSlim(1, 1);
                _busy[key] = s;
            }

            return s;
        }
    }

    /// <summary>Extracts a pack, refusing any entry that would land outside <paramref name="dir"/>.</summary>
    internal static void Extract(string archive, string dir, CancellationToken cancel = default)
    {
        Directory.CreateDirectory(dir);
        string rootFull = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        using ZipArchive zip = ZipFile.OpenRead(archive);
        foreach (ZipArchiveEntry e in zip.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            string name = e.FullName.Replace('\\', '/');
            if (name.EndsWith('/'))
            {
                continue;
            }

            MapPaths.ValidateRelative(name);
            string target = Path.GetFullPath(Path.Combine(dir, name));
            if (!target.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The pack has a file outside its folder: {name}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            e.ExtractToFile(target, overwrite: false);
        }
    }

    /// <summary>
    /// Checks the extracted map against its manifest: every file it lists that is present has its size and SHA-256;
    /// with <paramref name="requireAll"/> every listed file must be present.
    /// </summary>
    internal static void VerifyMap(string dir, bool requireAll)
    {
        string manifest = Path.Combine(dir, "manifest.json");
        if (!File.Exists(manifest))
        {
            throw new InvalidDataException("The map pack has no manifest.json.");
        }

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifest));
        if (!doc.RootElement.TryGetProperty("files", out JsonElement files) || files.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The map's manifest lists no files.");
        }

        foreach (JsonProperty f in files.EnumerateObject())
        {
            MapPaths.ValidateRelative(f.Name);
            string path = Path.Combine(dir, f.Name);
            if (!File.Exists(path))
            {
                if (requireAll)
                {
                    throw new InvalidDataException($"The map pack is missing {f.Name}.");
                }

                continue;
            }

            long size = f.Value.TryGetProperty("size", out JsonElement s) && s.TryGetInt64(out long n) ? n : -1;

            // sim/*.json digests are of the canonical JSON (svmbuild canonical.file_digest, SvMapHash.FileDigest), not
            // the raw bytes, so only their size is checked here: the archive's SHA-256 was checked against the index,
            // and the game checks the canonical sim hash when it loads the map.
            bool canonical = f.Name.StartsWith("sim/", StringComparison.Ordinal) && f.Name.EndsWith(".json", StringComparison.Ordinal);
            string want = !canonical && f.Value.TryGetProperty("sha256", out JsonElement h) ? h.GetString() ?? string.Empty : string.Empty;
            if ((size >= 0 && new FileInfo(path).Length != size) || (want.Length > 0 && !string.Equals(Sha256Of(path), want, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException($"{f.Name} in the map pack does not match its manifest.");
            }
        }
    }

    private static string Sha256Of(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>
    /// A new folder name under <c>.staging/</c> (outside svmap/, so a half-made map is never listed as a map). The
    /// folder itself is not made.
    /// </summary>
    private string Staging(string what)
    {
        string dir = Path.Combine(Root, ".staging");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, what + "-" + Guid.NewGuid().ToString("N")[..8]);
    }

    // Installs can be initiated by the launcher, game or editor. Keep the short metadata commit
    // and directory swap together, preserving the previous map if publication fails.
    private FileStream LockLibrary()
    {
        Directory.CreateDirectory(Root);
        string file = Path.Combine(Root, ".install.lock");
        return Patiently(() => new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None),
            "Another OpenSCCT program is changing the maps right now. Try again in a moment.");
    }

    /// <summary>The waits between tries at a file something else has open (a virus scanner lets go within moments).</summary>
    private static readonly int[] BusyFileWaits = [50, 100, 200, 400, 750];

    /// <summary>For a finished download: only a scanner can have it, and giving up would throw the work away.</summary>
    private static readonly int[] DownloadWaits = [.. BusyFileWaits, 1000, 1000, 1500];

    /// <summary>Runs <paramref name="work"/>, again after a moment while a file is in use, then fails with <paramref name="problem"/>.</summary>
    private static T Patiently<T>(Func<T> work, string problem, int[]? waits = null)
    {
        waits ??= BusyFileWaits;
        for (int i = 0; ; i++)
        {
            try
            {
                return work();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (i >= waits.Length) throw new IOException(problem, e);
                Thread.Sleep(waits[i]);
            }
        }
    }

    /// <summary>Moves a folder that something may have open. <paramref name="what"/> starts the message: "The map X is".</summary>
    private static void MoveInUse(string from, string to, string what) => Patiently(() =>
    {
        Directory.Move(from, to);
        return true;
    }, what + " in use by another program, so nothing was changed. Close the game, the Editor and any folder window or program that has the files open, then try again.");

    private void CheckLocalMap(string code)
    {
        string folder = Path.Combine(SvMapRoot, code);
        if (Directory.Exists(folder) && InstalledMap(code) is null && IsWhole(folder))
            throw new InvalidOperationException($"A local map already uses {code}. Move or rename your copy before installing a community version.");
    }

    /// <summary>
    /// The folder has its manifest and every file it lists. One that does not is what an interrupted delete left of a
    /// map: no program can play it, and a new download takes its place (it is kept under replaced/, in case it was
    /// somebody's own unfinished map after all).
    /// </summary>
    private static bool IsWhole(string folder)
    {
        string manifest = Path.Combine(folder, "manifest.json");
        if (!File.Exists(manifest)) return false;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifest));
            return !doc.RootElement.TryGetProperty("files", out JsonElement files) || files.ValueKind != JsonValueKind.Object ||
                files.EnumerateObject().All(f => File.Exists(Path.Combine(folder, f.Name)));
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return true; // Not ours to judge: it stays.
        }
    }

    /// <summary>
    /// Deletes what earlier runs could not: replaced and removed maps that were still open, and downloads nobody came
    /// back for. Another program's install may be using fresh ones, so only what is older than a day goes.
    /// </summary>
    private void CleanLeftovers()
    {
        DateTime old = DateTime.UtcNow.AddDays(-1);
        try
        {
            // A map just moved aside keeps its old dates: the lock says that nobody is between two moves.
            using var lease = LockLibrary();
            string staging = Path.Combine(Root, ".staging"), downloads = Path.Combine(Root, "downloads");
            if (Directory.Exists(staging))
                foreach (string dir in Directory.EnumerateDirectories(staging).ToList())
                    if (Directory.GetCreationTimeUtc(dir) < old && Directory.GetLastWriteTimeUtc(dir) < old) TryDeleteDirectory(dir);
            if (Directory.Exists(downloads))
                foreach (string file in Directory.EnumerateFiles(downloads).ToList())
                    if (File.GetLastWriteTimeUtc(file) < old.AddDays(-6)) TryDelete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left for the next cleanup.
        }
    }

    private void PublishMap(string from, InstalledContent entry)
    {
        using var lease = LockLibrary();
        CheckLocalMap(entry.Code);
        string to = Path.Combine(SvMapRoot, entry.Code);
        Directory.CreateDirectory(SvMapRoot);
        string? aside = null;
        bool unlisted = false;
        if (Directory.Exists(to))
        {
            unlisted = InstalledMap(entry.Code) is null;
            aside = unlisted ? Path.Combine(Root, "replaced", entry.Code + "-" + Guid.NewGuid().ToString("N")[..8]) : Staging("old-" + entry.Code);
            Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
            MoveInUse(to, aside, $"The map {entry.Code} is");
        }
        try
        {
            MoveInUse(from, to, $"The new copy of {entry.Code} is");
            try { Record(entry); }
            catch { Directory.Move(to, from); throw; }
        }
        catch
        {
            if (aside is not null) Directory.Move(aside, to);
            throw;
        }
        if (aside is not null && !unlisted) TryDeleteDirectory(aside);
    }

    private void Record(InstalledContent entry)
    {
        lock (_gate)
        {
            List<InstalledContent> list = ReadInstalled(strict: true);
            list.RemoveAll(c => string.Equals(c.Id, entry.Id, StringComparison.OrdinalIgnoreCase) ||
                (!c.IsShared && !entry.IsShared && string.Equals(c.Code, entry.Code, StringComparison.OrdinalIgnoreCase)));
            list.Add(entry);
            WriteInstalled(list);
        }
    }

    /// <summary>
    /// The entries. A file that cannot be read now counts as none, except for a change (<paramref name="strict"/>):
    /// writing that back would forget every map.
    /// </summary>
    private List<InstalledContent> ReadInstalled(bool strict = false)
    {
        string file = Path.Combine(Root, InstalledFile);
        if (!File.Exists(file))
        {
            return [];
        }

        try
        {
            string text = strict ? Patiently(() => File.ReadAllText(file), "The list of downloaded maps is in use by another program. Try again in a moment.")
                : File.ReadAllText(file);
            return JsonSerializer.Deserialize<List<InstalledContent>>(text, Json) ?? [];
        }
        catch (Exception e) when (e is JsonException || !strict && e is (IOException or UnauthorizedAccessException))
        {
            return [];
        }
    }

    private void WriteInstalled(List<InstalledContent> list)
    {
        Directory.CreateDirectory(Root);
        string file = Path.Combine(Root, InstalledFile);
        string temp = file + ".tmp";
        string text = JsonSerializer.Serialize(list.OrderBy(c => c.Id, StringComparer.OrdinalIgnoreCase).ToList(), Json);
        Patiently(() =>
        {
            File.WriteAllText(temp, text);
            File.Move(temp, file, overwrite: true);
            return true;
        }, "The list of downloaded maps could not be saved, because another program has it open. Try again in a moment.");
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left for the next cleanup.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left for the next cleanup.
        }
    }
}
