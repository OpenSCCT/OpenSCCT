using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Install;
using OpenScct.Maps;

namespace OpenScct.Launcher.Content;

public enum MapQueueState { Waiting, Installing, Failed }

/// <summary>A map that is to be downloaded. A failed one stays, with its reason, until it is tried again or taken out.</summary>
public sealed record MapQueueItem(string Code, string Title, long Size, MapQueueState State = MapQueueState.Waiting, string? Problem = null);

/// <summary>Why a run ended.</summary>
public enum MapQueueEnd
{
    /// <summary>Every map was tried.</summary>
    Done,

    /// <summary>The player stopped it.</summary>
    Stopped,

    /// <summary>A game, the Editor or the launcher uses the map files.</summary>
    InUse,

    /// <summary>The connection is gone, so the next map would fail the same way.</summary>
    Offline,

    DiskFull,
}

/// <summary>What a run did. <see cref="Left"/> maps are kept and <see cref="MapQueue.RunAsync"/> goes on with them.</summary>
public sealed record MapQueueResult(MapQueueEnd End, IReadOnlyList<string> Installed, IReadOnlyList<MapQueueItem> Failed, int Left, string? Problem)
{
    public bool Success => End == MapQueueEnd.Done && Failed.Count == 0;

    /// <summary>The run in a few sentences: what is ready, what failed and why, what is left.</summary>
    public string Summary
    {
        get
        {
            var text = new List<string>();
            if (Installed.Count == 1) text.Add($"{Installed[0]} is downloaded and ready to play.");
            else if (Installed.Count > 1) text.Add($"{Installed.Count} maps are downloaded and ready to play.");
            if (Failed.Count > 0)
            {
                text.Add(string.Join(", ", Failed.Select(f => f.Title)) + " could not be downloaded.");
                text.AddRange(Failed.Select(f => f.Problem).OfType<string>().Distinct());
            }

            if (End == MapQueueEnd.Stopped) text.Add("Stopped.");
            else if (End == MapQueueEnd.Offline) text.Add("The connection was lost.");
            if (End is MapQueueEnd.InUse or MapQueueEnd.DiskFull && Problem is not null) text.Add(Problem);
            if (End != MapQueueEnd.Done && Left > 0)
                text.Add(Left == 1 ? "1 map is still waiting. Resume on the Maps page continues." : $"{Left} maps are still waiting. Resume on the Maps page continues.");
            return string.Join(' ', text);
        }
    }
}

/// <summary>
/// The maps to download, one after another. Maps can be added and taken out while it runs. What is not installed stays
/// in the queue, also over a restart of the launcher: after a stop, a lost connection, a full disk or a game started in
/// between. Thread-safe. <see cref="Changed"/> comes from any thread.
/// </summary>
public sealed class MapQueue
{
    private readonly ContentStore _store;
    private readonly string _file;
    private readonly Func<string?>? _blocked;
    private readonly Lock _gate = new();
    private readonly List<MapQueueItem> _items;
    private CancellationTokenSource? _current;
    private DownloadTally? _tally;
    private bool _running;

    /// <param name="store">Where the maps go.</param>
    /// <param name="stateFile">Keeps the queue over a restart.</param>
    /// <param name="blocked">Why map files cannot be changed now, as a sentence, or null. Asked before each map, off the window's thread.</param>
    public MapQueue(ContentStore store, string stateFile, Func<string?>? blocked = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrEmpty(stateFile);
        (_store, _file, _blocked) = (store, stateFile, blocked);
        _items = Load(stateFile);
    }

    public event Action? Changed;

    /// <summary>Test hook: the free bytes of a path's drive.</summary>
    internal Func<string, long?>? FreeSpaceOverride { get; set; }

    /// <summary>Turns the reason of a failed map into words for the player.</summary>
    internal Func<Exception, string> Describe { get; init; } = ex => ex.Message;

    public bool Running { get { lock (_gate) return _running; } }

    /// <summary>The queue now: the map being installed, the waiting and the failed ones.</summary>
    public IReadOnlyList<MapQueueItem> Items { get { lock (_gate) return [.. _items]; } }

