using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using OpenScct.Launcher.GitHub;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Update;
using OpenScct.Launcher.Versioning;
using Xunit;

namespace OpenScct.Launcher.Tests;

/// <summary>What the windows of both launchers ask Core: the next step, when to poll, what to say.</summary>
public sealed class LauncherDecisionTests
{
    private static SemVersion? V(string? version) => version is null ? null : SemVersion.Parse(version);

    [Theory]
    [InlineData(null, null, false, false, false, GameStep.Install)]
    [InlineData("1.0.0", null, true, false, true, GameStep.Play)]
    [InlineData("1.0.0", null, true, true, true, GameStep.Update)]
    [InlineData("1.0.0", null, true, false, false, GameStep.GetFiles)]
    [InlineData("1.0.0", null, false, false, true, GameStep.Check)]
    [InlineData("1.0.0", null, false, true, true, GameStep.Update)]
    [InlineData("1.0.0", "1.1.0", true, false, true, GameStep.WaitForGame)]
    [InlineData("1.0.0", "1.1.0", true, true, true, GameStep.WaitForGame)]
    public void TheMainButtonHasOneStep(string? installed, string? pending, bool supported, bool update, bool files, GameStep expected) =>
        Assert.Equal(expected, GameSteps.Next(V(installed), V(pending), supported, update, files));

    [Fact]
    public void AListIsPolledAtMostEveryTenMinutesAndOnlyWithChecksOn()
    {
        var clock = new FakeClock();
        var polls = new PollSchedule(clock);
        Assert.False(polls.IsDue("game", checksOn: true));

        clock.Advance(PollSchedule.Interval);
        Assert.True(polls.IsDue("game", checksOn: true));
        Assert.False(polls.IsDue("game", checksOn: false));

        polls.Read("game");
        Assert.False(polls.IsDue("game", checksOn: true));
        Assert.True(polls.IsDue("editor", checksOn: true));

        clock.Advance(PollSchedule.Interval - TimeSpan.FromSeconds(1));
        Assert.False(polls.IsDue("game", checksOn: true));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(polls.IsDue("game", checksOn: true));
    }

