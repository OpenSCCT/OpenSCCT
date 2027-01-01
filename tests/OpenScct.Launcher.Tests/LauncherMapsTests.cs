using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using OpenScct.Launcher.Launch;
using OpenScct.Launcher.Shell;
using OpenScct.Maps;
using Xunit;

namespace OpenScct.Launcher.Tests;

/// <summary>The Maps page through the launcher: filters, the queue, and maps in use.</summary>
public sealed class LauncherMapsTests
{
    private const string A = ContentFixture.ExtraA, B = ContentFixture.ExtraB;

    private static ShellFixture Shell()
    {
        var shell = new ShellFixture();
        shell.HaveGame("0.8.170");
        shell.HaveFiles();
        return shell;
    }

    private static void Download(ShellFixture shell, string code)
    {
        shell.Press(shell.Map(code).Main);
        shell.Until(() => shell.Map(code).State == MapCardState.Installed);
    }

    [Fact]
    public void AMapIsDownloadedFoundFilteredAndRemoved()
    {
        using ShellFixture shell = Shell();
        shell.Start();
        Assert.Equal((2, 0, 0), (shell.State.Maps.Total, shell.State.Maps.Installed, shell.State.Maps.Updates));
        Assert.Equal("Download", shell.Map(A).Main.Text);

        Download(shell, A);
        shell.Until(() => shell.State.Notice is not null);
        Assert.Equal($"{shell.Map(A).Title} is installed.", shell.State.Notice!.Text);
        shell.Model.SetMapFilter(MapFilter.Installed);
        Assert.Equal([A], shell.State.Maps.Cards.Select(c => c.Code));
        shell.Model.SetMapFilter(MapFilter.Updates);
        Assert.Equal("All maps are up to date.", shell.State.Maps.Message!.Text);
        shell.Model.SetMapFilter(MapFilter.All);
        shell.Model.SetMapSearch("extrab");
        Assert.Equal([B], shell.State.Maps.Cards.Select(c => c.Code));
        shell.Model.SetMapSearch("zzz");
        Assert.Equal("No map matches.", shell.State.Maps.Message!.Text);
        shell.Model.SetMapSearch("");

        shell.Press(shell.Map(A).Main);
        shell.Answer("Cancel");
        shell.Ui.Quiet();
        Assert.Equal(MapCardState.Installed, shell.Map(A).State);
        shell.Press(shell.Map(A).Main);
        shell.Answer("Remove");
        shell.Until(() => shell.Map(A).State == MapCardState.Available);
    }

    [Fact]
    public void UpdateAllTakesEveryUpdateAndCancelAllStops()
    {
        using ShellFixture shell = Shell();
        shell.Start();
        Download(shell, A);
        Download(shell, B);
        shell.Content.Change(A);
        shell.Content.Change(B);
        shell.Press(shell.State.Maps.Actions.Single(a => a.Text == "Reload"));
        shell.Until(() => shell.State.Maps.Updates == 2);
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.Before = async (url, cancel) =>
        {
            if (url.Contains("example.test", StringComparison.Ordinal)) await go.Task.WaitAsync(cancel);
            return null;
        };

        shell.Press(shell.State.Maps.Actions.Single(a => a.Text == "Update all"));
        shell.Until(() => shell.State.Maps.Cards.Any(c => c.State == MapCardState.Working));
        Assert.Contains(shell.State.Maps.Cards, c => c.State == MapCardState.Waiting);
        Assert.NotNull(shell.State.Maps.Work);
        Assert.True(shell.Blade().Main.Enabled);
        Assert.Null(shell.Blade().Work);
        shell.Press(shell.State.Maps.Actions.Single(a => a.Text == "Cancel all"));
        shell.Until(() => shell.State.Maps.Work is null);
        Assert.All(shell.State.Maps.Cards, c => Assert.Equal(MapCardState.UpdateAvailable, c.State));

        go.SetResult();
        shell.Press(shell.State.Maps.Actions.Single(a => a.Text == "Update all"));
        shell.Until(() => shell.State.Maps.Updates == 0);
    }

