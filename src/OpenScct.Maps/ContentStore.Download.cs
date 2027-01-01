using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace OpenScct.Maps;

public sealed partial class ContentStore
{
    /// <summary>Attempts in a row that bring nothing, and attempts in all, before a download fails.</summary>
    private const int DownloadAttempts = 4, MostDownloadAttempts = 25;

    /// <summary>The disk is full, here or in what caused the failure. Waiting does not help, so nothing is tried again.</summary>
    public static bool IsDiskFull(Exception? e) => IsDiskFull(e, OperatingSystem.IsWindows());

    internal static bool IsDiskFull(Exception? e, bool windows)
    {
        for (; e is not null; e = e.InnerException)
        {
            // Windows: ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL. Linux: ENOSPC and EDQUOT, which .NET passes on as they are.
            if (e is IOException && (windows ? (e.HResult & 0xFFFF) is 0x70 or 0x27 : e.HResult is 28 or 122)) return true;
        }

        return false;
    }

    /// <summary>
    /// The download broke off because no server was reached or it stopped sending, so the next one would end the same way.
    /// A server that answered with an error is not counted.
    /// </summary>
    public static bool IsConnectionLost(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
        {
            if (e is HttpRequestException http) return http.StatusCode is null;
            if (e is DownloadStoppedException { ServerAnswered: false }) return true;
        }

        return false;
    }

    /// <summary>Bytes already here of an archive whose download was stopped.</summary>
    public long PartialBytes(ContentDownload download)
    {
        ArgumentNullException.ThrowIfNull(download);
        var partial = new FileInfo(Path.Combine(Root, "downloads", download.Sha256 + ".partial"));
        return partial.Exists ? Math.Min(partial.Length, download.Size) : 0;
    }

    /// <summary>The player stopped the install, or the disk filled up while unpacking: the archive itself is good.</summary>
    private static bool KeepsArchive(Exception e) => e is OperationCanceledException || IsDiskFull(e);

    /// <summary>Puts a complete archive back among the partial downloads, where the next try finds and checks it.</summary>
    private void KeepArchive(string archive, ContentDownload download)
    {
        try
        {
            File.Move(archive, Path.Combine(Root, "downloads", download.Sha256 + ".partial"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Another program is downloading the same archive.
        }
    }

    /// <summary>A connection that sends nothing for this long is given up and asked again for the rest.</summary>
    internal TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The wait before the first new attempt; each later one waits as much longer.</summary>
    internal TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Downloads an archive to downloads/ and checks its size and SHA-256. A download that breaks off goes on where it
    /// stopped, also after the player stopped it or closed the program: what came is kept under the archive's hash.
    /// </summary>
    private async Task<string> DownloadAsync(ContentDownload download, IProgress<PackProgress>? progress, CancellationToken cancel)
    {
        string dir = Path.Combine(Root, "downloads");
        Directory.CreateDirectory(dir);
        string id = Guid.NewGuid().ToString("N")[..8];
        string partial = Path.Combine(dir, download.Sha256 + ".partial");
        FileStream output;
        try
        {
            output = OpenPartial(partial);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Another program is downloading the same archive.
            partial = Path.Combine(dir, download.Sha256 + "-" + id + ".partial");
            output = OpenPartial(partial);
        }

        bool damaged = false;
        try
        {
            await using (output)
            {
                if (output.Length > download.Size) output.SetLength(0);
                int attempt = 0;
                for (int tries = 1; output.Length < download.Size; tries++)
                {
                    attempt++;
                    long before = output.Length;
                    try
                    {
                        await ReceiveAsync(download, output, progress, cancel).ConfigureAwait(false);
                    }
                    catch (Exception e) when (!cancel.IsCancellationRequested && IsPassing(e))
                    {
                        // What came is kept. An attempt that got somewhere starts the count again.
                        if (output.Length > before) attempt = 1;
                        if (attempt >= DownloadAttempts || tries >= MostDownloadAttempts)
                            throw new DownloadStoppedException("The download stopped and could not go on. What came so far is kept for the next try. " +
                                (e is OperationCanceledException ? "The server stopped sending." : e.Message), e);
                        await Task.Delay(RetryDelay * attempt, cancel).ConfigureAwait(false);
                    }
                }

                output.Position = 0;
                string hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(output, cancel).ConfigureAwait(false));
                damaged = !string.Equals(hash, download.Sha256, StringComparison.OrdinalIgnoreCase);
                if (damaged) throw new InvalidDataException("The download does not match the map list (damaged download).");
            }

            string target = Path.Combine(dir, download.Sha256 + "-" + id + ".zip");
            Patiently(() =>
            {
                File.Move(partial, target);
                return true;
            }, "The downloaded file is in use by another program. Try again in a moment.", DownloadWaits);
            return target;
        }
        catch (InvalidDataException)
        {
            damaged = true;
            throw;
        }
        finally
        {
            if (damaged) TryDelete(partial);
        }
    }

    private static FileStream OpenPartial(string path) =>
        new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 256 * 1024, useAsync: true);

