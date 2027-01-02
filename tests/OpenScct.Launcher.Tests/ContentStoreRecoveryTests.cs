using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Maps;
using Xunit;

namespace OpenScct.Launcher.Tests;

/// <summary>Map updates, deletes and downloads that something gets in the way of.</summary>
public sealed class ContentStoreRecoveryTests
{
    [Fact]
    public async Task AMapInUseKeepsItsFilesAndItsEntryAndCanBeRemovedLater()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Open files stop a move on Windows only.");
        using var dir = new TempDir();
        (ContentMap map, byte[] archive) = Pack();
        using var http = new HttpClient(new FakeHandler(_ => Bytes(archive)));
        var store = new ContentStore(dir.Path, http);
        CancellationToken cancel = TestContext.Current.CancellationToken;
        await store.InstallMapAsync(map, ContentKind.Full, null, cancel);
        string file = Path.Combine(store.SvMapRoot, map.Code, "render", "a.bin");

        using (File.OpenRead(file))
        {
            Assert.Contains("in use", Assert.Throws<IOException>(() => store.RemoveMap(map.Code)).Message);
            Assert.True(store.Has(map));
            Assert.True(File.Exists(file));
        }

        store.RemoveMap(map.Code);
        Assert.Empty(store.Installed());
        Assert.False(Directory.Exists(Path.Combine(store.SvMapRoot, map.Code)));
        await store.InstallMapAsync(map, ContentKind.Full, null, cancel);
        Assert.True(store.Has(map));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAnInterruptedDeleteLeftIsReplacedByANewDownload(bool manifestLeft)
    {
        using var dir = new TempDir();
        (ContentMap map, byte[] archive) = Pack();
        using var http = new HttpClient(new FakeHandler(_ => Bytes(archive)));
        var store = new ContentStore(dir.Path, http);
        string folder = Path.Combine(store.SvMapRoot, map.Code);
        Directory.CreateDirectory(Path.Combine(folder, "render"));
        File.WriteAllText(Path.Combine(folder, "render", "old.bin"), "left behind");
        if (manifestLeft) File.WriteAllText(Path.Combine(folder, "manifest.json"), """{"files":{"render/gone.bin":{"size":1}}}""");

        await store.InstallMapAsync(map, ContentKind.Full, null, TestContext.Current.CancellationToken);

        Assert.True(store.Has(map));
        Assert.False(File.Exists(Path.Combine(folder, "render", "old.bin")));
        Assert.Single(Directory.GetFiles(Path.Combine(dir.Path, "replaced"), "old.bin", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ABrokenDownloadGoesOnWhereItStopped()
    {
        using var dir = new TempDir();
        (ContentMap map, byte[] archive) = Pack();
        int half = archive.Length / 2;
        var handler = new FakeHandler(request => request.Headers.Range is { } range
            ? Bytes(archive, (int)range.Ranges.Single().From!.Value)
            : Cut(archive, half));
        using var http = new HttpClient(handler);
        var store = new ContentStore(dir.Path, http) { RetryDelay = TimeSpan.Zero };

        await store.InstallMapAsync(map, ContentKind.Full, null, TestContext.Current.CancellationToken);

        Assert.True(store.Has(map));
        Assert.Equal([null, (long?)half], handler.Requests.Select(r => r.Headers.Range?.Ranges.Single().From));
        Assert.Empty(Directory.GetFiles(dir.Combine("downloads")));
    }

    [Fact]
    public async Task ADownloadThatFailsForGoodIsKeptForTheNextTryButADamagedOneIsNot()
    {
        using var dir = new TempDir();
        (ContentMap map, byte[] archive) = Pack();
        int half = archive.Length / 2;
        bool online = false;
        var handler = new FakeHandler(request => online ? Bytes(archive, (int)(request.Headers.Range?.Ranges.Single().From ?? 0))
            : request.Headers.Range is null ? Cut(archive, half) : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var http = new HttpClient(handler);
        var store = new ContentStore(dir.Path, http) { RetryDelay = TimeSpan.Zero };
        CancellationToken cancel = TestContext.Current.CancellationToken;

        await Assert.ThrowsAnyAsync<IOException>(() => store.InstallMapAsync(map, ContentKind.Full, null, cancel));
        Assert.Equal(half, new FileInfo(Assert.Single(Directory.GetFiles(dir.Combine("downloads")))).Length);

        online = true;
        await store.InstallMapAsync(map, ContentKind.Full, null, cancel);
        Assert.Equal(half, handler.Requests[^1].Headers.Range!.Ranges.Single().From);

        byte[] damaged = [.. archive];
        damaged[^1] ^= 1;
        store.RemoveMap(map.Code);
        using var bad = new HttpClient(new FakeHandler(_ => Bytes(damaged)));
        await Assert.ThrowsAsync<InvalidDataException>(() => new ContentStore(dir.Path, bad).InstallMapAsync(map, ContentKind.Full, null, cancel));
        Assert.Empty(Directory.GetFiles(dir.Combine("downloads")));
    }

    [Fact]
    public async Task StoppingWhileUnpackingKeepsTheFinishedArchive()
    {
        using var dir = new TempDir();
        (ContentMap map, byte[] archive) = Pack();
        var handler = new FakeHandler(_ => Bytes(archive));
        using var http = new HttpClient(handler);
        var store = new ContentStore(dir.Path, http);
        using var stop = new CancellationTokenSource();
        var progress = new StopAtUnpacking(stop);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.InstallMapAsync(map, ContentKind.Full, progress, stop.Token));
        Assert.Equal(archive.Length, store.PartialBytes(map.Full!));

        await store.InstallMapAsync(map, ContentKind.Full, null, TestContext.Current.CancellationToken);
        Assert.Single(handler.Requests);
        Assert.Empty(Directory.GetFiles(dir.Combine("downloads")));
    }

    private sealed class StopAtUnpacking(CancellationTokenSource stop) : IProgress<PackProgress>
    {
        public void Report(PackProgress value) { if (value.Extracting) stop.Cancel(); }
    }

    [Fact]
    public void AFullDiskIsKnownOnBothSystems()
    {
        static IOException Code(int result) => new("full", result);
        Assert.True(ContentStore.IsDiskFull(Code(unchecked((int)0x80070070)), windows: true));
        Assert.True(ContentStore.IsDiskFull(new IOException("outer", Code(unchecked((int)0x80070027))), windows: true));
        Assert.True(ContentStore.IsDiskFull(Code(28), windows: false));
        Assert.True(ContentStore.IsDiskFull(Code(122), windows: false));
        Assert.False(ContentStore.IsDiskFull(Code(28), windows: true));
        Assert.False(ContentStore.IsDiskFull(new IOException("The connection was reset."), windows: false));
    }

    [Fact]
    public async Task TheListIsFetchedWholeWhenItsCachedCopyIsDamaged()
    {
        using var dir = new TempDir();
        string list = JsonSerializer.Serialize(new { format = ContentIndex.Format, formatVersion = 1, maps = Array.Empty<object>() });
        bool online = true;
        var handler = new FakeHandler(request =>
        {
            if (!online) throw new HttpRequestException("offline");
            if (request.Headers.IfNoneMatch.Count > 0) return new HttpResponseMessage(HttpStatusCode.NotModified);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(list) };
            response.Headers.ETag = new EntityTagHeaderValue("\"one\"");
            return response;
        });
        using var http = new HttpClient(handler);
        var store = new ContentStore(dir.Path, http);
        CancellationToken cancel = TestContext.Current.CancellationToken;
        await store.FetchIndexAsync(cancel);
        await store.FetchIndexAsync(cancel);
        Assert.Equal([0, 1], handler.Requests.Select(r => r.Headers.IfNoneMatch.Count));
        Assert.Empty(Directory.GetFiles(dir.Combine("cache"), "*.tmp"));

        string cached = dir.Combine("cache", "index.json");
        File.WriteAllText(cached, list[..10]);
        Assert.False((await store.FetchIndexAsync(cancel)).FromOfflineCache);
        Assert.Equal([0, 1, 1, 0], handler.Requests.Select(r => r.Headers.IfNoneMatch.Count));
        Assert.Equal(list, File.ReadAllText(cached));

        online = false;
        Assert.True((await store.FetchIndexAsync(cancel)).FromOfflineCache);
        File.WriteAllText(cached, "{");
        Assert.Contains("could not be loaded", (await Assert.ThrowsAsync<IOException>(() => store.FetchIndexAsync(cancel))).Message);
    }

    [Fact]
    public async Task ALockedCacheDoesNotLoseAListThatLoaded()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Open files stop a write on Windows only.");
        using var dir = new TempDir();
        string list = JsonSerializer.Serialize(new { format = ContentIndex.Format, formatVersion = 1, maps = Array.Empty<object>() });
        using var http = new HttpClient(new FakeHandler(_ => Builds.Text(list)));
        var store = new ContentStore(dir.Path, http);
        Directory.CreateDirectory(dir.Combine("cache"));
        using FileStream held = new(dir.Combine("cache", "index.json"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        Assert.False((await store.FetchIndexAsync(TestContext.Current.CancellationToken)).FromOfflineCache);
    }

    /// <summary>A sign-in page answers every request while the connection waits for the player.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASignInPageCostsNothingThatWasDownloaded(bool length)
    {
        using var dir = new TempDir();
        (ContentMap map, byte[] archive) = Pack();
        int half = archive.Length / 2;
        bool portal = false;
        var handler = new FakeHandler(request =>
        {
            if (!portal) return request.Headers.Range is { } range ? Bytes(archive, (int)range.Ranges.Single().From!.Value) : Cut(archive, half);
            var page = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new UnknownLength("<html>Sign in</html>"u8.ToArray())) };
            if (length) page.Content.Headers.ContentLength = 20;
            return page;
        });
        using var http = new HttpClient(new FakeHandlerThat(handler, () => portal = true));
        var store = new ContentStore(dir.Path, http) { RetryDelay = TimeSpan.Zero };
        CancellationToken cancel = TestContext.Current.CancellationToken;

        await Assert.ThrowsAnyAsync<IOException>(() => store.InstallMapAsync(map, ContentKind.Full, null, cancel));
        string kept = Assert.Single(Directory.GetFiles(dir.Combine("downloads")));
        Assert.Equal(archive[..half], File.ReadAllBytes(kept));

        using var back = new HttpClient(new FakeHandler(request => Bytes(archive, (int)(request.Headers.Range?.Ranges.Single().From ?? 0))));
        await new ContentStore(dir.Path, back).InstallMapAsync(map, ContentKind.Full, null, cancel);
        Assert.True(store.Has(map));
    }

    /// <summary>The page comes first, before a byte of the archive.</summary>
    [Fact]
    public async Task AnArchiveIsNeverAddedToASignInPage()
    {
        using var dir = new TempDir();
        (ContentMap map, byte[] archive) = Pack();
        int calls = 0;
        var handler = new FakeHandler(request => calls++ == 0
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new UnknownLength("<html>Sign in</html>"u8.ToArray())) }
            : Bytes(archive, (int)(request.Headers.Range?.Ranges.Single().From ?? 0)));
        using var http = new HttpClient(handler);
        var store = new ContentStore(dir.Path, http) { RetryDelay = TimeSpan.Zero };

