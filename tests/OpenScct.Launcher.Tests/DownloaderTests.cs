using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Update;
using Xunit;

namespace OpenScct.Launcher.Tests;

public sealed class DownloaderTests
{
    private static readonly byte[] Data = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7)).ToArray();
    private static readonly DownloadIdentity Id = new(42, Data.Length, DateTimeOffset.UnixEpoch);

    /// <summary>A server that honours Range requests, like GitHub's storage host.</summary>
    private static HttpResponseMessage RangeServer(HttpRequestMessage request)
    {
        if (request.Headers.Range?.Ranges.FirstOrDefault() is { From: { } from })
        {
            if (from >= Data.Length)
            {
                return new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable);
            }

            var partial = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(Data[(int)from..]) };
            partial.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, Data.Length - 1, Data.Length);
            return partial;
        }

        return Builds.Bytes(Data);
    }

    [Fact]
    public async Task DownloadsWholeFile()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        using var http = new HttpClient(new FakeHandler(RangeServer));

        await new ResumableDownloader(http).DownloadAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://x/a"), target, Id, null, TestContext.Current.CancellationToken);

        Assert.Equal(Data, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(ResumableDownloader.PartialPath(target)));
    }

    [Fact]
    public async Task ResumesAPartialOfTheSameAsset()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        await File.WriteAllBytesAsync(ResumableDownloader.PartialPath(target), Data[..100_000], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(ResumableDownloader.IdentityPath(target), JsonSerializer.Serialize(Id), TestContext.Current.CancellationToken);
        var handler = new FakeHandler(RangeServer);
        using var http = new HttpClient(handler);

        await new ResumableDownloader(http).DownloadAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://x/a"), target, Id, null, TestContext.Current.CancellationToken);

        Assert.Equal(100_000, handler.Requests.Single().Headers.Range!.Ranges.Single().From);
        Assert.Equal(Data, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RestartsWhenThePartialBelongsToAnotherUpload()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        await File.WriteAllBytesAsync(ResumableDownloader.PartialPath(target), new byte[100_000], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(ResumableDownloader.IdentityPath(target), JsonSerializer.Serialize(Id with { AssetId = 7 }), TestContext.Current.CancellationToken);
        var handler = new FakeHandler(RangeServer);
        using var http = new HttpClient(handler);

        await new ResumableDownloader(http).DownloadAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://x/a"), target, Id, null, TestContext.Current.CancellationToken);

        Assert.Null(handler.Requests.Single().Headers.Range);
        Assert.Equal(Data, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task StartsOverWhenTheServerIgnoresTheRange()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        await File.WriteAllBytesAsync(ResumableDownloader.PartialPath(target), Data[..5000], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(ResumableDownloader.IdentityPath(target), JsonSerializer.Serialize(Id), TestContext.Current.CancellationToken);
        using var http = new HttpClient(new FakeHandler(_ => Builds.Bytes(Data)));

        await new ResumableDownloader(http).DownloadAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://x/a"), target, Id, null, TestContext.Current.CancellationToken);

        Assert.Equal(Data, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ResumesAfterTheConnectionDrops()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        int calls = 0;
        var handler = new FakeHandler(request =>
        {
            calls++;
            if (calls == 1)
            {
                // First answer is cut short.
                return Builds.Cut(Data, request, 50_000, silent: false);
            }

            return RangeServer(request);
        });
        using var http = new HttpClient(handler);

        await Fast(http).DownloadAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://x/a"), target, Id, null, TestContext.Current.CancellationToken);

        Assert.Equal(2, calls);
        Assert.Equal(50_000, handler.Requests[1].Headers.Range!.Ranges.Single().From);
        Assert.Equal(Data, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    private static ResumableDownloader Fast(HttpClient http) => new(http, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(1));

    private static HttpRequestMessage Get() => new(HttpMethod.Get, "https://x/a");

    [Fact]
    public async Task AWifiSignInPageIsNeverWrittenAndThePartialIsKept()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        await File.WriteAllBytesAsync(ResumableDownloader.PartialPath(target), Data[..100_000], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(ResumableDownloader.IdentityPath(target), JsonSerializer.Serialize(Id), TestContext.Current.CancellationToken);
        bool portal = true;
        var handler = new FakeHandler(r => portal ? Builds.Text("<html>Sign in to the hotel Wi-Fi</html>") : RangeServer(r));
        using var http = new HttpClient(handler);

        IOException problem = await Assert.ThrowsAsync<IOException>(() => Fast(http).DownloadAsync(Get, target, Id, null, TestContext.Current.CancellationToken));
        Assert.Contains("sign-in page", problem.Message);
        Assert.False(File.Exists(target));
        Assert.Equal(Data[..100_000], await File.ReadAllBytesAsync(ResumableDownloader.PartialPath(target), TestContext.Current.CancellationToken));

        portal = false;
        await Fast(http).DownloadAsync(Get, target, Id, null, TestContext.Current.CancellationToken);
        Assert.Equal(100_000, handler.Requests[^1].Headers.Range!.Ranges.Single().From);
        Assert.Equal(Data, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task APageWithoutALengthIsNotResumedAsIfItWereTheFile()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        int calls = 0;
        using var http = new HttpClient(new FakeHandler(r =>
        {
            if (calls++ > 0) return RangeServer(r);
            HttpResponseMessage page = Builds.Text("<html>Sign in</html>");
            page.Content = new StreamContent(new UnknownLength("<html>Sign in</html>"u8.ToArray()));
            return page;
        }));

        await Fast(http).DownloadAsync(Get, target, Id, null, TestContext.Current.CancellationToken);

        Assert.Equal(2, calls);
        Assert.Equal(Data, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task APageWithoutALengthLeavesThePartialAlone()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        await File.WriteAllBytesAsync(ResumableDownloader.PartialPath(target), Data[..100_000], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(ResumableDownloader.IdentityPath(target), JsonSerializer.Serialize(Id), TestContext.Current.CancellationToken);
        using var portal = new HttpClient(new FakeHandler(_ => new HttpResponseMessage { Content = new StreamContent(new UnknownLength("<html>Sign in</html>"u8.ToArray())) }));
        await Assert.ThrowsAsync<IOException>(() => Fast(portal).DownloadAsync(Get, target, Id, null, TestContext.Current.CancellationToken));
        Assert.Equal(Data[..100_000], await File.ReadAllBytesAsync(ResumableDownloader.PartialPath(target), TestContext.Current.CancellationToken));

        // A server that cannot resume and names no length still delivers.
        using var whole = new HttpClient(new FakeHandler(_ => new HttpResponseMessage { Content = new StreamContent(new UnknownLength(Data)) }));
        await Fast(whole).DownloadAsync(Get, target, Id, null, TestContext.Current.CancellationToken);
        Assert.Equal(Data, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    private sealed class UnknownLength(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    [Fact]
    public async Task AReplacedAssetOfAnotherSizeIsNotDownloadedAtAll()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        long read = 0;
        using var http = new HttpClient(new FakeHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Counting(new byte[400_000], n => read += n)) };
            response.Content.Headers.ContentLength = 400_000;
            return response;
        }));

        IOException problem = await Assert.ThrowsAsync<IOException>(() => Fast(http).DownloadAsync(Get, target, Id, null, TestContext.Current.CancellationToken));

        Assert.Contains("400000", problem.Message);
        Assert.Equal(0, read);
        Assert.False(File.Exists(target));
    }

    private sealed class Counting(byte[] data, Action<int> count) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = Read(buffer.Span);
            count(read);
            return ValueTask.FromResult(read);
        }
    }

    [Fact]
    public async Task ASilentServerIsALostConnectionAndNotAStop()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        using var http = new HttpClient(new FakeHandler(r => Builds.Cut(Data, r, 0, silent: true)));

        IOException problem = await Assert.ThrowsAsync<IOException>(() => Fast(http).DownloadAsync(Get, target, Id, null, TestContext.Current.CancellationToken));

        Assert.Contains("stopped answering", problem.Message);
        Assert.False(RunProblem.IsStop(problem, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ADownloadThatStallsGoesOnWhereItStopped()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        int calls = 0;
        var handler = new FakeHandler(r => Builds.Cut(Data, r, calls++ == 0 ? 120_000 : int.MaxValue, silent: true));
        using var http = new HttpClient(handler);

        await Fast(http).DownloadAsync(Get, target, Id, null, TestContext.Current.CancellationToken);

        Assert.Equal(120_000, handler.Requests[1].Headers.Range!.Ranges.Single().From);
        Assert.Equal(Data, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ThePlayersStopEndsAStalledDownload()
    {
        using var dir = new TempDir();
        using var http = new HttpClient(new FakeHandler(r => Builds.Cut(Data, r, 1000, silent: true)));
        using var stop = new CancellationTokenSource(50);

        Exception ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ResumableDownloader(http).DownloadAsync(Get, dir.Combine("game.zip"), Id, null, stop.Token));

        Assert.True(RunProblem.IsStop(ex, stop.Token));
    }

    [Fact]
    public async Task ManyDropsDoNotFailADownloadThatKeepsMovingOn()
    {
        using var dir = new TempDir();
        string target = dir.Combine("game.zip");
        var handler = new FakeHandler(r => Builds.Cut(Data, r, 20_000, silent: false));
        using var http = new HttpClient(handler);

        await Fast(http).DownloadAsync(Get, target, Id, null, TestContext.Current.CancellationToken);

        Assert.True(handler.Requests.Count > ResumableDownloader.MaxAttempts);
        Assert.Equal(Data, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, 1)]
    [InlineData(HttpStatusCode.Forbidden, 1)]
    [InlineData(HttpStatusCode.BadGateway, ResumableDownloader.MaxAttempts)]
    [InlineData(HttpStatusCode.TooManyRequests, ResumableDownloader.MaxAttempts)]
    public async Task OnlyFailuresThatCanPassAreRepeated(HttpStatusCode status, int requests)
    {
        using var dir = new TempDir();
        var handler = new FakeHandler(_ => new HttpResponseMessage(status));
        using var http = new HttpClient(handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => Fast(http).DownloadAsync(Get, dir.Combine("game.zip"), Id, null, TestContext.Current.CancellationToken));

        Assert.Equal(requests, handler.Requests.Count);
    }

    [Fact]
    public async Task ASmallTextFileIsRetriedToo()
    {
        int calls = 0;
        using var http = new HttpClient(new AsyncHandler(async (_, cancel) =>
        {
            switch (calls++)
            {
                case 0: return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                case 1: await Task.Delay(Timeout.Infinite, cancel); break;
            }

            return Builds.Text("abc  game.zip");
        }));

        Assert.Equal("abc  game.zip", await Fast(http).GetTextAsync(Get, 1000, TestContext.Current.CancellationToken));
        Assert.Equal(3, calls);
        await Assert.ThrowsAsync<InvalidDataException>(() => Fast(http).GetTextAsync(Get, 5, TestContext.Current.CancellationToken));
    }
}
