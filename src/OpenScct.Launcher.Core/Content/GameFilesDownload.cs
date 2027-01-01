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
        bool first = content.IsFirstDownload(packs);
        // Later on only what is installed comes again: a map that was removed stays removed.
        List<ContentMap> extra = first || again
            ? PackedContent.MapsToFetch(index, packs, firstDownload: first).Where(m => MapListing.IsExtra(m.Code) && fits?.Invoke(m) != false).ToList() : [];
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

    private sealed class Inline(Action<ContentDownloadProgress> report) : IProgress<ContentDownloadProgress>
    {
        public void Report(ContentDownloadProgress value) => report(value);
    }
}
