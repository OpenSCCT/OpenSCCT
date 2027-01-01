using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenScct.Launcher.Content;
using OpenScct.Maps;
using Xunit;

namespace OpenScct.Launcher.Tests;

/// <summary>The base game files: first download, stops, updates, repair, and the generations they leave.</summary>
public sealed class GameFilesDownloadTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string Builds(ContentFixture f) => Path.Combine(f.Layout.Content, SteamContentInstall.BuildsDirectory);

    private static Task<MapQueueResult?> Download(ContentFixture f, IProgress<ContentDownloadProgress>? progress = null, bool again = false, CancellationToken? cancel = null) =>
        new GameFilesDownload(f.Content, f.Packs, f.Queue).RunAsync(f.Index(), f.Http, progress, cancel ?? Cancel, again);

    [Fact]
    public async Task AStoppedFirstDownloadGoesOnWhereItWas()
    {
        using var f = new ContentFixture();
        using var stop = new CancellationTokenSource();
        int answered = 0;
        f.Before = _ => { if (++answered == 6) stop.Cancel(); return null; };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Download(f, cancel: stop.Token));
        Assert.Null(f.Content.ActiveRoot());
        GameFilesStatus stopped = f.Content.Status(f.Index());
        Assert.False(stopped.Ready);
        Assert.Equal(5, stopped.Unfinished!.Done);
        Assert.Equal(stopped.Unfinished.Total - 5, stopped.Unfinished.Missing.Count);
        Assert.True(stopped.Unfinished.BytesLeft > 0);
        string[] first = f.Asked.ToArray();
        f.Before = null;
        f.Asked.Clear();

        // A restart of the launcher in between.
        await f.NewContent().DownloadAsync(f.Index(), f.Http, null, Cancel);

        Assert.Empty(f.Asked.Intersect(first.Take(5)));
        Assert.NotNull(SteamContentInstall.ActiveRoot(f.Layout.Content));
        Assert.Null(f.NewContent().Status(f.Index()).Unfinished);
        Assert.Single(Directory.GetDirectories(Builds(f)));
    }

    [Fact]
    public async Task WhatIsLeftOfAFirstDownloadIsWhatResumeFetches()
    {
        using var f = new ContentFixture();
        using var stop = new CancellationTokenSource();
        int answered = 0;
        f.Before = _ => { if (++answered == 6) stop.Cancel(); return null; };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Download(f, cancel: stop.Token));
        f.Before = null;

        long left = GameFilesDownload.Status(f.Content, f.Packs, f.Index()).Unfinished!.BytesLeft!.Value;

        var progress = new ListProgress<ContentDownloadProgress>();
        await Download(f, progress);
        Assert.Equal(progress.Reports[0].Total - progress.Reports[0].Received, left);
    }

    [Fact]
    public async Task ABrokenArchiveOfAFirstDownloadResumesAfterAFailure()
    {
        using var f = new ContentFixture();
        f.Before = name => name == "chars" ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : null;
        await Assert.ThrowsAnyAsync<IOException>(() => Download(f));
        Assert.Equal(1, f.Content.Status(f.Index()).Unfinished!.Done);
        f.Before = null;
        f.Asked.Clear();
        await Download(f);
        Assert.DoesNotContain("core", f.Asked);
        Assert.NotNull(f.Content.ActiveRoot());
    }

    [Fact]
    public async Task OneProgressCoversTheBaseFilesAndTheOtherStockMaps()
    {
        using var f = new ContentFixture();
        var progress = new ListProgress<ContentDownloadProgress>();
        MapQueueResult? maps = await Download(f, progress);
        Assert.True(maps!.Success);
        long all = f.Index().Shared.Sum(p => p.Download.Size) + f.Index().Maps.Sum(m => m.Full!.Size);
        int count = 3 + SteamVersusMaps.All.Count + 2;
        Assert.All(progress.Reports, p => Assert.Equal((all, count), (p.Total, p.Count)));
        Assert.Equal(progress.Reports.Select(p => p.Received).Order(), progress.Reports.Select(p => p.Received));
        Assert.Equal(1, progress.Reports[^1].Fraction);
        Assert.Equal(count, progress.Reports[^1].Number);
        Assert.Equal(2, f.Packs.Installed().Count);
    }

    [Fact]
    public async Task AnExtraMapThatFailsStaysInTheQueueAndTheGameCanStart()
    {
        using var f = new ContentFixture();
        f.Before = name => name == ContentFixture.ExtraA ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : null;
        MapQueueResult? maps = await Download(f);
        Assert.NotNull(f.Content.ActiveRoot());
        Assert.Equal([ContentFixture.ExtraA], maps!.Failed.Select(i => i.Code));
        Assert.Equal([ContentFixture.ExtraB], maps.Installed);

        f.Before = null;
        MapQueue afterRestart = f.NewQueue();
        Assert.Equal([ContentFixture.ExtraA], afterRestart.Items.Select(i => i.Code));
        Assert.True((await afterRestart.RunAsync(f.Index(), null, Cancel)).Success);
        Assert.NotNull(f.Packs.InstalledMap(ContentFixture.ExtraA));
    }

    [Fact]
    public async Task OnlyTheFirstDownloadBringsTheOtherStockMaps()
    {
        using var f = new ContentFixture();
        Assert.True(f.Content.IsFirstDownload(f.Packs));
        await Download(f);
        Assert.False(f.Content.IsFirstDownload(f.Packs));
        f.Packs.RemoveMap(ContentFixture.ExtraA);
        f.Asked.Clear();
        await Download(f, again: true);
        Assert.Null(f.Packs.InstalledMap(ContentFixture.ExtraA));
        Assert.Equal(3 + SteamVersusMaps.All.Count, f.Asked.Count);
        Assert.Equal(0, f.Queue.Left);
    }

    [Fact]
    public async Task AnUpdateFetchesOnlyWhatChangedAndLeavesTheWorkingFilesAlone()
    {
        using var f = new ContentFixture();
        await Download(f);
        string before = f.Content.ActiveRoot()!;
        string map = SteamVersusMaps.DefaultHostMap;
        string world = Path.Combine(before, "svmap", map, "render", "world.glb");
        string old = File.ReadAllText(world);
        Assert.Null(f.Content.Status(f.Index()).Update);
        f.Change(map);
        f.Change("audio");
        GameFilesUpdate update = f.Content.Status(f.Index()).Update!;
        Assert.Equal(2, update.Titles.Count);
        Assert.Equal(f.Index().FindMap(map)!.Full!.Size + f.Index().Shared[2].Download.Size, update.Bytes);
        // A list from the cache offers nothing that could not be downloaded.
        Assert.Null(f.Content.Status(f.Index() with { FromOfflineCache = true }).Update);

        f.Before = name => name == map ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : null;
        await Assert.ThrowsAnyAsync<IOException>(() => Download(f));
        Assert.Equal(before, f.Content.ActiveRoot());
        Assert.Equal(old, File.ReadAllText(world));

        f.Before = null;
        f.Asked.Clear();
        f.InUse = true; // A game that started in between keeps its files.
        await Download(f);
        Assert.Equal([map], f.Asked);
        string after = f.NewContent().ActiveRoot()!;
        Assert.NotEqual(before, after);
        Assert.NotEqual(old, File.ReadAllText(Path.Combine(after, "svmap", map, "render", "world.glb")));
        Assert.Equal(old, File.ReadAllText(world));
        Assert.Null(f.NewContent().Status(f.Index()).Update);

        f.InUse = false;
        await f.Content.CleanAsync();
        Assert.False(Directory.Exists(before));
        Assert.Null(SteamContentInstall.MissingFile(after));
    }

    [Fact]
    public async Task ADamagedGenerationIsRepairedFromItsGoodPacks()
    {
        using var f = new ContentFixture();
        await Download(f);
        string before = f.Content.ActiveRoot()!;
        string map = SteamVersusMaps.DefaultHostMap;
        File.Delete(Path.Combine(before, "svmap", map, "sim", "collision.bin"));
        File.Delete(Path.Combine(before, "shared", "audio", "audio.json"));
        GodotSteamContent content = f.NewContent();
        Assert.False(content.Status(null).Ready);
        f.Asked.Clear();
        await content.DownloadAsync(f.Index(), f.Http, null, Cancel);
        Assert.Equal(new[] { "audio", map }.Order(), f.Asked.Order());
        Assert.NotNull(f.NewContent().ActiveRoot());
    }

    [Fact]
    public async Task FilesBuiltFromSteamAreNeverOfferedAnUpdateAndStillWork()
    {
        using var f = new ContentFixture();
        string built = await f.Content.PublishAsync((root, _) =>
        {
            foreach (string file in SteamContentInstall.RequiredFiles()) Write(root, file);
            // As launchers before this one recorded it.
            File.WriteAllText(Path.Combine(root, ContentState.FileName), """{"version":"current","game":"C:\\Steam\\Chaos Theory\\Versus","ok":true}""");
            return Task.CompletedTask;
        }, Cancel);
        GameFilesStatus status = f.Content.Status(f.Index());
        Assert.Equal((GameFilesSource.Steam, built), (status.Source, status.Root));
        Assert.Null(status.Update);
        GameFilesCard card = GameFilesCard.For(status, null, canBuild: true);
        Assert.Contains("Steam", card.Heading);
        Assert.DoesNotContain("version current", card.Detail);
        Assert.Equal(GameFilesAction.ChooseSteamFolder, card.Action);
        await f.Content.CleanAsync();
        Assert.Equal(built, f.Content.ActiveRoot());

        // Only when the player asks for the GitHub files. Nothing is taken over from the built ones.
        await Download(f);
        Assert.Contains("core", f.Asked);
        Assert.Equal(GameFilesSource.GitHub, f.NewContent().Status(f.Index()).Source);
    }

    [Fact]
    public async Task TheCardNamesWhatItsButtonDoes()
    {
        using var f = new ContentFixture();
        string steam = Path.Combine("Steam", "Chaos Theory", "Versus");
        GameFilesCard none = GameFilesCard.For(f.Content.Status(null), null, canBuild: true);
        Assert.Equal(("Choose Steam folder", GameFilesAction.ChooseSteamFolder), (none.Button, none.Action));
        await Download(f);
        GameFilesCard known = GameFilesCard.For(f.Content.Status(null), steam, canBuild: true);
        Assert.Equal(("Game files from GitHub", "Build from Steam", GameFilesAction.BuildFromSteam), (known.Heading, known.Button, known.Action));
        Assert.Contains("Chaos Theory", known.Detail);
        Assert.Equal(GameFilesAction.ChooseSteamFolder, GameFilesCard.For(f.Content.Status(null), steam, canBuild: false).Action);
    }

    [Fact]
    public async Task OldGenerationsGoOnlyWhenNothingUsesThemAndNeverTheNamedOne()
    {
        using var f = new ContentFixture();
        await Download(f);
        string active = f.Content.ActiveRoot()!;
        string old = Path.Combine(Builds(f), Guid.NewGuid().ToString("N"));
        string foreign = Path.Combine(Builds(f), "my folder");
        Write(old, "shared/classes.json");
        Write(foreign, "notes.txt");
        string outside = f.Dir.Combine("outside");
        Write(outside, "keep.txt");
        Link(Path.Combine(old, "link"), outside);

        f.InUse = true;
        await f.Content.CleanAsync();
        Assert.True(Directory.Exists(old));

        f.InUse = false;
        string pointer = Path.Combine(f.Layout.Content, SteamContentInstall.PointerFile);
        string text = File.ReadAllText(pointer);
        File.WriteAllText(pointer, "damaged");
        await f.Content.CleanAsync();
        Assert.True(Directory.Exists(old));

        File.WriteAllText(pointer, text);
        File.Delete(Path.Combine(active, "shared", "classes.json")); // Not complete any more, but named.
        await f.Content.CleanAsync();
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(active));
        Assert.True(File.Exists(Path.Combine(foreign, "notes.txt")));
        Assert.True(File.Exists(Path.Combine(outside, "keep.txt")));
    }

    [Fact]
    public async Task ADownloadWaitsForTheCleanupAtTheStart()
    {
        using var f = new ContentFixture();
        await Download(f);
        Write(Path.Combine(Builds(f), Guid.NewGuid().ToString("N")), "shared/classes.json");
        using var entered = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        GodotSteamContent content = new(f.Layout) { InUseOverride = () => { entered.Set(); go.Wait(Cancel); return false; } };
        Task clean = content.CleanAsync();
        entered.Wait(Cancel);
        Task<string> download = content.DownloadAsync(f.Index(), f.Http, null, Cancel);
        go.Set();
        await clean;
        Assert.Equal(await download, content.ActiveRoot());
    }

    [Fact]
    public async Task TooLittleRoomIsSaidBeforeAnythingIsFetched()
    {
        using var f = new ContentFixture { Free = 1000 };
        var error = await Assert.ThrowsAsync<ContentSpaceException>(() => Download(f));
        Assert.Contains("free disk space", error.Message);
        Assert.Empty(f.Asked);
        f.Free = long.MaxValue;
        await Download(f);
        Assert.NotNull(f.Content.ActiveRoot());
    }

    [Fact]
    public async Task AListThisLauncherCannotReadSaysSo()
    {
        using var f = new ContentFixture();
        ContentIndex index = ContentIndex.Empty with { Problem = "The maps on GitHub need a newer version." };
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => f.Content.DownloadAsync(index, f.Http, null, Cancel));
        Assert.Equal(index.Problem, error.Message);
        Assert.Null(f.Content.Status(index).Update);
    }

    private static void Write(string root, string relative)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "fixture");
    }

    private static void Link(string link, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(link, target); return; }
        using Process process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