        await store.InstallMapAsync(map, ContentKind.Full, null, TestContext.Current.CancellationToken);

        Assert.True(store.Has(map));
        Assert.Equal(2, calls);
    }

    /// <summary>Runs something after the first answer.</summary>
    private sealed class FakeHandlerThat(HttpMessageHandler inner, Action after) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
            after();
            return response;
        }
    }

    private sealed class UnknownLength(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    /// <summary>The whole archive is promised, and the connection drops on the way.</summary>
    private static HttpResponseMessage Cut(byte[] all, int serve)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new CutStream(all, serve, silent: false)) };
        response.Content.Headers.ContentLength = all.Length;
        return response;
    }

    private static HttpResponseMessage Bytes(byte[] all, int from = 0)
    {
        var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(all[from..]) };
        if (from > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, all.Length - 1, all.Length);
        return response;
    }

    private static (ContentMap Map, byte[] Archive) Pack()
    {
        byte[] data = new byte[4000];
        new Random(5).NextBytes(data);
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write("render/a.bin", data);
            Write("manifest.json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                files = new System.Collections.Generic.Dictionary<string, object>
                {
                    ["render/a.bin"] = new { size = data.Length, sha256 = Convert.ToHexStringLower(SHA256.HashData(data)) },
                },
            }));
            void Write(string name, byte[] bytes)
            {
                using Stream stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                stream.Write(bytes);
            }
        }

        byte[] archive = memory.ToArray();
        var full = new ContentDownload("https://example.test/full.zip", archive.Length, Convert.ToHexStringLower(SHA256.HashData(archive)));
        return (new ContentMap { Id = "community/Map", Code = "Map", Version = "1.0.1", Full = full, Sim = full }, archive);
    }
}