    [Fact]
    public void AfterAStopThePlayerHearsWhatHadFinished()
    {
        using ShellFixture shell = Shell();
        shell.Start();
        shell.Before = async (url, cancel) =>
        {
            if (url.Contains(B, StringComparison.Ordinal)) await Task.Delay(-1, cancel);
            return null;
        };
        shell.Press(shell.Map(A).Main);
        shell.Press(shell.Map(B).Main);
        shell.Until(() => shell.Map(B).State == MapCardState.Working);

        shell.Press(shell.State.Maps.Work!.Cancel);
        shell.Until(() => shell.State.Notice is not null);

        Assert.Equal((Severity.Info, $"{shell.Map(A).Title} is installed. 1 map is still waiting."), (shell.State.Notice!.Severity, shell.State.Notice.Text));
        Assert.Contains(shell.State.Maps.Actions, a => a.Text == "Resume");
    }

    [Fact]
    public void AFailedMapSaysWhyAndIsTriedAgain()
    {
        using ShellFixture shell = Shell();
        shell.Start();
        bool fail = true;
        shell.Before = (url, _) => Task.FromResult(fail && url.Contains(A, StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.NotFound) : null);

        shell.Press(shell.Map(A).Main);
        shell.Until(() => shell.Map(A).State == MapCardState.Failed && shell.State.Notice is not null);
        Assert.StartsWith("The download failed. The download is not on the server any more.", shell.Map(A).Detail, StringComparison.Ordinal);
        Assert.Equal("Try again", shell.Map(A).Main.Text);
        fail = false;
        Download(shell, A);
    }

    [Fact]
    public void DownloadsStepAsideForTheGameAndGoOnAfterIt()
    {
        using ShellFixture shell = Shell();
        shell.Start();
        bool hold = true;
        shell.Before = async (url, cancel) =>
        {
            if (hold && url.Contains("example.test", StringComparison.Ordinal)) await Task.Delay(-1, cancel);
            return null;
        };
        shell.Press(shell.Map(A).Main);
        shell.Until(() => shell.Map(A).State == MapCardState.Working);

        shell.Press("Play");
        shell.Until(() => shell.Programs.Started.Count == 1 && shell.State.Maps.Work is null);
        hold = false;
        shell.Pass(5);
        Assert.Equal(MapCardState.Waiting, shell.Map(A).State);
        Assert.Equal("Downloads go on after you close the game.", shell.State.Maps.Message!.Text);
        shell.Games.Games.Clear();
        shell.Pass(5);
        shell.Until(() => shell.Map(A).State == MapCardState.Installed);
    }

    [Fact]
    public void MapsWaitBehindAnUpdateOfTheGame()
    {
        using ShellFixture shell = Shell();
        shell.Release("0.8.188");
        shell.Start();
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        shell.Before = async (url, cancel) =>
        {
            if (url.EndsWith("win-x64.zip", StringComparison.Ordinal)) await go.Task.WaitAsync(cancel);
            return null;
        };
        shell.Press("Update");
        shell.Until(() => shell.Blade().Work?.Title == "Downloading 0.8.188");

        shell.Press(shell.Map(A).Main);
        shell.Until(() => shell.Map(A).State == MapCardState.Waiting);
        Assert.Equal("OpenSCCT is being updated. Maps you add are downloaded after that.", shell.State.Maps.Message!.Text);
        go.SetResult();
        shell.Until(() => shell.Map(A).State == MapCardState.Installed);
        Assert.Equal("Ready to play", shell.Blade().Heading);
    }

    [Fact]
    public void AMapForANewerGameSaysSo()
    {
        using ShellFixture shell = Shell();
        shell.MinimumGame[A] = "0.8.200";
        shell.MinimumGame[B] = "0.8.170";
        shell.Start();

        Assert.Equal(("Needs OpenSCCT 0.8.200", false), (shell.Map(A).Status, shell.Map(A).Main.Enabled));
        Assert.True(shell.Map(B).Main.Enabled);
    }

