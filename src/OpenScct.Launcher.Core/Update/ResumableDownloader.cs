using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Install;

namespace OpenScct.Launcher.Update;

/// <param name="Received">Bytes of the file that are on disk.</param>
/// <param name="Total">Size of the file, or 0 when it is not known.</param>
/// <param name="BytesPerSecond">Speed over the last few seconds, or 0 when it is not known yet.</param>
public sealed record DownloadProgress(long Received, long Total, double BytesPerSecond);

/// <summary>Identifies the file a partial download belongs to, so a partial of another upload is never resumed.</summary>
public sealed record DownloadIdentity(long AssetId, long Size, DateTimeOffset? UpdatedAt);

/// <summary>
/// Downloads to <c>&lt;target&gt;.partial</c> next to a small identity file, resumes with an HTTP Range request
/// when the partial belongs to the same asset, starts over when the server ignores the range, and only moves the
/// file to its final name once it has its full size. An answer whose size is not the asset's (a Wi-Fi sign-in page, a
/// proxy's error page, another upload) is never written to disk. A connection that goes silent counts as lost.
/// Checking the hash is the caller's job.
/// </summary>
public sealed class ResumableDownloader
{
    /// <summary>Requests in a row that bring nothing new before a download fails.</summary>
    public const int MaxAttempts = 4;

    /// <summary>How long a server may send nothing before the connection counts as lost.</summary>
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly TimeSpan _idleTimeout;
    private readonly TimeSpan _retryDelay;
    private readonly TransferRate _rate = new();

    public ResumableDownloader(HttpClient http)
        : this(http, DefaultIdleTimeout, TimeSpan.FromSeconds(2))
    {
    }

    /// <param name="http">Sends the requests.</param>
    /// <param name="idleTimeout">How long the server may be silent.</param>
    /// <param name="retryDelay">The wait before the second try; each later try in a row waits that much longer.</param>
    internal ResumableDownloader(HttpClient http, TimeSpan idleTimeout, TimeSpan retryDelay)
    {
        ArgumentNullException.ThrowIfNull(http);
        _http = http;
        _idleTimeout = idleTimeout;
        _retryDelay = retryDelay;
    }

    public static string PartialPath(string target) => target + ".partial";

    public static string IdentityPath(string target) => target + ".partial.json";

    /// <summary>Bytes of <paramref name="target"/> an earlier try left on disk, at most <paramref name="size"/>.</summary>
    public static long BytesOnDisk(string target, long size)
    {
        var whole = new FileInfo(target);
        var partial = new FileInfo(PartialPath(target));
        return Math.Min(size, whole.Exists ? whole.Length : partial.Exists ? partial.Length : 0);
    }

    public async Task DownloadAsync(
        Func<HttpRequestMessage> createRequest,
        string target,
        DownloadIdentity identity,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(createRequest);
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentNullException.ThrowIfNull(identity);

        string partial = PartialPath(target);
        string idFile = IdentityPath(target);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);

        if (File.Exists(target) && (identity.Size <= 0 || new FileInfo(target).Length == identity.Size))
        {
            progress?.Report(new DownloadProgress(identity.Size, identity.Size, _rate.BytesPerSecond));
            return;
        }

        if (!SameIdentity(idFile, identity))
        {
            DeleteIfExists(partial);
        }

        AtomicFile.WriteAllText(idFile, JsonSerializer.Serialize(identity));

        await RetryAsync(
            token => TryOnceAsync(createRequest, partial, identity.Size, progress, token, cancel),
            () => LengthOf(partial),
            cancel).ConfigureAwait(false);

