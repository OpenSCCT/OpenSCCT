using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Launch;

namespace OpenScct.Launcher.Tests;

/// <summary>A temp folder deleted after the test.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "openscct-launcher-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Windows may hold the program of a process a test has just stopped a little longer.
        }
    }
}

/// <summary>Answers requests from a function and records them.</summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(respond(request));
    }
}

/// <summary>Like <see cref="FakeHandler"/>, for answers that take time or never come.</summary>
internal sealed class AsyncHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return respond(request, cancellationToken);
    }
}

/// <summary>A response body that serves its first bytes and then loses the connection, or goes silent.</summary>
internal sealed class CutStream(byte[] data, int serve, bool silent) : MemoryStream(data, 0, serve, writable: false)
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read = Read(buffer.Span);
        if (read == 0)
        {
            if (silent) await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new IOException("The connection was reset.");
        }

        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[4096];
        int read;
        while ((read = await ReadAsync(buffer, cancellationToken)) > 0) destination.Write(buffer, 0, read);
    }
}

/// <summary>A clock that only moves when told to.</summary>
internal sealed class FakeClock : TimeProvider
{
    private long _ticks = 1;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _ticks;

    public void Advance(TimeSpan time) => _ticks += time.Ticks;
}

internal sealed class FakeGames : IGameProcessProbe
{
    public List<RunningGame> Games { get; } = [];

    public IReadOnlyList<RunningGame> Running() => Games.ToList();
}

internal static class Builds
{
    /// <summary>A zip that looks like an exported game build.</summary>
    public static byte[] GameZip(string version, bool wrapInFolder = false)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            string prefix = wrapInFolder ? $"OpenSCCT-{version}/" : string.Empty;
            Write(zip, prefix + "OpenSCCT.exe", "exe " + version);
            Write(zip, prefix + "OpenSCCT.console.exe", "console");
            Write(zip, prefix + "data_OpenScctGame_windows_x86_64/OpenScct.Game.dll", "dll " + version);
        }

        return memory.ToArray();
    }

    public static string Sha256(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    public static HttpResponseMessage Bytes(byte[] data, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new ByteArrayContent(data) };

    public static HttpResponseMessage Text(string text, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(text) };

    /// <summary>A whole file, or the rest of it for a request with a Range, as GitHub's storage host answers.</summary>
    public static HttpResponseMessage Ranged(byte[] data, HttpRequestMessage request) => Cut(data, request, int.MaxValue, silent: false);

    /// <summary>The same with at most <paramref name="serve"/> bytes of the body, then a lost or silent connection.</summary>
    public static HttpResponseMessage Cut(byte[] data, HttpRequestMessage request, int serve, bool silent)
    {
        int from = (int)(request.Headers.Range?.Ranges.Single().From ?? 0);
        byte[] rest = data[from..];
        var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
        {
            Content = serve >= rest.Length ? new ByteArrayContent(rest) : new StreamContent(new CutStream(rest, serve, silent)),
        };
        response.Content.Headers.ContentLength = rest.Length;
        if (from > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, data.Length - 1, data.Length);
        return response;
    }

    private static void Write(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(text);
    }
}
