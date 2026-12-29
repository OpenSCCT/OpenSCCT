using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Net;
using OpenScct.Net.Discovery;

namespace OpenScct.Server.Online;

/// <summary>How the upload of a hosted round's demo went.</summary>
public enum DemoUploadResult
{
    /// <summary>The master has the round's demo.</summary>
    Done,

    /// <summary>The master will not take this file; another try would end the same.</summary>
    Refused,

    /// <summary>The master or the bucket could not be reached, or not now. A later try may work.</summary>
    Failed,
}

/// <summary>Sends demo files to the master's bucket (docs/ONLINE.md, "Demos").</summary>
public static class DemoUploads
{
    /// <summary>
    /// What a player's own game sends at, bytes a second: the lobby and the next round share the same home upload.
    /// </summary>
    public const int HostedBytesPerSecond = 256 * 1024;

    /// <summary>PUTs to the signed links (no master headers; long timeout for big files on slow links).</summary>
    private static readonly HttpClient s_bucket = new() { Timeout = TimeSpan.FromMinutes(10) };

    /// <summary>PUTs <paramref name="path"/> to a signed link; <paramref name="bytesPerSecond"/> 0 sends as fast as it goes.</summary>
    internal static async Task PutAsync(DemoUploadResponse link, string path, long size, int bytesPerSecond, CancellationToken cancellationToken)
    {
        using var content = new FileContent(path, size, bytesPerSecond);
        content.Headers.ContentType = new MediaTypeHeaderValue(link.ContentType);
        using HttpResponseMessage put = await s_bucket.PutAsync(new Uri(link.UploadUrl), content, cancellationToken).ConfigureAwait(false);
        if (!put.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"the bucket answered {(int)put.StatusCode}", null, put.StatusCode);
        }
    }

    /// <summary>
    /// Uploads the finished demo of a round this player hosted, as the account <paramref name="client"/> is signed in with.
    /// Everything the master needs is in the file.
    /// </summary>
    public static async Task<(DemoUploadResult Result, string Message)> SendRoundAsync(MasterClient client, string path,
        int bytesPerSecond = HostedBytesPerSecond, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrEmpty(path);
        try
        {
            (DemoHeader header, DemoIndex index) = DemoFile.ReadInfo(path);
            long size;
            string sha;
            await using (FileStream file = File.OpenRead(path))
            {
                size = file.Length;
                sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false));
            }

            DemoUploadResponse link = await client.RequestRoundDemoUploadAsync(new DemoUploadRequest
            {
                RoundId = header.RoundId, Size = size, Sha256 = sha, DurationSeconds = (int)(index.DurationTicks / Math.Max(1, header.TickRate)),
                GameVersion = header.GameVersion, NetVersion = MasterApi.Hex(header.ProtocolHash), ContentHash = MasterApi.Hex(header.ContentHash),
            }, cancellationToken).ConfigureAwait(false);
            await PutAsync(link, path, size, bytesPerSecond, cancellationToken).ConfigureAwait(false);
            await client.RoundDemoDoneAsync(header.RoundId, cancellationToken).ConfigureAwait(false);
            return (DemoUploadResult.Done, string.Create(CultureInfo.InvariantCulture, $"round {header.RoundId}, {size / 1024} KB"));
        }
        catch (MasterException e) when (e.StatusCode == (int)HttpStatusCode.Conflict)
        {
            return (DemoUploadResult.Done, "the round's demo is there already");
        }
        catch (MasterException e) when (e.StatusCode is 400 or 403 or 404 or 413)
        {
            return (DemoUploadResult.Refused, e.Message);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        {
            return (DemoUploadResult.Refused, e.Message);
        }
        catch (Exception e) when (e is MasterException or HttpRequestException or OperationCanceledException or ObjectDisposedException or IOException or UnauthorizedAccessException)
        {
            return (DemoUploadResult.Failed, e.Message);
        }
    }

    /// <summary>A file as a request body, sent no faster than asked.</summary>
    private sealed class FileContent(string path, long size, int bytesPerSecond) : HttpContent
    {
        private const int Piece = 16 * 1024;

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            await using FileStream file = File.OpenRead(path);
            byte[] buffer = new byte[Piece];
            int count;
            while ((count = await file.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                if (bytesPerSecond > 0)
                {
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                    await Task.Delay(TimeSpan.FromSeconds(count / (double)bytesPerSecond), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = size;
            return true;
        }
    }
}