    /// <summary>Maps a next run would try.</summary>
    public int Left { get { lock (_gate) return _items.Count; } }

    /// <summary>Adds maps at the end. One that waits already is not added twice; a failed one waits again. Returns how many wait that did not.</summary>
    public int Add(IEnumerable<ContentMap> maps)
    {
        ArgumentNullException.ThrowIfNull(maps);
        int added = 0;
        Change(() =>
        {
            foreach (ContentMap map in maps.Where(m => MapListing.IsExtra(m.Code)))
            {
                int at = Find(map.Code);
                if (at >= 0 && _items[at].State != MapQueueState.Failed) continue;
                if (at >= 0) _items.RemoveAt(at);
                _items.Add(new MapQueueItem(map.Code, MapListing.CleanTitle(map.DisplayTitle), map.DownloadSize()));
                added++;
            }
        });
        return added;
    }

    /// <summary>Takes one map out. When it is the one being downloaded, its download stops and the next one starts.</summary>
    public void Remove(string code)
    {
        CancellationTokenSource? stop = null;
        Change(() =>
        {
            int at = Find(code);
            if (at < 0) return;
            if (_items[at].State == MapQueueState.Installing) stop = _current;
            _items.RemoveAt(at);
        });
        try { stop?.Cancel(); }
        catch (ObjectDisposedException) { /* It has just finished. */ }
    }

    /// <summary>Forgets every map that is not being installed.</summary>
    public void Clear() => Change(() => _items.RemoveAll(i => i.State != MapQueueState.Installing));

    /// <summary>
    /// Installs the waiting maps, and the failed ones once more. Never throws for a map that fails or a run that has to
    /// end early: the result says what happened. Returns at once with nothing done when a run is on.
    /// </summary>
    public Task<MapQueueResult> RunAsync(ContentIndex index, IProgress<ContentDownloadProgress>? progress, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(index);
        lock (_gate)
        {
            if (_running) return Task.FromResult(new MapQueueResult(MapQueueEnd.Done, [], [], 0, null));
            _running = true;
            for (int i = 0; i < _items.Count; i++) _items[i] = _items[i] with { State = MapQueueState.Waiting, Problem = null };
            _tally = new DownloadTally(progress);
        }

        // Reading, hashing and moving files stay off the window's thread.
        return Task.Run(() => RunCoreAsync(index, cancel), CancellationToken.None);
    }