    [Fact]
    public void TheSpeedStaysBetweenFilesAndStartsOverAfterAPause()
    {
        var clock = new FakeClock();
        var rate = new TransferRate(clock);
        Assert.Equal(0, rate.BytesPerSecond);
        for (int i = 0; i < 40; i++)
        {
            rate.Add(100_000);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.InRange(rate.BytesPerSecond, 950_000, 1_050_000);

        // The gap between two small files.
        clock.Advance(TimeSpan.FromMilliseconds(300));
        rate.Add(1000);
        Assert.InRange(rate.BytesPerSecond, 800_000, 1_050_000);

        clock.Advance(TimeSpan.FromMinutes(1));
        rate.Add(1000);
        Assert.Equal(0, rate.BytesPerSecond);
    }

    [Fact]
    public void SizesAreDecimalMegabytes()
    {
        Assert.Equal("12.3 MB", ByteSize.Mb(12_345_678));
        Assert.Equal("1.0 MB of 4.0 MB", ByteSize.Progress(1_000_000, 4_000_000, 0));
        Assert.Equal("1.0 MB of 4.0 MB  2.5 MB/s", ByteSize.Progress(1_000_000, 4_000_000, 2_500_000));
        Assert.Equal("1.0 MB", ByteSize.Progress(1_000_000, 0, 0));
    }

    [Fact]
    public void OnlyThePlayersOwnStopCountsAsOne()
    {
        using var player = new CancellationTokenSource();
        var timeout = new System.Threading.Tasks.TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");

        Assert.False(RunProblem.IsStop(timeout, player.Token));
        Assert.Contains("did not answer in time", RunProblem.From(timeout)!.Message);
        player.Cancel();
        Assert.True(RunProblem.IsStop(timeout, player.Token));
    }

    [Fact]
    public void ARejectedReleaseIsNotWorthAnotherTryAndABugIsNotHidden()
    {
        Assert.False(RunProblem.From(new UpdateRejectedException("bad"))!.CanRetry);
        Assert.False(RunProblem.From(new BlobUnavailableException("gone"))!.CanRetry);
        Assert.True(RunProblem.From(new IOException("disk"))!.CanRetry);
        Assert.Contains("502", RunProblem.From(new HttpRequestException("x", null, System.Net.HttpStatusCode.BadGateway))!.Message);
        Assert.Null(RunProblem.From(new NullReferenceException()));
    }

    private static UpdateCheck Offers(string? launcher) =>
        new(new ReleaseFeed([], ReleaseFeedSource.Network, null, null), null, null, false, launcher is not null) { LatestLauncher = V(launcher) };

    [Theory]
    [InlineData(null, null, LauncherStep.None)]
    [InlineData(null, "1.1.0", LauncherStep.Download)]
    [InlineData("1.1.0", null, LauncherStep.Restart)]
    [InlineData("1.1.0", "1.1.0", LauncherStep.Restart)]
    [InlineData("1.1.0", "1.2.0", LauncherStep.Download)]
    public void AStagedLauncherDoesNotStandInTheWayOfANewerOne(string? staged, string? offered, LauncherStep expected)
    {
        using var dir = new TempDir();
        LauncherSwap swap = Staged(dir, staged);
        Assert.Equal(expected, LauncherUpdate.Next(Offers(offered), swap));
    }

    [Fact]
    public void ALauncherThatCannotReplaceItselfLinksToTheDownload()
    {
        Assert.Equal(LauncherStep.DownloadByHand, LauncherUpdate.Next(Offers("1.1.0"), null));
        Assert.Equal(LauncherStep.None, LauncherUpdate.Next(null, null));
    }

    [Theory]
    [InlineData("1.1.0", "1.0.0", true)]
    [InlineData("1.1.0", "1.1.0", false)]
    [InlineData("1.1.0", "1.2.0", false)]
    [InlineData("", "1.0.0", false)]
    public void AStagedLauncherThatIsNotNewerIsDeletedAtStart(string staged, string running, bool kept)
    {
        using var dir = new TempDir();
        LauncherSwap swap = Staged(dir, staged);

        swap.DiscardStale(V(running));

        Assert.Equal(kept, swap.HasStaged);
        Assert.Equal(kept, File.Exists(swap.VersionPath));
    }

    [Fact]
    public void TheStagedVersionGoesWithTheSwapAndComesBackWithItsUndo()
    {
        using var dir = new TempDir();
        LauncherSwap swap = Staged(dir, "1.1.0");
        Assert.Equal(V("1.1.0"), swap.StagedVersion());

        string target = swap.Swap();
        Assert.False(File.Exists(swap.VersionPath));
        swap.Undo(target);

        Assert.Equal(V("1.1.0"), swap.StagedVersion());
    }

    /// <summary>A launcher with <paramref name="version"/> staged; an empty version is one staged without a note of it.</summary>
    private static LauncherSwap Staged(TempDir dir, string? version)
    {
        string exe = dir.Combine("OpenSCCT.Launcher.exe"), download = dir.Combine("download.exe");
        File.WriteAllText(exe, "old");
        File.WriteAllText(download, "new");
        var swap = new LauncherSwap(exe, LauncherPlatform.WindowsX64);
        if (version is not null) swap.Stage(download, version.Length == 0 ? null : V(version));
        return swap;
    }

    [Fact]
    public void FreeSpaceOnLinuxIsAskedOfTheNearestFolderThatExists()
    {
        using var dir = new TempDir();
        Assert.Equal(dir.Path, DiskSpace.Measured(dir.Combine("not", "there", "yet"), windows: false));
        if (OperatingSystem.IsWindows()) Assert.Equal(Path.GetPathRoot(dir.Path), DiskSpace.Measured(dir.Combine("x"), windows: true));
    }

    [Fact]
    public void ALauncherWithTheGamesNameIsNotARunningGame()
    {
        using Process self = Process.GetCurrentProcess();
        IReadOnlyList<RunningGame> running = new GameProcessProbe([self.ProcessName]).Running();
        Assert.DoesNotContain(running, g => g.ProcessId == Environment.ProcessId);
    }
}
