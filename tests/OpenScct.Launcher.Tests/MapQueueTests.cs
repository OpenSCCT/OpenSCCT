using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Content;
using OpenScct.Maps;
using Xunit;

namespace OpenScct.Launcher.Tests;

public sealed class MapQueueTests
{
    private const string A = ContentFixture.ExtraA, B = ContentFixture.ExtraB;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static ContentMap[] Extras(ContentFixture f) => [.. f.Index().Maps.Where(m => MapListing.IsExtra(m.Code))];

    [Fact]
    public async Task AGameStartedInBetweenKeepsTheRestForResume()
    {
        using var f = new ContentFixture();
        bool running = false;
        MapQueue queue = f.NewQueue(() => running ? "Close the game." : null);
        Assert.Equal(2, queue.Add(Extras(f)));
        Assert.Equal(0, queue.Add(Extras(f)));
        f.Before = _ => { running = true; return null; };
        MapQueueResult result = await queue.RunAsync(f.Index(), null, Cancel);
        Assert.Equal((MapQueueEnd.InUse, 1), (result.End, result.Left));
        Assert.Equal([A], result.Installed);
        Assert.Contains("Close the game.", result.Summary);
        Assert.Contains("1 map is still waiting", result.Summary);
        Assert.Equal([(B, MapQueueState.Waiting)], queue.Items.Select(i => (i.Code, i.State)));

        running = false;
        f.Before = null;
        result = await queue.RunAsync(f.Index(), null, Cancel);
        Assert.True(result.Success);
        Assert.Equal("ExtraB is downloaded and ready to play.", result.Summary);
        Assert.Empty(queue.Items);
        Assert.False(File.Exists(Path.Combine(f.Layout.Cache, "map-queue.json")));
    }

    [Fact]
    public async Task ALostConnectionStopsTheQueueAndAServerErrorOnlyItsMap()
    {
        using var f = new ContentFixture();
        f.Queue.Add(Extras(f));
        f.Before = _ => throw new HttpRequestException("No such host is known.");
        MapQueueResult result = await f.Queue.RunAsync(f.Index(), null, Cancel);
        Assert.Equal((MapQueueEnd.Offline, 2), (result.End, result.Left));
        Assert.DoesNotContain(B, f.Asked);

        f.Before = name => name == A ? new HttpResponseMessage(HttpStatusCode.NotFound) : null;
        result = await f.Queue.RunAsync(f.Index(), null, Cancel);
        Assert.Equal((MapQueueEnd.Done, 1), (result.End, result.Left));
        Assert.Equal([B], result.Installed);
        MapQueueItem failed = Assert.Single(f.Queue.Items);
        Assert.Equal((A, MapQueueState.Failed), (failed.Code, failed.State));
        Assert.NotNull(failed.Problem);
        Assert.Contains("ExtraA could not be downloaded.", result.Summary);

        // Choosing it again makes it wait again.
        Assert.Equal(1, f.Queue.Add(Extras(f).Take(1)));
        Assert.Equal(MapQueueState.Waiting, Assert.Single(f.Queue.Items).State);
    }

    [Fact]
    public async Task StopKeepsTheQueueAndTakingOneOutGoesOnWithTheNext()
    {
        using var f = new ContentFixture();
        using var stop = new CancellationTokenSource();
        f.Queue.Add(Extras(f));
        f.Before = _ => { stop.Cancel(); return null; };
        MapQueueResult result = await f.Queue.RunAsync(f.Index(), null, stop.Token);
        Assert.Equal((MapQueueEnd.Stopped, 2), (result.End, result.Left));
        Assert.All(f.Queue.Items, i => Assert.Equal(MapQueueState.Waiting, i.State));

        f.Before = name => { if (name == A) f.Queue.Remove(A); return null; };
        result = await f.Queue.RunAsync(f.Index(), null, Cancel);
        Assert.Equal((MapQueueEnd.Done, 0), (result.End, result.Left));
        Assert.Equal([B], result.Installed);
        Assert.Null(f.Packs.InstalledMap(A));
    }

    [Fact]
    public async Task MapsCanJoinARunAndTheTotalFollows()
    {
        using var f = new ContentFixture();
        ContentMap[] maps = Extras(f);
        f.Queue.Add(maps.Take(1));
        f.Before = name => { if (name == A) f.Queue.Add(maps); return null; };
        var progress = new ListProgress<ContentDownloadProgress>();
        MapQueueResult result = await f.Queue.RunAsync(f.Index(), progress, Cancel);
        Assert.Equal([A, B], result.Installed);
        Assert.Equal((2, 2, maps.Sum(m => m.Full!.Size)), (progress.Reports[^1].Number, progress.Reports[^1].Count, progress.Reports[^1].Total));
        Assert.Equal(1, progress.Reports[^1].Fraction);
    }

