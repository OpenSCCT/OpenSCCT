using System.Linq;
using OpenScct.Net.Discovery;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public sealed class SessionBoardTests
{
    private static SessionItem Session(string key, int players, int max, params byte[] teams) => new()
    {
        Key = key, Name = key, Players = players, MaxPlayers = max, Phase = SessionPhase.Lobby,
        People = [.. teams.Select((t, i) => new ServerInfoPlayer("P" + i, t))],
    };

    private static string Keys(SessionFilter filter, params SessionItem[] sessions) => string.Join(",", SessionBoard.Shown(sessions, filter).Select(s => s.Key));

    [Fact]
    public void SessionsThePlayerCanEnterComeFirst()
    {
        Assert.Equal("two,one,round,far,empty,full,other", Keys(default,
            Session("other", 3, 4) with { Block = JoinBlock.OtherBuild }, Session("full", 4, 4) with { Block = JoinBlock.Full },
            Session("empty", 0, 4), Session("far", 3, 4) with { PingMs = 220 }, Session("round", 3, 4) with { Phase = SessionPhase.Match },
            Session("one", 1, 4), Session("two", 2, 4)));
    }

    [Fact]
    public void ASessionFoundTwiceIsShownOnceByItsMostDirectWay()
    {
        SessionItem online = Session("master:7", 2, 4) with { Id = "7", Address = "10.0.0.5:28888" };
        SessionItem saved = Session("saved:x", 2, 4) with { Source = SessionSource.Saved, Address = "10.0.0.5:28888" };
        SessionItem local = Session("lan:x", 2, 4) with { Source = SessionSource.Local, Id = "7", Address = "192.168.0.5:28888" };
        Assert.Equal("lan:x", Keys(default, online, local));
        Assert.Equal("saved:x", Keys(default, online, saved));
        Assert.Equal("master:7", Keys(new SessionFilter(SessionSource.Internet), online, saved, local));
        Assert.Equal("a,b", Keys(default, Session("a", 1, 4), Session("b", 1, 4)));
    }

    [Fact]
    public void FiltersAskForPlacesTheyCanProve()
    {
        SessionItem spies = Session("spy-place", 3, 4, 0, 1, 1), mercs = Session("merc-place", 3, 4, 0, 0, 1), unknown = Session("unknown", 3, 4);
        SessionItem full = Session("full", 4, 4, 0, 0, 1, 1) with { Block = JoinBlock.Full }, locked = Session("locked", 2, 4, 0, 1) with { Password = true };
        SessionItem[] all = [spies, mercs, unknown, full, locked];
        Assert.Equal("spy-place,locked", Keys(new SessionFilter(SpyPlace: true), all));
        Assert.Equal("merc-place,locked", Keys(new SessionFilter(MercPlace: true), all));
        Assert.DoesNotContain("full", Keys(new SessionFilter(HideFull: true), all));
        Assert.DoesNotContain("locked", Keys(new SessionFilter(NoPassword: true), all));
        Assert.False(default(SessionFilter).Any);
        Assert.True(new SessionFilter(HideFull: true).Any);
    }

    [Fact]
    public void TheLargeButtonNamesASideOnlyWhenOneIsLeft()
    {
        Assert.Equal(SessionAction.JoinMercs, SessionBoard.Action(Session("a", 3, 4, 0, 0, 1)));
        Assert.Equal(SessionAction.JoinSpies, SessionBoard.Action(Session("a", 3, 4, 0, 1, 1)));
        Assert.Equal(SessionAction.Join, SessionBoard.Action(Session("a", 2, 4, 0, 1)));
        Assert.Equal(SessionAction.Join, SessionBoard.Action(Session("round", 3, 4, 0, 0, 1) with { Phase = SessionPhase.Match }));
        // Two bots hold places: they are listed, not counted.
        Assert.Equal(SessionAction.Join, SessionBoard.Action(Session("bots", 1, 4, 0, 0, 1)));
        Assert.Equal(SessionAction.Watch, SessionBoard.Action(Session("full", 4, 4) with { Block = JoinBlock.Full }));
        Assert.Equal(SessionAction.SignIn, SessionBoard.Action(Session("a", 1, 4) with { Block = JoinBlock.SignIn }));
        Assert.Equal(SessionAction.GetMaps, SessionBoard.Action(Session("a", 1, 4) with { Block = JoinBlock.MissingMap }));
        Assert.Equal(SessionAction.None, SessionBoard.Action(Session("a", 1, 4) with { Block = JoinBlock.OtherBuild }));
    }
}
