using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Maps;

namespace OpenScct.Launcher.Content;

/// <summary>
/// The download behind "Download game files" and "Update game files": the shared packs and base maps, then, the first
/// time, the other stock maps, with one progress over all of it. Those maps go through the <see cref="MapQueue"/>, so
/// the game can start without them and none is forgotten after a failure.
/// </summary>
public sealed class GameFilesDownload(GodotSteamContent content, ContentStore packs, MapQueue queue)
{
    /// <param name="again">Fetch the base files again even where nothing has changed.</param>
    /// <param name="fits">An extra map runs with the installed game. The others are left out, and a copy that is here stays. Null takes them all.</param>
    /// <returns>How the extra maps went, or null when there were none to fetch. Throws when the base files failed.</returns>
    public async Task<MapQueueResult?> RunAsync(ContentIndex index, HttpClient http, IProgress<ContentDownloadProgress>? progress,
        CancellationToken cancel, bool again = false, Func<ContentMap, bool>? fits = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (index.FromOfflineCache) throw new System.IO.IOException("GitHub could not be reached. Check your internet connection and try again.");
        List<ContentMap> extra = Extra(content, packs, index, again, fits);
        long extraBytes = extra.Sum(m => m.DownloadSize());
        ContentDownloadProgress? last = null;
        IProgress<ContentDownloadProgress>? whole = progress is null ? null : new Inline(p =>
        {
            last = p;
            progress.Report(p.Total == 0 ? p : p with { Count = p.Count + extra.Count, Total = p.Total + extraBytes });
        });
        await content.DownloadAsync(index, http, whole, cancel, again).ConfigureAwait(false);
        if (extra.Count == 0) return null;
        queue.Add(extra);
        (int count, long bytes) = last is { Total: > 0 } ? (last.Count, last.Total) : (0, 0);
        IProgress<ContentDownloadProgress>? rest = progress is null ? null : new Inline(p => progress.Report(
            p with { Number = p.Number + count, Count = p.Count + count, Received = p.Received + bytes, Total = p.Total + bytes }));
        return await queue.RunAsync(index, rest, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// <see cref="GodotSteamContent.Status"/>, with the other stock maps in what a stopped first download still has to
    /// fetch. Resume fetches them too, so the button and the progress after it name the same size.
    /// </summary>
    public static GameFilesStatus Status(GodotSteamContent content, ContentStore packs, ContentIndex? index, Func<ContentMap, bool>? fits = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(packs);
        GameFilesStatus status = content.Status(index);
        if (index is null || status.Unfinished is not { BytesLeft: { } left } unfinished) return status;
        long extra = Extra(content, packs, index, again: false, fits).Where(m => !packs.Has(m))
            .Sum(m => Math.Max(0, m.DownloadSize() - (m.Full is { } archive ? packs.PartialBytes(archive) : 0)));
        return status with { Unfinished = unfinished with { BytesLeft = left + extra } };
    }

    private static List<ContentMap> Extra(GodotSteamContent content, ContentStore packs, ContentIndex index, bool again, Func<ContentMap, bool>? fits)
    {
        bool first = content.IsFirstDownload(packs);
        // Later on only what is installed comes again: a map that was removed stays removed.
        return first || again
            ? PackedContent.MapsToFetch(index, packs, firstDownload: first).Where(m => MapListing.IsExtra(m.Code) && fits?.Invoke(m) != false).ToList() : [];
    }

    private sealed class Inline(Action<ContentDownloadProgress> report) : IProgress<ContentDownloadProgress>
    {
        public void Report(ContentDownloadProgress value) => report(value);
    }
}