    [Fact]
    public void WithoutAListThePageSaysWhyAndLoadsItAgain()
    {
        using ShellFixture shell = Shell();
        shell.Offline = true;
        shell.Start();
        Assert.Equal("The map list has not loaded. GitHub could not be reached. Check your internet connection.", shell.State.Maps.Message!.Text);

        shell.Offline = false;
        shell.Press(shell.State.Maps.Message.Action);
        shell.Until(() => shell.State.Maps.Cards.Count == 2);
        Assert.Null(shell.State.Maps.Message);
    }

    [Fact]
    public void ARunningGameKeepsItsMaps()
    {
        using ShellFixture shell = Shell();
        shell.Start();
        Download(shell, A);
        shell.RunGame();

        shell.Press(shell.Map(A).Main);
        shell.Answer("Remove");
        shell.Until(() => shell.State.Notice?.Severity == Severity.Error);

        Assert.EndsWith("Close the game and the Editor to change maps.", shell.State.Notice!.Text, StringComparison.Ordinal);
        Assert.Equal(MapCardState.Installed, shell.Map(A).State);

        // A copy from another folder reads the same maps.
        shell.Games.Games[0] = new RunningGame(9, Path.Combine(Path.GetTempPath(), "a checkout", "OpenSCCT.exe"));
        shell.Press(shell.Map(A).Main);
        shell.Answer("Remove");
        shell.Until(() => shell.State.Notice?.Text.EndsWith("Another copy of OpenSCCT is running. Close it to change maps.", StringComparison.Ordinal) == true);
        Assert.Equal(MapCardState.Installed, shell.Map(A).State);
    }

    private static string? MapsNote(ShellFixture shell) => shell.Blade().Links.Single(l => l.Text == "Maps").Detail;

    [Fact]
    public void TheMapsButtonSaysHowManyMapsThereAreToGet()
    {
        using var shell = new ShellFixture();
        shell.Start();
        // Nothing can be played, so there is nothing to say about maps.
        Assert.Null(MapsNote(shell));

        shell.HaveGame("0.8.170");
        shell.HaveFiles();
        shell.Model.Activated();
        shell.Until(() => MapsNote(shell) == "2 maps available");
        shell.Press(shell.Map(ContentFixture.ExtraA).Main);
        shell.Until(() => MapsNote(shell) == "1 map available");
        shell.Press(shell.Map(ContentFixture.ExtraB).Main);
        shell.Until(() => shell.Map(ContentFixture.ExtraB).State == MapCardState.Installed);
        shell.Ui.Quiet();
        Assert.Null(MapsNote(shell));

        shell.Content.Change(ContentFixture.ExtraA);
        shell.Press(shell.State.Maps.Actions.Single(a => a.Text == "Reload"));
        shell.Until(() => MapsNote(shell) == "1 map update");
    }

    [Fact]
    public void WithoutMapsNoneIsCalledUpToDate()
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Start();
        shell.Model.SetMapFilter(MapFilter.Updates);
        Assert.Equal("No maps are downloaded yet.", shell.State.Maps.Message!.Text);
    }

    [Theory]
    [InlineData("search")]
    [InlineData("filter")]
    [InlineData("choice")]
    [InlineData("use")]
    [InlineData("leave")]
    public void TheMarkOfALinkGoesWithTheNextThingThePlayerDoes(string next)
    {
        using ShellFixture shell = ShellFixture.Playable();
        shell.Start();
        shell.Model.Open(new LauncherRequest(LauncherRequestKind.Map, ContentFixture.ExtraA));
        shell.Until(() => shell.State.Maps.Highlight == ContentFixture.ExtraA);
        // Coming back to the page by itself changes nothing.
        shell.Model.ShowPage(LauncherPage.Maps);
        shell.Ui.Quiet();
        Assert.Equal(ContentFixture.ExtraA, shell.State.Maps.Highlight);

        switch (next)
        {
            case "search": shell.Model.SetMapSearch("Extra"); break;
            case "filter": shell.Model.SetMapFilter(MapFilter.Installed); break;
            case "choice": shell.State.Maps.Choices.Single(c => c.Name == "Order").Select(1); break;
            case "use": shell.Press(shell.Map(ContentFixture.ExtraA).Main); break;
            default: shell.Model.ShowPage(LauncherPage.Settings); break;
        }

        Assert.Null(shell.State.Maps.Highlight);
    }
}