    /// <summary>One request for what <paramref name="output"/> still lacks.</summary>
    private async Task ReceiveAsync(ContentDownload download, FileStream output, IProgress<PackProgress>? progress, CancellationToken cancel)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        using var request = new HttpRequestMessage(HttpMethod.Get, download.Url);
        request.Headers.UserAgent.ParseAdd("OpenSCCT");
        long length = output.Length;
        if (length > 0) request.Headers.Range = new RangeHeaderValue(length, null);
        using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            output.SetLength(0);
            throw new IOException("The server could not go on with the download.");
        }

        response.EnsureSuccessStatusCode();
        bool rest = length > 0 && response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From == length;
        long? offered = rest ? response.Content.Headers.ContentRange?.Length : response.Content.Headers.ContentLength;
        // Not this archive: what is on the disk stays, and none of this is written.
        if (offered is { } other && other != download.Size) throw new IOException("The server sent another file. A network sign-in page may have answered.");
        // The whole archive, or something else that does not say how long it is. That goes into a file of its own until it is known.
        bool aside = !rest && length > 0 && offered is null;
        if (!rest && !aside) output.SetLength(0);
        if (!rest) length = 0;
        await using FileStream? side = aside ? new FileStream(output.Name + ".whole", FileMode.Create, FileAccess.ReadWrite, FileShare.None, 256 * 1024, FileOptions.Asynchronous | FileOptions.DeleteOnClose) : null;
        FileStream target = side ?? output;
        target.Position = length;
        await using Stream input = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        byte[] buffer = new byte[256 * 1024];
        var clock = Stopwatch.StartNew();
        long reported = -1000;
        try
        {
            while (true)
            {
                stall.CancelAfter(StallTimeout);
                int read = await input.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                if (read == 0) break;
                length += read;
                if (length > download.Size) throw side is null ? new InvalidDataException("The download is larger than the map list says.") : new IOException("The server sent another file.");
                await target.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                // A report repaints the window: ten a second are enough, where a fast line gave hundreds.
                if (progress is not null && (clock.ElapsedMilliseconds - reported >= 100 || length == download.Size))
                {
                    reported = clock.ElapsedMilliseconds;
                    progress.Report(new PackProgress(length, download.Size, false));
                }
            }
        }
        finally
        {
            await target.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }

        if (length != download.Size)
        {
            // It ended properly at another size and never said which, so these bytes are not the archive's.
            if (!rest && offered is null && side is null) output.SetLength(0);
            throw new IOException("The download did not complete.");
        }

        if (side is null) return;
        output.SetLength(0);
        side.Position = 0;
        await side.CopyToAsync(output, cancel).ConfigureAwait(false);
        await output.FlushAsync(cancel).ConfigureAwait(false);
    }

    /// <summary>A failure that may be gone at the next try: not a missing file or a full disk.</summary>
    private static bool IsPassing(Exception e) => e switch
    {
        HttpRequestException { StatusCode: { } code } => (int)code >= 500 || code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests,
        HttpRequestException or OperationCanceledException => true,
        IOException => !IsDiskFull(e),
        _ => false,
    };

    /// <summary>Every attempt at a download ended early.</summary>
    private sealed class DownloadStoppedException(string message, Exception inner) : IOException(message, inner)
    {
        public bool ServerAnswered => InnerException is HttpRequestException { StatusCode: not null };
    }
}