    private async Task<MapQueueResult> RunCoreAsync(ContentIndex index, CancellationToken cancel)
    {
        var installed = new List<string>();
        MapQueueEnd end = MapQueueEnd.Done;
        string? problem = null;
        try
        {
            while (true)
            {
                if (cancel.IsCancellationRequested) { end = MapQueueEnd.Stopped; break; }
                if (!HasWaiting()) break;
                if (_blocked?.Invoke() is { } reason) { (end, problem) = (MapQueueEnd.InUse, reason); break; }
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                if (Next(stop) is not { } item) break;
                IProgress<PackProgress> report = StartTally(item);
                Changed?.Invoke();
                try
                {
                    ContentMap map = index.FindMap(item.Code) ?? throw new InvalidDataException(index.Problem ?? $"{item.Title} is no longer in the map list.");
                    long size = map.Full is { } archive ? map.DownloadSize() - _store.PartialBytes(archive) : map.DownloadSize();
                    if (!_store.Has(map)) ContentSpace.Ensure(_store.Root, size + ContentSpace.Map(map.DownloadSize()), "The map " + item.Title, FreeSpaceOverride);
                    await _store.InstallMapAsync(map, ContentKind.Full, report, stop.Token).ConfigureAwait(false);
                    installed.Add(item.Title);
                    Settle(item, finished: true);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    if (!cancel.IsCancellationRequested) Settle(item, finished: false); // Only this map was taken out.
                    else { Keep(item, null); end = MapQueueEnd.Stopped; break; }
                }
                catch (Exception ex) when (IsContentError(ex))
                {
                    if (ex is ContentSpaceException || ContentStore.IsDiskFull(ex))
                    {
                        Keep(item, null);
                        (end, problem) = (MapQueueEnd.DiskFull, ex is ContentSpaceException ? ex.Message : "The disk is full. Free some space and continue.");
                        break;
                    }

                    if (ContentStore.IsConnectionLost(ex) || ex is OperationCanceledException)
                    {
                        Keep(item, null);
                        (end, problem) = (MapQueueEnd.Offline, Describe(ex));
                        break;
                    }

                    Keep(item, Describe(ex)); // This map only: the others still come.
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                _running = false;
                _tally = null;
                _current = null;
                for (int i = 0; i < _items.Count; i++)
                    if (_items[i].State == MapQueueState.Installing) _items[i] = _items[i] with { State = MapQueueState.Waiting };
            }

            Save();
            Changed?.Invoke();
        }

        IReadOnlyList<MapQueueItem> left = Items;
        return new MapQueueResult(end, installed, left.Where(i => i.State == MapQueueState.Failed).ToList(), left.Count, problem);
    }

    internal static bool IsContentError(Exception ex) => ex is HttpRequestException or IOException or UnauthorizedAccessException
        or InvalidDataException or InvalidOperationException or JsonException or OperationCanceledException or KeyNotFoundException or NotSupportedException
        or System.ComponentModel.Win32Exception;

    private bool HasWaiting() { lock (_gate) return _items.Any(i => i.State == MapQueueState.Waiting); }

    private MapQueueItem? Next(CancellationTokenSource stop)
    {
        lock (_gate)
        {
            int at = _items.FindIndex(i => i.State == MapQueueState.Waiting);
            if (at < 0) return null;
            _current = stop;
            return _items[at] = _items[at] with { State = MapQueueState.Installing };
        }
    }

    private IProgress<PackProgress> StartTally(MapQueueItem item)
    {
        lock (_gate)
        {
            Recount();
            return _tally!.Start(item.Title, item.Size);
        }
    }

    /// <summary>The map is done with, one way or the other, and leaves the queue.</summary>
    private void Settle(MapQueueItem item, bool finished) => Change(() =>
    {
        _current = null;
        int at = Find(item.Code);
        if (at >= 0 && _items[at].State == MapQueueState.Installing) _items.RemoveAt(at);
        if (finished) _tally?.Finish();
        else _tally?.Drop();
    });

    /// <summary>The map stays: waiting, or failed when there is a <paramref name="problem"/>. Unless it was taken out meanwhile.</summary>
    private void Keep(MapQueueItem item, string? problem) => Change(() =>
    {
        _current = null;
        int at = Find(item.Code);
        if (at >= 0) _items[at] = _items[at] with { State = problem is null ? MapQueueState.Waiting : MapQueueState.Failed, Problem = problem };
        _tally?.Drop();
    });

    private int Find(string code) => _items.FindIndex(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase));

    private void Change(Action change)
    {
        lock (_gate)
        {
            change();
            Recount();
        }

        Save();
        Changed?.Invoke();
    }

    /// <summary>The running total follows what is added and taken out.</summary>
    private void Recount() => _tally?.Expect(_items.Count(i => i.State == MapQueueState.Waiting), _items.Where(i => i.State == MapQueueState.Waiting).Sum(i => i.Size));

    private sealed record Saved(string Code, string Title, long Size);

    private void Save()
    {
        lock (_gate)
        {
            try
            {
                if (_items.Count > 0) AtomicFile.WriteAllText(_file, JsonSerializer.Serialize(_items.Select(i => new Saved(i.Code, i.Title, i.Size))));
                else if (File.Exists(_file)) File.Delete(_file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The queue still works until the launcher closes.
            }
        }
    }

    private static List<MapQueueItem> Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return [];
            return (JsonSerializer.Deserialize<List<Saved?>>(File.ReadAllText(file)) ?? [])
                .Where(s => s is { Code: not null } && ContentIndex.IsSafeCode(s.Code) && MapListing.IsExtra(s.Code))
                .DistinctBy(s => s!.Code, StringComparer.OrdinalIgnoreCase)
                .Select(s => new MapQueueItem(s!.Code, s.Title ?? s.Code, Math.Max(0, s.Size))).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}
