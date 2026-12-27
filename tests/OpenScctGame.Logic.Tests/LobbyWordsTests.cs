using OpenScct.Core;
using OpenScct.Server.Online;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>The words of the "In the light" Lobby Room.</summary>
public sealed class LobbyWordsTests
{
    [Fact]
    public void TheMatchIsOneSentenceWithItsHost()
    {
        LobbySetup s = new() { Mode = EGameMode.GM_Multi, TimeLimit = 10, MaxPlayers = 8 };
        string mode = LobbySetup.ModeName(s.Mode);
        Assert.Equal(mode + ", 10 minutes, up to 8 players. Night watch, hosted by Ada.", LobbyWords.Match(s, "Night watch", "Ada", local: false));
        Assert.Equal(mode + ", no time limit, up to 8 players. Hosted by you.", LobbyWords.Match(s with { TimeLimit = 0 }, "", "Ada", local: true));
        Assert.Equal(mode + ", 1 minute, up to 8 players. Hub 1, on a dedicated server.", LobbyWords.Match(s with { TimeLimit = 1 }, "Hub 1", null, local: false));
    }

    [Theory]
    [InlineData(0, 0, "")]
    [InlineData(1, 0, "1 player")]
    [InlineData(0, 2, "2 bots")]
    [InlineData(2, 1, "2 players, 1 bot")]
    public void ASideCountsPeopleAndBots(int people, int bots, string text) => Assert.Equal(text, LobbyWords.Count(people, bots));

    [Fact]
    public void ManyNamesAreShortened()
    {
        Assert.Equal("Ada", LobbyWords.Names(["Ada"]));
        Assert.Equal("Ada and Ben", LobbyWords.Names(["Ada", "Ben"]));
        Assert.Equal("Ada, Ben and Cy", LobbyWords.Names(["Ada", "Ben", "Cy"]));
        Assert.Equal("Ada, Ben and 3 others", LobbyWords.Names(["Ada", "Ben", "Cy", "Di", "Ed"]));
    }

    [Fact]
    public void AGuestReadsWhoIsWaitedFor()
    {
        Assert.Equal("Waiting for you. Press Ready when your loadout is set.", LobbyWords.Status(new LobbyStanding()));
        Assert.Equal("Waiting for you and Ada.", LobbyWords.Status(new LobbyStanding { Waiting = ["Ada"] }));
        Assert.Equal("Waiting for Ada.", LobbyWords.Status(new LobbyStanding { Ready = true, Waiting = ["Ada"] }));
        Assert.Equal("Everyone is ready. The host starts the match.", LobbyWords.Status(new LobbyStanding { Ready = true }));
        Assert.Equal("You are watching. Join a side to play.", LobbyWords.Status(new LobbyStanding { Watching = true, Waiting = ["Ada"] }));
    }

    [Fact]
    public void WhoCanStartReadsWhen()
    {
        LobbyStanding host = new() { Ready = true, CanLaunch = true };
        Assert.Equal("Waiting for Ada. You can start when everyone is ready.", LobbyWords.Status(host with { Waiting = ["Ada"] }));
        Assert.Equal("Everyone is ready. Start when you like.", LobbyWords.Status(host));
        Assert.Equal("Everyone is ready. Start when you like.", LobbyWords.Status(host with { Watching = true, Ready = false }));
        Assert.Equal("Everyone else is ready. Press Ready, then start.", LobbyWords.Status(host with { Ready = false }));
        Assert.Equal("Nobody has joined a side yet.", LobbyWords.Status(host with { AnyoneOnASide = false }));
    }

    [Fact]
    public void TheStartAndTheMapComeFirst()
    {
        LobbyStanding at = new() { Waiting = ["Ada"], MapProblems = [("Ben", false), ("Cy", true)] };
        Assert.Equal("Ben does not have this map. Cy has another version of this map.", LobbyWords.Status(at));
        Assert.Equal("Get it", LobbyWords.Status(at with { Download = "Get it" }));
        Assert.Equal("The match starts in 1 second.", LobbyWords.Status(at with { Launching = true, Seconds = 1 }));
        Assert.Equal("The match starts in 3 seconds.", LobbyWords.Status(at with { Launching = true, Seconds = 3, Download = "Get it" }));
        Assert.Equal("Getting the bots ready for this map.", LobbyWords.Status(at with { Launching = true, PreparingBots = true }));
    }

    [Theory]
    [InlineData(1f, 1, 1.5f)]
    [InlineData(1f, -1, 0.75f)]
    [InlineData(0.6f, 1, 0.75f)]
    [InlineData(2f, 1, 2f)]
    [InlineData(0f, -1, 0f)]
    public void VolumeStepsThroughItsStops(float from, int by, float to) => Assert.Equal(to, LobbyWords.StepVolume(from, by));

    [Fact]
    public void TheHostStartsAndAGuestIsReady()
    {
        Assert.Equal("Start match", LobbyWords.MainAction(host: true, ready: false, launching: false));
        Assert.Equal("Cancel start", LobbyWords.MainAction(host: true, ready: false, launching: true));
        Assert.Equal("Ready", LobbyWords.MainAction(host: false, ready: false, launching: false));
        Assert.Equal("Cancel ready", LobbyWords.MainAction(host: false, ready: true, launching: false));
    }
}
