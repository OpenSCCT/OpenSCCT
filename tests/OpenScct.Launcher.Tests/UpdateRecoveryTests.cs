using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Install;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;
using Xunit;

namespace OpenScct.Launcher.Tests;

/// <summary>
/// Updates through the file list when something goes wrong on the way: damaged or missing files, foreign answers,
/// timeouts, a busy disk, a game that runs.
/// </summary>
public sealed class UpdateRecoveryTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static SemVersion V(string version) => SemVersion.Parse(version);

    /// <summary>Release 2.0.0 with a file list of one exe, whose blob is in the release "store".</summary>
    private sealed class Repo : IDisposable
    {
        private readonly TempDir _dir = new();
        private readonly HttpClient _http;
        private readonly string _list;
        private readonly byte[] _zip = Builds.GameZip("2.0.0");

        public Repo()
        {
            Exe = RandomNumberGenerator.GetBytes(50_000);
            string hash = Builds.Sha256(Exe);
            BlobName = hash + ".gz";
            using (var memory = new MemoryStream())
            {
                using (var gzip = new GZipStream(memory, CompressionLevel.NoCompression, leaveOpen: true)) gzip.Write(Exe);
                Blob = memory.ToArray();
            }

            _list = JsonSerializer.Serialize(new
            {
                format = 1,
                version = "2.0.0",
                files = new[] { new { path = "OpenSCCT.exe", size = Exe.Length, sha256 = hash, blob = new { tag = "store", name = BlobName, size = Blob.Length } } },
            });
            Layout = new LauncherLayout(_dir.Combine("root"), LauncherPlatform.WindowsX64);
            Store = new VersionStore(Layout);
            Handler = new AsyncHandler(async (request, cancel) =>
                (Override is { } first ? await first(request, cancel) : null) ?? Answer(request));
            _http = new HttpClient(Handler);
            GitHub = new GitHubReleaseClient(_http, ReleaseSource.Official, Layout.Cache) { AnswerTimeout = TimeSpan.FromMilliseconds(300) };
            Service = new UpdateService(Layout, Store, GitHub, _http, Games)
            {
                Downloader = new ResumableDownloader(_http, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(1)),
            };
        }

        public byte[] Exe { get; }
        public byte[] Blob { get; }
        public string BlobName { get; }
        public bool StoreListed { get; init; } = true;
        public bool WithZip { get; init; }
        public bool Windows { get; set; } = true;
        public string Version { get; set; } = "2.0.0";
        public bool Prerelease { get; set; }
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? Override { get; set; }
        public AsyncHandler Handler { get; }
        public LauncherLayout Layout { get; }
        public VersionStore Store { get; }
        public GitHubReleaseClient GitHub { get; }
        public FakeGames Games { get; } = new();
        public UpdateService Service { get; }

        public int Count(string part) => Handler.Requests.Count(r => r.RequestUri!.ToString().Contains(part, StringComparison.Ordinal));

        /// <summary>Checks, and installs what the check offers.</summary>
        public async Task<InstallOutcome> UpdateAsync() =>
            await Service.InstallAsync((await Service.CheckAsync(true, null, Cancel)).Latest!, null, Cancel);

        public void HaveVersion(string version)
        {
            string folder = Layout.VersionDir(version);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "OpenSCCT.exe"), version);
        }

        private HttpResponseMessage Answer(HttpRequestMessage request)
        {
            string url = request.RequestUri!.ToString();
            string name = url[(url.LastIndexOf('/') + 1)..];
            return url.Contains("/releases?", StringComparison.Ordinal) ? Builds.Text(Releases())
                : name == BlobName ? Builds.Ranged(Blob, request)
                : name.EndsWith("files.json", StringComparison.Ordinal) ? Builds.Ranged(Encoding.UTF8.GetBytes(_list), request)
                : name.EndsWith("files.json.sha256", StringComparison.Ordinal) ? Builds.Text(Builds.Sha256(Encoding.UTF8.GetBytes(_list)) + "  " + name[..^7])
                : name.EndsWith(".zip", StringComparison.Ordinal) ? Builds.Ranged(_zip, request)
                : name.EndsWith(".zip.sha256", StringComparison.Ordinal) ? Builds.Text(Builds.Sha256(_zip) + "  " + name[..^7])
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private string Releases()
        {
            object Asset(int id, string name, int size) =>
                new { id, name, size, state = "uploaded", updated_at = "2027-01-01T00:00:00Z", url = "https://api.test/" + name, browser_download_url = "https://dl.test/" + name };
            string system = Windows ? "win-x64" : "linux-x64";
            string list = $"OpenSCCT-{Version}-{system}-files.json", zip = $"OpenSCCT-{Version}-{system}.zip";
            var assets = new List<object> { Asset(1, list, _list.Length), Asset(2, list + ".sha256", 90) };
            if (WithZip) assets.AddRange([Asset(4, zip, _zip.Length), Asset(5, zip + ".sha256", 90)]);
            var releases = new List<object> { new { tag_name = "v" + Version, prerelease = Prerelease, assets } };
            if (StoreListed) releases.Add(new { tag_name = "store", prerelease = true, assets = new[] { Asset(3, BlobName, Blob.Length) } });
            return JsonSerializer.Serialize(releases);
        }

        public void Dispose()
        {
            _http.Dispose();
            _dir.Dispose();
        }
    }

    private static byte[] Damaged(byte[] data)
    {
        byte[] bad = (byte[])data.Clone();
        bad[20] ^= 0xff;
        bad[^6] ^= 0x55;
        return bad;
    }

    [Fact]
    public async Task ADamagedFileIsFetchedOnceMore()
    {
        using var repo = new Repo();
        int blobs = 0;
        repo.Override = (r, _) => Task.FromResult(r.RequestUri!.ToString().EndsWith(repo.BlobName, StringComparison.Ordinal) && blobs++ == 0
            ? Builds.Ranged(Damaged(repo.Blob), r) : null);

        Assert.Equal(InstallOutcome.Activated, await repo.UpdateAsync());

        Assert.Equal(2, blobs);
        Assert.Equal(repo.Exe, await File.ReadAllBytesAsync(repo.Store.ExePath(V("2.0.0")), Cancel));
        Assert.False(Directory.Exists(DeltaInstaller.BlobFolder(repo.Layout)));
    }

    [Fact]
    public async Task ADamagedFileFromAnEarlierTryDoesNotBlockTheUpdate()
    {
        using var repo = new Repo();
        string folder = DeltaInstaller.BlobFolder(repo.Layout);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, repo.BlobName), Damaged(repo.Blob), Cancel);

        Assert.Equal(InstallOutcome.Activated, await repo.UpdateAsync());

        Assert.Equal(1, repo.Count(repo.BlobName));
    }

    [Fact]
    public async Task AFileThatStaysDamagedIsRejectedAndNotKept()
    {
        using var repo = new Repo();
        repo.Override = (r, _) => Task.FromResult(r.RequestUri!.ToString().EndsWith(repo.BlobName, StringComparison.Ordinal)
            ? Builds.Ranged(Damaged(repo.Blob), r) : null);

        UpdateRejectedException problem = await Assert.ThrowsAsync<UpdateRejectedException>(repo.UpdateAsync);

        Assert.Contains("OpenSCCT.exe", problem.Message);
        Assert.Equal(2, repo.Count(repo.BlobName));
        Assert.False(File.Exists(Path.Combine(DeltaInstaller.BlobFolder(repo.Layout), repo.BlobName)));
        Assert.Null(repo.Store.Current());
    }

    [Fact]
    public async Task AStoreOffTheFirstPageNeedsNoLookup()
    {
        using var repo = new Repo { StoreListed = false };
        repo.Override = (r, _) => Task.FromResult(r.RequestUri!.ToString().Contains("/tags/", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.Forbidden) : null);

        Assert.Equal(InstallOutcome.Activated, await repo.UpdateAsync());

        Assert.Equal(0, repo.Count("/tags/"));
        Assert.Equal("https://github.com/OpenSCCT/OpenSCCT/releases/download/store/" + repo.BlobName,
            repo.Handler.Requests.Single(r => r.RequestUri!.ToString().EndsWith(repo.BlobName, StringComparison.Ordinal)).RequestUri!.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFileThatIsGoneFallsBackToTheZipWhenThereIsOne(bool zip)
    {
        using var repo = new Repo { StoreListed = false, WithZip = zip };
        repo.Override = (r, _) => Task.FromResult(r.RequestUri!.ToString().EndsWith(repo.BlobName, StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.NotFound) : null);

        if (zip)
        {
            Assert.Equal(InstallOutcome.Activated, await repo.UpdateAsync());
            Assert.Equal("exe 2.0.0", await File.ReadAllTextAsync(repo.Store.ExePath(V("2.0.0")), Cancel));
        }
        else
        {
            Exception problem = await Assert.ThrowsAsync<BlobUnavailableException>(repo.UpdateAsync);
            Assert.NotNull(RunProblem.From(problem));
        }
    }

    [Fact]
    public async Task AnInstallReadsTheReleaseListOnlyOnce()
    {
        using var repo = new Repo();
        await repo.UpdateAsync();
        Assert.Equal(1, repo.Count("/releases?"));
    }

    [Fact]
    public async Task AChecksumThatNeverComesIsATimeoutAndNotAStop()
    {
        using var repo = new Repo();
        repo.Override = async (r, cancel) =>
        {
            if (r.RequestUri!.ToString().EndsWith(".sha256", StringComparison.Ordinal)) await Task.Delay(Timeout.Infinite, cancel);
            return null;
        };

        IOException problem = await Assert.ThrowsAsync<IOException>(repo.UpdateAsync);

        Assert.False(RunProblem.IsStop(problem, Cancel));
        Assert.Contains("stopped answering", RunProblem.From(problem)!.Message);
    }

    [Fact]
    public async Task TheSpaceCheckDoesNotAskAgainForWhatIsDownloaded()
    {
        using var repo = new Repo();
        long needed = repo.Exe.Length + repo.Blob.Length;
        repo.Service.FreeSpaceProbe = _ => needed - 20_000;
        UpdateRejectedException problem = await Assert.ThrowsAsync<UpdateRejectedException>(repo.UpdateAsync);
        Assert.StartsWith("Not enough free disk space for this update", problem.Message);

        string folder = DeltaInstaller.BlobFolder(repo.Layout);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, repo.BlobName + ".partial"), repo.Blob[..20_000], Cancel);
        Assert.Equal(InstallOutcome.Activated, await repo.UpdateAsync());
    }

    [Fact]
    public async Task AnInstallNamesItsSteps()
    {
        using var repo = new Repo();
        UpdateCheck check = await repo.Service.CheckAsync(false, null, Cancel);
        var titles = new List<string>();

        await repo.Service.InstallAsync(check.Latest!, null, Cancel, new Direct<UpdatePhase>(p => titles.Add(p.Title("OpenSCCT"))));

        Assert.Equal(["Checking installed files", "Downloading OpenSCCT", "Installing OpenSCCT"], titles.Distinct());
    }

    private sealed class Direct<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    [Fact]
    public async Task AWaitingUpdateIsNotOfferedAgainAndANewerOneIs()
    {
        using var repo = new Repo();
        repo.HaveVersion("1.0.0");
        new InstallManifest { Current = "1.0.0" }.Save(repo.Layout.Manifest);
        repo.Games.Games.Add(new RunningGame(1, null));

        Assert.Equal(InstallOutcome.WaitingForGameToClose, await repo.UpdateAsync());
        Assert.False((await repo.Service.CheckAsync(false, null, Cancel)).GameUpdateAvailable);
        Assert.False(repo.Service.PrepareToPlay());
        Assert.Equal(V("1.0.0"), repo.Store.Current());

        repo.Version = "2.1.0";
        Assert.True((await repo.Service.CheckAsync(false, null, Cancel)).GameUpdateAvailable);

        // The game has closed since the last tick: Play starts the new version.
        repo.Games.Games.Clear();
        Assert.True(repo.Service.PrepareToPlay());
        Assert.Equal(V("2.0.0"), repo.Store.Current());
    }

    [Fact]
    public void WaitingForTheGameDoesNotRewriteTheManifest()
    {
        using var repo = new Repo();
        repo.HaveVersion("1.0.0");
        repo.HaveVersion("2.0.0");
        new InstallManifest { Current = "1.0.0", Pending = "2.0.0" }.Save(repo.Layout.Manifest);
        repo.Games.Games.Add(new RunningGame(1, null));
        var long_ago = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(repo.Layout.Manifest, long_ago);

        for (int i = 0; i < 3; i++) Assert.Equal(InstallOutcome.WaitingForGameToClose, repo.Service.TryFinishPending());

        Assert.Equal(long_ago, File.GetLastWriteTimeUtc(repo.Layout.Manifest));
    }

    [Theory]
    [InlineData("2.0.0-beta.1", false, false, true)]
    [InlineData("2.0.0-beta.1", false, true, false)]
    [InlineData("2.0.0", true, false, true)]
    [InlineData("2.0.0", false, false, false)]
    public async Task SwitchingPreviewsOffDropsAWaitingPreview(string version, bool marked, bool previews, bool dropped)
    {
        using var repo = new Repo { Version = version, Prerelease = marked };
        await repo.Service.CheckAsync(true, null, Cancel);
        repo.HaveVersion("1.0.0");
        repo.HaveVersion(version);
        new InstallManifest { Current = "1.0.0", Pending = version }.Save(repo.Layout.Manifest);
        repo.Games.Games.Add(new RunningGame(1, repo.Store.ExePath(V("1.0.0"))));

        Assert.Equal(dropped, repo.Service.DiscardWaitingPreview(previews));

        Assert.Equal(dropped, repo.Store.Pending() is null);
        Assert.Equal(!dropped, Directory.Exists(repo.Layout.VersionDir(version)));
        Assert.Equal(V("1.0.0"), repo.Store.Current());
    }

    [Fact]
    public void AStartDeletesOldDownloadsAndKeepsAnUnfinishedUpdate()
    {
        using var repo = new Repo();
        repo.HaveVersion("2.0.0");
        new InstallManifest { Current = "2.0.0" }.Save(repo.Layout.Manifest);
        foreach (string name in new[] { "1.5.0", "2.0.0", "2.1.0", "blobs" }) Directory.CreateDirectory(Path.Combine(repo.Layout.Downloads, name));

        Assert.Null(repo.Service.Start(includePrereleases: false));

        Assert.Equal(["2.0.0", "2.1.0", "blobs"], Directory.GetDirectories(repo.Layout.Downloads).Select(d => Path.GetFileName(d)!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ALockedManifestNeitherStopsTheStartNorHidesTheInstall()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to read a file another program holds.");
        using var repo = new Repo();
        repo.HaveVersion("1.0.0");
        repo.HaveVersion("2.0.0");
        new InstallManifest { Current = "1.0.0", Pending = "2.0.0" }.Save(repo.Layout.Manifest);
        Assert.Equal(V("1.0.0"), repo.Store.Current());
        using (new FileStream(repo.Layout.Manifest, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(V("1.0.0"), repo.Store.Current());
            Assert.NotNull(repo.Service.Start(includePrereleases: false));
            Assert.True(repo.Service.PrepareToPlay());
        }

        Assert.Null(repo.Service.Start(includePrereleases: false));
        Assert.Equal(V("2.0.0"), repo.Store.Current());
    }

    [Fact]
    public async Task AScannerThatHoldsANewFileDoesNotFailTheInstall()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to rename a folder with an open file.");
        using var repo = new Repo();
        string staging = repo.Store.NewStagingDir(V("2.0.0"));
        string exe = Path.Combine(staging, "OpenSCCT.exe");
        await File.WriteAllTextAsync(exe, "x", Cancel);
        var scanner = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Task release = Task.Delay(300, Cancel).ContinueWith(_ => scanner.Dispose(), TaskScheduler.Default);

        repo.Store.CommitStaging(staging, V("2.0.0"));

        await release;
        Assert.True(repo.Store.IsInstalled(V("2.0.0")));
    }

    [Fact]
    public async Task AReleaseWithoutABuildForThisSystemSaysSo()
    {
        using var repo = new Repo { Windows = false };

        UpdateCheck fresh = await repo.Service.CheckAsync(false, null, Cancel);
        Assert.False(fresh.GameUpdateAvailable);
        Assert.Equal(V("2.0.0"), fresh.WithoutBuild);
        Assert.Contains("2.0.0 is out, but it has no download for this system", fresh.NothingToInstall);

        repo.HaveVersion("1.0.0");
        new InstallManifest { Current = "1.0.0" }.Save(repo.Layout.Manifest);
        UpdateCheck installed = await repo.Service.CheckAsync(false, null, Cancel);
        Assert.Equal(CheckResult.NoBuild, installed.Line.Result);
    }

    [Fact]
    public async Task OfflineTheReasonForNothingToInstallIsGitHub()
    {
        using var repo = new Repo { Override = (_, _) => throw new HttpRequestException("no route") };

        UpdateCheck check = await repo.Service.CheckAsync(false, null, Cancel);

        Assert.Equal(CheckResult.Problem, check.Line.Result);
        Assert.Contains("GitHub could not be reached", check.NothingToInstall);
    }

    [Fact]
    public async Task ACheckAfterAnInstallNeedsNoRequest()
    {
        using var repo = new Repo();
        UpdateCheck check = await repo.Service.CheckAsync(false, null, Cancel);
        Assert.Equal(new CheckLine(CheckResult.ReadyToInstall, "Ready to install."), check.Line);

        UpdateCheck after = check.AfterInstall(V("2.0.0"));

        Assert.False(after.GameUpdateAvailable);
        Assert.Equal(new CheckLine(CheckResult.UpToDate, "OpenSCCT is up to date."), after.Line);
        Assert.Equal(CheckResult.UpdateAvailable, (check with { Installed = V("1.0.0") }).Line.Result);
    }
}