        AtomicFile.MovePatiently(partial, target, overwrite: true);
        DeleteIfExists(idFile);
    }

    /// <summary>A small text asset (a checksum file), with the same retries and the same limit on a silent server.</summary>
    internal Task<string> GetTextAsync(Func<HttpRequestMessage> createRequest, long maxBytes, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(createRequest);
        string text = string.Empty;
        return GetAsync();

        async Task<string> GetAsync()
        {
            await RetryAsync(async idle =>
            {
                using HttpRequestMessage request = createRequest();
                using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await using Stream body = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
                using var memory = new MemoryStream();
                byte[] buffer = new byte[4096];
                int read;
                while ((read = await body.ReadAsync(buffer, idle.Token).ConfigureAwait(false)) > 0)
                {
                    idle.CancelAfter(_idleTimeout);
                    memory.Write(buffer, 0, read);
                    if (memory.Length > maxBytes)
                    {
                        throw new InvalidDataException("The download server sent more than the small file that was asked for.");
                    }
                }

                text = Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
                return true;
            }, () => 0, cancel).ConfigureAwait(false);
            return text;
        }
    }

    /// <summary>
    /// Repeats <paramref name="once"/> until it returns true. Only tries in a row without progress count against
    /// <see cref="MaxAttempts"/>: a connection that drops every few megabytes still finishes.
    /// </summary>
    private async Task RetryAsync(Func<CancellationTokenSource, Task<bool>> once, Func<long> bytesKept, CancellationToken cancel)
    {
        long most = bytesKept();
        for (int attempt = 1; ; attempt++)
        {
            Exception? problem = null;
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                idle.CancelAfter(_idleTimeout);
                try
                {
                    if (await once(idle).ConfigureAwait(false))
                    {
                        return;
                    }
                }
                catch (OperationCanceledException ex) when (!cancel.IsCancellationRequested)
                {
                    // Nobody stopped it: our limit on a silent server, or the client's own timeout.
                    problem = new IOException("The download server stopped answering.", ex);
                }
                catch (Exception ex) when (!cancel.IsCancellationRequested && IsTransient(ex))
                {
                    // Keep the partial and resume from where it stopped.
                    problem = ex;
                }
            }

            cancel.ThrowIfCancellationRequested();
            long kept = bytesKept();
            if (kept > most)
            {
                most = kept;
                attempt = 0;
            }

            if (attempt >= MaxAttempts)
            {
                if (problem is not null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(problem);
                }

                throw new IOException($"Download did not complete after {MaxAttempts} attempts.");
            }

            await Task.Delay(_retryDelay * Math.Max(1, attempt), cancel).ConfigureAwait(false);
        }
    }

    /// <summary>One request. True when the partial now holds the whole file.</summary>
    /// <param name="createRequest">Makes the request.</param>
    /// <param name="partial">The file to append to.</param>
    /// <param name="size">The asset's size, or 0 when it is not known.</param>
    /// <param name="progress">Told about every few kilobytes.</param>
    /// <param name="idle">Cancelled when the server is silent for too long or the player stops.</param>
    /// <param name="cancel">The player's own stop.</param>
    private async Task<bool> TryOnceAsync(Func<HttpRequestMessage> createRequest, string partial, long size, IProgress<DownloadProgress>? progress, CancellationTokenSource idle, CancellationToken cancel)
    {
        long have = LengthOf(partial);
        if (size > 0 && have > size)
        {
            DeleteIfExists(partial);
            have = 0;
        }

        if (size > 0 && have == size)
        {
            return true;
        }

        using HttpRequestMessage request = createRequest();
        if (have > 0)
        {
            request.Headers.Range = new RangeHeaderValue(have, null);
        }

        using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            DeleteIfExists(partial);
            return false;
        }

        response.EnsureSuccessStatusCode();

        bool rest = response.StatusCode == HttpStatusCode.PartialContent;
        ContentRangeHeaderValue? range = response.Content.Headers.ContentRange;
        long? offered = rest ? range?.Length : response.Content.Headers.ContentLength;
        if (size > 0 && offered is { } other && other != size)
        {
            // Not this asset: keep what is on disk and write none of it.
            throw new IOException($"The download server sent a file of {other} bytes where the release lists {size}. "
                + "The file may have been replaced, or a network sign-in page answered. Check for updates and try again.");
        }

        if (rest && range?.From != have)
        {
            // A range we did not ask for: ask for the whole file next.
            DeleteIfExists(partial);
            return false;
        }

        // The whole file, or something else that does not say how long it is. That goes into a file of its own until it is known.
        bool aside = !rest && have > 0 && size > 0 && offered is null;
        string target = aside ? partial + ".whole" : partial;
        if (!rest)
        {
            have = 0;
        }

        long total = size > 0 ? size : have + (response.Content.Headers.ContentLength ?? 0);
        await using (FileStream file = new(target, rest ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
        await using (Stream body = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false))
        {
            byte[] buffer = new byte[1 << 16];
            var clock = Stopwatch.StartNew();
            long lastReport = 0;
            idle.CancelAfter(_idleTimeout);
            int read;
            while ((read = await body.ReadAsync(buffer, idle.Token).ConfigureAwait(false)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                have += read;
                _rate.Add(read);
                if (size > 0 && have > size)
                {
                    break;
                }

                if (progress is not null && clock.ElapsedMilliseconds - lastReport >= 100)
                {
                    lastReport = clock.ElapsedMilliseconds;
                    progress.Report(new DownloadProgress(have, total, _rate.BytesPerSecond));
                }

                idle.CancelAfter(_idleTimeout);
            }

            await file.FlushAsync(cancel).ConfigureAwait(false);
        }

        if (size > 0 && have != size)
        {
            if (!rest && offered is null)
            {
                // It ended properly at another size and never said which: not this asset.
                DeleteIfExists(target);
            }

            throw new IOException($"Download stopped at {have} of {size} bytes.");
        }

        if (aside)
        {
            AtomicFile.MovePatiently(target, partial, overwrite: true);
        }

        progress?.Report(new DownloadProgress(have, total, _rate.BytesPerSecond));
        return true;
    }

    /// <summary>A lost connection, a server error or a full server; not a refusal such as 403 or 404, which a repeat cannot change.</summary>
    private static bool IsTransient(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } status } => (int)status >= 500 || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests,
        _ => ex is IOException or HttpRequestException,
    };

    private static long LengthOf(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? file.Length : 0;
    }

    private static bool SameIdentity(string idFile, DownloadIdentity identity)
    {
        try
        {
            return File.Exists(idFile) && JsonSerializer.Deserialize<DownloadIdentity>(File.ReadAllText(idFile)) == identity;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return false;
        }
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