    [Fact]
    public async Task AFullDiskEndsTheRunBeforeTheDownloadAndKeepsEveryMap()
    {
        using var f = new ContentFixture { Free = 10 };
        f.Queue.Add(Extras(f));
        MapQueueResult result = await f.Queue.RunAsync(f.Index(), null, Cancel);
        Assert.Equal((MapQueueEnd.DiskFull, 2), (result.End, result.Left));
        Assert.Contains("free disk space", result.Summary);
        Assert.Empty(f.Asked);
    }

    [Fact]
    public async Task TheListCountsUpdatesAndSurvivesDoubleEntries()
    {
        using var f = new ContentFixture();
        f.Queue.Add(Extras(f));
        await f.Queue.RunAsync(f.Index(), null, Cancel);
        Assert.Empty(MapListing.Updates(f.Index(), f.Packs));
        f.Change(A);
        Assert.Equal([A], MapListing.Updates(f.Index(), f.Packs).Select(m => m.Code));
        Assert.Empty(MapListing.Updates(f.Index() with { FromOfflineCache = true }, f.Packs));
        IReadOnlyList<MapListing> all = MapListing.Read(f.Index(), f.Packs);
        Assert.Equal([(A, MapState.UpdateAvailable), (B, MapState.Downloaded)], all.Select(m => (m.Code, m.State)));
        Assert.All(MapListing.Read(null, f.Packs), m => Assert.Equal(MapState.Unlisted, m.State));

        string file = Path.Combine(f.Layout.Packs, "installed.json");
        string text = File.ReadAllText(file);
        int start = text.IndexOf('{', text.IndexOf('[')), end = text.LastIndexOf(']');
        File.WriteAllText(file, text[..end] + "," + text[start..end] + text[end..]);
        Assert.Equal(2, MapListing.Read(f.Index(), new ContentStore(f.Layout.Packs, f.Http)).Count);

        // A folder deleted by hand can be downloaded again.
        Directory.Delete(Path.Combine(f.Packs.SvMapRoot, B), recursive: true);
        Assert.Equal(MapState.Available, MapListing.Read(f.Index(), f.Packs).Single(m => m.Code == B).State);
    }

    [Fact]
    public void ADamagedQueueFileIsAnEmptyQueue()
    {
        using var f = new ContentFixture();
        Directory.CreateDirectory(f.Layout.Cache);
        File.WriteAllText(Path.Combine(f.Layout.Cache, "map-queue.json"), """[{"Code":"../evil"},null,{"Code":"AQU03","Title":"Aquarius"},{"Code":"Good"}]""");
        Assert.Equal(["Good"], f.NewQueue().Items.Select(i => i.Code));
        File.WriteAllText(Path.Combine(f.Layout.Cache, "map-queue.json"), "{");
        Assert.Empty(f.NewQueue().Items);
    }

    [Fact]
    public void AReportAfterTheEndIsDropped()
    {
        SynchronizationContext? before = SynchronizationContext.Current;
        var window = new Window();
        var shown = new List<int>();
        try
        {
            SynchronizationContext.SetSynchronizationContext(window);
            var progress = new UiProgress<int>(shown.Add);
            progress.Report(1);
            Assert.Empty(shown); // Posted, never run on the reporting thread.
            window.Run();
            progress.Report(2);
            progress.Dispose();
            window.Run();
        }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
        Assert.Equal([1], shown);
    }

    [Fact]
    public void TheSpeedLeavesOutWhatAnEarlierTryReceived()
    {
        var time = new Clock();
        var list = new ListProgress<ContentDownloadProgress>();
        var tally = new DownloadTally(list, time);
        tally.Expect(1, 500);
        IProgress<PackProgress> report = tally.Start("Map", 1000);
        report.Report(new PackProgress(600, 1000, false));
        time.Now += TimeSpan.FromSeconds(1);
        report.Report(new PackProgress(700, 1000, false));
        Assert.Equal((700, 1500, 100, 1, 2), (list.Reports[^1].Received, list.Reports[^1].Total, list.Reports[^1].BytesPerSecond, list.Reports[^1].Number, list.Reports[^1].Count));
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Now { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.Ticks;
    }

    private sealed class Window : SynchronizationContext
    {
        private readonly Queue<Action> _posts = new();
        public override void Post(SendOrPostCallback d, object? state) => _posts.Enqueue(() => d(state));
        public void Run() { while (_posts.TryDequeue(out Action? post)) post(); }
    }
}
