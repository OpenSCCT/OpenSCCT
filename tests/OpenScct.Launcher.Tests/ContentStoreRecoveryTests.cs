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
            : Bytes(archive[..half]));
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
            : request.Headers.Range is null ? Bytes(archive[..half]) : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var http = new HttpClient(handler);
        var store = new ContentStore(dir.Path, http) { RetryDelay = TimeSpan.Zero };
        CancellationToken cancel = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<IOException>(() => store.InstallMapAsync(map, ContentKind.Full, null, cancel));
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
