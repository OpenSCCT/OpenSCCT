using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Versioning;

namespace OpenScct.Launcher.Update;

/// <summary>A file of the build list is not on GitHub (any more): its release or the asset was deleted.</summary>
public sealed class BlobUnavailableException(string message) : UpdateRejectedException(message);

/// <summary>
/// Installs a build from its file list (<see cref="BuildFiles"/>): every file the player already has in an installed
/// version (same SHA-256) is copied from there, only the others are downloaded, each as its gzipped release asset,
/// and every file is checked against its SHA-256 before the new version folder is renamed into place. A changed file
/// whose entry lists a binary patch from a version the player has is made from that file and the (much smaller) patch
/// instead; when the patch is missing or does not apply, the file's blob is downloaded after all. A download that turns
/// out damaged is fetched once more. Blobs are named by their content, so every version shares one download folder and
/// an update given up half-way leaves its finished files to the next one.
/// </summary>
public sealed class DeltaInstaller
{
    private readonly LauncherLayout _layout;
    private readonly VersionStore _store;
    private readonly GitHubReleaseClient _github;
    private readonly ResumableDownloader _downloader;

    public DeltaInstaller(LauncherLayout layout, VersionStore store, GitHubReleaseClient github, ResumableDownloader downloader)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(github);
        ArgumentNullException.ThrowIfNull(downloader);
        _layout = layout;
        _store = store;
        _github = github;
        _downloader = downloader;
    }

    /// <summary>
    /// A file made by patching a local file: the patch, its asset, and the file's own blob (null when that is gone),
    /// which is downloaded instead if the patch does not apply.
    /// </summary>
    public sealed record PatchStep(BuildFile File, BuildPatch Patch, ReleaseAsset Asset, ReleaseAsset? Fallback);

    /// <summary>What an install will download, worked out before anything is fetched.</summary>
    public sealed record Plan(
        IReadOnlyDictionary<string, string> Local,
        IReadOnlyList<(BuildFile File, ReleaseAsset Asset)> Downloads,
        IReadOnlyList<PatchStep> Patches)
    {
        /// <summary>Bytes to download: each asset once (a pack holds many files), plus every patch.</summary>
        public long DownloadBytes => Assets().Sum(a => a.Size);

        /// <summary>Every asset to download, once.</summary>
        internal IEnumerable<ReleaseAsset> Assets() => Downloads.DistinctBy(d => Key(d.File)).Select(d => d.Asset).Concat(Patches.Select(p => p.Asset));

        /// <summary>The asset a file is in. Its tag and name say so; an id is only known for a release in the list.</summary>
        internal static (string Tag, string Name) Key(BuildFile file) => (file.Blob!.Tag, file.Blob.Name);
    }

    /// <summary>The folder the blobs of every version are downloaded to.</summary>
    internal static string BlobFolder(LauncherLayout layout) => Path.Combine(layout.Downloads, "blobs");

    /// <summary>Test hook: the free bytes of a path's drive (null when unknown), in place of the drive's.</summary>
    internal Func<string, long?>? FreeSpaceProbe { get; init; }

    /// <summary>Told when the downloads and patches are done and only copying is left.</summary>
    internal Action? Copying { get; init; }

    /// <summary>
    /// Finds the files the player already has (by hashing the installed versions' files of the right sizes) and the
    /// release asset of each file still missing: the smallest usable patch from a local file when there is one, else
    /// the file's blob. Throws <see cref="BlobUnavailableException"/> when a file has neither.
    /// </summary>
    public async Task<Plan> PlanAsync(BuildFiles files, IReadOnlyList<ReleaseInfo> feed, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(feed);
        Dictionary<string, string> local = await IndexInstalledAsync(files, cancel).ConfigureAwait(false);

        var releases = new Dictionary<string, ReleaseInfo?>(StringComparer.OrdinalIgnoreCase);
        foreach (ReleaseInfo r in feed)
        {
            releases.TryAdd(r.TagName, r);
        }

        var downloads = new List<(BuildFile, ReleaseAsset)>();
        var patches = new List<PatchStep>();
        var queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (BuildFile f in files.Files)
        {
            if (local.ContainsKey(f.Sha256) || !queued.Add(f.Sha256))
            {
                continue;
            }

            BlobRef blob = f.Blob!;
            ReleaseAsset? blobAsset = await FindAssetAsync(releases, blob.Tag, blob.Name, blob.Size, cancel).ConfigureAwait(false);

            // The smallest patch from a file the player has, when it is smaller than the blob (or the blob is gone).
            PatchStep? step = null;
            foreach (BuildPatch patch in (f.Patches ?? []).Where(p => local.ContainsKey(p.From)).OrderBy(p => p.Size))
            {
                if (blobAsset is not null && patch.Size >= blobAsset.Size)
                {
                    break;
                }

                // A patch missing from its release is skipped: the next patch or the blob stands in.
                if (await FindAssetAsync(releases, patch.Tag, patch.Name, patch.Size, cancel).ConfigureAwait(false) is { } patchAsset)
                {
                    step = new PatchStep(f, patch, patchAsset, blobAsset);
                    break;
                }
            }

            if (step is not null)
            {
                patches.Add(step);
            }
            else
            {
                downloads.Add((f, blobAsset ?? throw new BlobUnavailableException($"{f.Path} is not available: release {blob.Tag} has no {blob.Name}.")));
            }
        }

        return new Plan(local, downloads, patches);
    }

    /// <summary>Builds the version folder from the plan: copies what is local, downloads, patches and unpacks the rest.</summary>
    public async Task<string> InstallAsync(SemVersion version, BuildFiles files, Plan plan, IProgress<DownloadProgress>? progress, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(plan);
        cancel.ThrowIfCancellationRequested();
        var local = new Dictionary<string, string>(plan.Local, StringComparer.OrdinalIgnoreCase);
        string blobs = BlobFolder(_layout);
        string staging = _store.NewStagingDir(version);
        try
        {
            EnsureFreeSpace(staging, blobs, files, plan);
            long total = plan.DownloadBytes;
            long done = 0;

            async Task<string> DownloadAsync(ReleaseAsset asset)
            {
                string path = BlobPath(blobs, asset);
                long before = done;
                var inner = progress is null ? null : new SyncProgress<DownloadProgress>(p =>
                    progress.Report(new DownloadProgress(before + p.Received, Math.Max(total, before + p.Received), p.BytesPerSecond)));
                try
                {
                    await _downloader.DownloadAsync(() => _github.CreateAssetRequest(asset), path,
                        new DownloadIdentity(asset.Id, asset.Size, asset.UpdatedAt), inner, cancel).ConfigureAwait(false);
                }
                catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                {
                    throw new BlobUnavailableException($"{asset.Name} is not on GitHub any more. Check for updates again.");
                }

                done += asset.Size;
                return path;
            }

            // Downloads an asset and unpacks its files. A damaged download (a bad disk, a proxy that changed it) is
            // deleted and fetched once more: kept, it would fail every later try as well.
            async Task UnpackAssetAsync(ReleaseAsset asset, IReadOnlyList<BuildFile> wanted)
            {
                long before = done;
                for (bool again = false; ; again = true)
                {
                    string blob = await DownloadAsync(asset).ConfigureAwait(false);
                    BuildFile? bad = null;
                    foreach (BuildFile file in wanted)
                    {
                        if (await TryUnpackAsync(blob, file, staging, cancel).ConfigureAwait(false) is not { } dest)
                        {
                            bad = file;
                            break;
                        }

                        local[file.Sha256] = dest;
                    }

                    if (bad is null)
                    {
                        return;
                    }

                    File.Delete(blob);
                    done = before;
                    if (again)
                    {
                        throw new UpdateRejectedException($"{bad.Path} does not match its published SHA-256. The download was deleted; try again.");
                    }
                }
            }

            // Downloads first, each asset once (a pack holds many small files), every file unpacked straight into its
            // place and checked.
            foreach (var group in plan.Downloads.GroupBy(d => Plan.Key(d.File)))
            {
                await UnpackAssetAsync(group.First().Asset, group.Select(d => d.File).ToList()).ConfigureAwait(false);
            }

            // Then the patched files, each from the local file its patch was made from. A patch that cannot be
            // downloaded or does not apply (damaged, or the local file is not the one it was made from) gives way to
            // the file's blob.
            foreach (PatchStep step in plan.Patches)
            {
                cancel.ThrowIfCancellationRequested();
                BuildFile file = step.File;
                string dest = Target(staging, file.Path);
                string? patchFile = null;
                long doneBefore = done;
                try
                {
                    patchFile = await DownloadAsync(step.Asset).ConfigureAwait(false);
                    await ApplyPatchAsync(local[step.Patch.From], patchFile, dest, file, cancel).ConfigureAwait(false);
                    local[file.Sha256] = dest;
                    continue;
                }
                catch (Exception ex) when (!cancel.IsCancellationRequested
                    && ex is InvalidDataException or IOException or UnauthorizedAccessException or HttpRequestException or KeyNotFoundException or BlobUnavailableException)
                {
                    if (patchFile is not null)
                    {
                        TryDeleteFile(patchFile);
                    }

                    if (step.Fallback is null)
                    {
                        throw new UpdateRejectedException($"{file.Path} could not be patched ({ex.Message}) and its full download is not available.");
                    }
                }

                // The blob takes the patch's place in the total.
                done = doneBefore;
                total += step.Fallback.Size - step.Asset.Size;
                await UnpackAssetAsync(step.Fallback, [file]).ConfigureAwait(false);
            }

            // Then every file of the build, from wherever it now is.
            Copying?.Invoke();
            foreach (BuildFile file in files.Files)
            {
                cancel.ThrowIfCancellationRequested();
                string dest = Target(staging, file.Path);
                if (File.Exists(dest))
                {
                    continue;
                }

                string from = local.TryGetValue(file.Sha256, out string? source)
                    ? source
                    : throw new InvalidOperationException($"No source for {file.Path}.");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(from, dest);
            }

            cancel.ThrowIfCancellationRequested();
            string target = _store.CommitStaging(staging, version);
            TryDeleteDir(blobs);
            return target;
        }
        finally
        {
            _store.DiscardStaging(staging);
        }
    }

    /// <summary>
    /// The asset <paramref name="name"/> of release <paramref name="tag"/>, or null when that release is listed without it.
    /// A release older than the first page of the list is not looked up: the file list has the asset's tag, name and size,
    /// and those make its public download link. A lookup costs one of the 60 requests an hour GitHub allows, and one that
    /// fails looks like a missing file. Only a private repository, which has no public links, needs it.
    /// </summary>
    private async Task<ReleaseAsset?> FindAssetAsync(Dictionary<string, ReleaseInfo?> releases, string tag, string name, long size, CancellationToken cancel)
    {
        if (!releases.TryGetValue(tag, out ReleaseInfo? release))
        {
            if (size > 0 && _github.PublicAsset(tag, name, size) is { } asset)
            {
                return asset;
            }

            release = await _github.GetReleaseByTagAsync(tag, cancel).ConfigureAwait(false);
            releases[tag] = release;
        }

        return release?.Assets.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// SHA-256 to path of every file in the installed versions whose size one of the build's files has, or one of the
    /// old files its patches apply to.
    /// </summary>
    private async Task<Dictionary<string, string>> IndexInstalledAsync(BuildFiles files, CancellationToken cancel)
    {
        List<BuildPatch> patches = files.Files.SelectMany(f => f.Patches ?? []).ToList();
        var sizes = new HashSet<long>(files.Files.Select(f => f.Size).Concat(patches.Select(p => p.FromSize)));
        var wanted = new HashSet<string>(files.Files.Select(f => f.Sha256).Concat(patches.Select(p => p.From)), StringComparer.OrdinalIgnoreCase);
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var versions = new List<SemVersion>();
        if (_store.Current() is { } current)
        {
            versions.Add(current);
        }

        if (_store.Previous() is { } previous && !versions.Contains(previous))
        {
            versions.Add(previous);
        }

        foreach (SemVersion v in versions)
        {
            string dir = _store.DirOf(v);
            foreach (string path in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                cancel.ThrowIfCancellationRequested();
                long length;
                try
                {
                    length = new FileInfo(path).Length;
                    if (!sizes.Contains(length))
                    {
                        continue;
                    }

                    string hash = await Checksums.HashFileAsync(path, cancel).ConfigureAwait(false);
                    if (wanted.Contains(hash))
                    {
                        found.TryAdd(hash, path);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A file we cannot read is downloaded instead.
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Unpacks <paramref name="file"/> from its downloaded blob into the staging folder and returns where, or null when the
    /// blob cannot be read as an archive or holds something else.
    /// </summary>
    private static async Task<string?> TryUnpackAsync(string blob, BuildFile file, string staging, CancellationToken cancel)
    {
        string dest = Target(staging, file.Path);
        try
        {
            bool ok = file.Blob!.Member is { } member
                ? await UnpackMemberAsync(blob, member, dest, file.Sha256, cancel).ConfigureAwait(false)
                : await UnpackAsync(blob, dest, file.Sha256, cancel).ConfigureAwait(false);
            return ok ? dest : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Makes <paramref name="dest"/> from <paramref name="old"/> and the patch, off the calling thread (a big file takes
    /// a while). Throws <see cref="InvalidDataException"/> when the patch is not for this file or does not apply.
    /// </summary>
    private static Task ApplyPatchAsync(string old, string patch, string dest, BuildFile file, CancellationToken cancel) => Task.Run(() =>
    {
        BinaryPatch.Header header = BinaryPatch.ReadHeader(patch);
        if (header.NewSize != file.Size || !string.Equals(header.NewSha256, file.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("the patch makes a different file");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        BinaryPatch.Apply(old, patch, dest, cancel);
    }, cancel);

    /// <summary>
    /// Stops before anything is written when the disk cannot hold the new version folder and the downloads (both live
    /// in the launcher's folder). What an earlier try already downloaded needs no room again. Skipped when the free space
    /// cannot be read.
    /// </summary>
    private void EnsureFreeSpace(string staging, string blobs, BuildFiles files, Plan plan) =>
        DiskSpace.Ensure(staging,
            files.Files.Sum(f => f.Size) + plan.Assets().Sum(a => a.Size - ResumableDownloader.BytesOnDisk(BlobPath(blobs, a), a.Size)),
            FreeSpaceProbe);

    /// <summary>What an earlier try has of the plan's downloads already.</summary>
    internal long BytesKept(Plan plan) => plan.Assets().Sum(a => ResumableDownloader.BytesOnDisk(BlobPath(BlobFolder(_layout), a), a.Size));

    private static string BlobPath(string blobs, ReleaseAsset asset) => Path.Combine(blobs, Path.GetFileName(asset.Name));

    /// <summary>Gunzips <paramref name="gz"/> to <paramref name="dest"/>; false (and no file) when the result has another SHA-256.</summary>
    private static async Task<bool> UnpackAsync(string gz, string dest, string sha256, CancellationToken cancel)
    {
        await using FileStream input = new(gz, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var unzip = new GZipStream(input, CompressionMode.Decompress);
        return await WriteCheckedAsync(unzip, dest, sha256, cancel).ConfigureAwait(false);
    }

    /// <summary>Extracts entry <paramref name="member"/> of the zip pack to <paramref name="dest"/>; false when it is missing or has another SHA-256.</summary>
    private static async Task<bool> UnpackMemberAsync(string pack, string member, string dest, string sha256, CancellationToken cancel)
    {
        using ZipArchive zip = ZipFile.OpenRead(pack);
        if (zip.GetEntry(member) is not { } entry)
        {
            return false;
        }

        await using Stream input = entry.Open();
        return await WriteCheckedAsync(input, dest, sha256, cancel).ConfigureAwait(false);
    }

    /// <summary>Copies <paramref name="input"/> to <paramref name="dest"/> while hashing; keeps the file only when the SHA-256 matches.</summary>
    private static async Task<bool> WriteCheckedAsync(Stream input, string dest, string sha256, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        string temp = dest + ".tmp";
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            await using (FileStream output = new(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
            {
                byte[] buffer = new byte[1 << 16];
                int n;
                while ((n = await input.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buffer, 0, n);
                    await output.WriteAsync(buffer.AsMemory(0, n), cancel).ConfigureAwait(false);
                }
            }

            if (!string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(temp);
                return false;
            }
        }

        AtomicFile.MovePatiently(temp, dest, overwrite: true);
        return true;
    }

    private static string Target(string staging, string relative)
    {
        string full = Path.GetFullPath(Path.Combine(staging, relative.Replace('/', Path.DirectorySeparatorChar)));
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(staging)) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            ? full
            : throw new UpdateRejectedException($"The build's file list names a path outside the build ({relative}).");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover download only costs disk space.
        }
    }

    private static void TryDeleteDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftover downloads only cost disk space.
        }
    }

    /// <summary>An IProgress that reports on the calling thread (the outer Progress posts to the UI once).</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
