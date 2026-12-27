using System.Linq;
using OpenScct.Net.Discovery;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class MenuSessionsTests
{
    private static ServerEntry Session(string id, int players, int max, params byte[] teams) => new()
    {
        Id = id, Players = players, MaxPlayers = max, PlayerTeams = teams, Kind = ServerKind.Game, Phase = SessionPhase.Lobby,
    };

    private static string Order(ServerListResponse list, params (string Id, int Ping)[] pings) =>
        string.Join(",", MenuSessions.Waiting(list, _ => null, s => pings.FirstOrDefault(p => p.Id == s.Id) is { Id: not null } p ? p.Ping : -1).Select(s => s.Id));

    [Fact]
    public void WaitingLeavesOutWhatQuickJoinCouldNotEnter()
    {
        var list = new ServerListResponse
        {
            Servers =
            [
                Session("full", 4, 4), Session("empty", 0, 4), Session("locked", 2, 4) with { Password = true },
                Session("practice", 1, 4) with { Practice = true }, Session("hub", 9, 50) with { Kind = ServerKind.Hub },
                Session("other-build", 3, 4), Session("good", 1, 4),
            ],
        };
        Assert.Equal(["good"], MenuSessions.Waiting(list, s => s.Id == "other-build" ? "another build" : null, _ => -1).Select(s => s.Id));
        Assert.Equal(["empty", "good", "other-build"], MenuSessions.Open(list, _ => null).Select(s => s.Id).Order());
        Assert.Empty(MenuSessions.Waiting(null, _ => null, _ => -1));
    }

    [Fact]
    public void NearLobbiesWithTheFewestPlacesLeftComeFirst()
    {
        var list = new ServerListResponse
        {
            Servers =
            [
                Session("far", 3, 4), Session("round", 3, 4) with { Phase = SessionPhase.Match },
                Session("two-left", 2, 4), Session("one-left", 3, 4),
            ],
        };
        Assert.Equal("one-left,two-left,round,far", Order(list, ("far", 220), ("one-left", 40)));
    }

    [Fact]
    public void SidesNeedEveryPlayersTeam()
    {
        Assert.Equal((new SessionSide(2, 2), new SessionSide(1, 2)), MenuSessions.Sides(Session("a", 3, 4, 0, 0, 1)));
        Assert.Null(MenuSessions.Sides(Session("a", 3, 4, 0, 1)));
        Assert.Null(MenuSessions.Sides(Session("spectator", 2, 4, 0, 255)));
        Assert.Null(MenuSessions.Sides(Session("uneven", 3, 4, 0, 0, 0)));
        Assert.Null(MenuSessions.Sides(Session("odd", 1, 3, 0)));
    }

    [Theory]
    [InlineData("STEEL SQUAT", "Steel Squat")]
    [InlineData("STATION II", "Station II")]
    [InlineData("KRAUSER LAB 2", "Krauser Lab 2")]
    [InlineData("My Map BNK", "My Map BNK")]
    [InlineData("33", "33")]
    [InlineData("", "")]
    public void MapNamesAreNotShouted(string name, string expected) => Assert.Equal(expected, MenuSessions.Spoken(name));

    [Theory]
    [InlineData("needs one mercenary", 3, 4, new byte[] { 0, 0, 1 })]
    [InlineData("needs 2 spies", 2, 4, new byte[] { 1, 1 })]
    [InlineData("has 2 places free", 2, 4, new byte[] { 0, 1 })]
    [InlineData("has one place free", 3, 4, new byte[0])]
    public void NeedsNamesTheShortSide(string expected, int players, int max, byte[] teams) =>
        Assert.Equal(expected, MenuSessions.Needs(Session("a", players, max, teams)));
}
