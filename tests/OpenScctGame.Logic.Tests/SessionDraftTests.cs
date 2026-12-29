using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Server.Online;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

/// <summary>The words and small rules of the "In the light" Create a session page.</summary>
public sealed class SessionDraftTests
{
    private static CreateSessionModel Page()
    {
        var s = new USMapSettings();
        s.Modes.Add(new FGameModeInfo { GameModeId = EGameMode.GM_Multi, TimeLimit = 10, SpiesLives = 4, SentriesLives = 3, RespawnTime = 10 });
        s.Modes.Add(new FGameModeInfo { GameModeId = EGameMode.GM_DiskHunt, TimeLimit = 10, ScoreLimit = 10, SpiesLives = 4, SentriesLives = 3, RespawnTime = 10, Handicap = 20, NumDisksMax = 30 });
        var maps = new List<(string, string)> { ("AquaE", "Aquarius") };
        return new CreateSessionModel(maps, _ => s, LobbySetup.ForMap("AquaE", EGameMode.GM_Multi, s, 4));
    }

    [Fact]
    public void ASavedSetupOpensOnTheAccessItHad()
    {
        Assert.Equal(SessionAccess.Everyone, SessionDraft.AccessOf(offline: false, ""));
        Assert.Equal(SessionAccess.Password, SessionDraft.AccessOf(offline: false, "x"));
        Assert.Equal(SessionAccess.Offline, SessionDraft.AccessOf(offline: true, "x"));
    }

    [Fact]
    public void ANewSessionStartsWithPracticeAndTheAlternateRulesOff()
    {
        LobbySetup last = Page().Setup with { TimeLimit = 7, Practice = true, Alternate = AlternateRules.Default with { On = true, ExtraHackSeconds = 12 } };
        LobbySetup next = SessionDraft.StartFrom(LobbySetup.FromOptions(last.ToOptions()));
        Assert.False(next.Practice);
        Assert.False(next.Alternate.On);
        Assert.Equal((7, 12), (next.TimeLimit, next.Alternate.ExtraHackSeconds));
    }

    [Fact]
    public void ATypedPasswordIsNotUsedWhileEveryoneMayJoin()
    {
        Assert.Equal("", SessionDraft.PasswordFor(SessionAccess.Everyone, "x"));
        Assert.Equal("x", SessionDraft.PasswordFor(SessionAccess.Password, "x"));
        Assert.Equal("x", SessionDraft.PasswordFor(SessionAccess.Offline, "x"));
    }

    [Fact]
    public void OnlyAListedSessionOnAServerIsCalledListed()
    {
        Assert.StartsWith("Listed", SessionDraft.AccessHint(SessionAccess.Everyone, server: true, listed: true));
        Assert.StartsWith("Not listed", SessionDraft.AccessHint(SessionAccess.Password, server: true, listed: false));
        Assert.StartsWith("No session server", SessionDraft.AccessHint(SessionAccess.Everyone, server: false, listed: true));
        Assert.StartsWith("Not online", SessionDraft.AccessHint(SessionAccess.Offline, server: true, listed: true));
    }

    [Fact]
    public void TheSummaryNamesTheMapTheTimeAndTheBots()
    {
        CreateSessionModel page = Page();
        Assert.Equal("Story on Aquarius, up to 4 players, 10 minutes. Empty player slots stay open.", SessionDraft.Summary(page, "Aquarius"));
        page.Load(page.Setup with { TimeLimit = 0, Bots = BotFill.Custom, SpyBots = 1, MercBots = 0 });
        Assert.Equal("Story on Aquarius, up to 4 players, no time limit. 1 spy bot and no mercenary bots.", SessionDraft.Summary(page, "Aquarius"));
        page.SelectMode(EGameMode.GM_MercDeathMatch);
        page.Load(page.Setup with { Bots = BotFill.PerSide, BotsPerSide = 2 });
        Assert.EndsWith("4 mercenary bots.", SessionDraft.Summary(page, "Aquarius"));
    }

    [Fact]
    public void MapDefaultsTakesTheRulesBackAndLeavesPlayersTimeAndBots()
    {
        CreateSessionModel page = Page();
        Assert.Equal("Map defaults", SessionDraft.RulesNote(page));
        page.SetNumber(SessionRow.TimeLimit, 15);
        page.SetNumber(SessionRow.MaxPlayers, 8);
        page.Load(page.Setup with { Bots = BotFill.Fill });
        Assert.Equal("Map defaults", SessionDraft.RulesNote(page));
        page.SetNumber(SessionRow.SpyLives, 9);
        page.SetNumber(SessionRow.GamesInARow, 3);
        page.SetChecked(SessionRow.Revenge, true);
        page.SetChecked(SessionRow.Alternate, true);
        // Revenge hides the games in a row, which are not counted then.
        Assert.Equal("3 changed", SessionDraft.RulesNote(page));
        page.ResetToMap();
        Assert.Equal("Map defaults", SessionDraft.RulesNote(page));
        Assert.Equal((15, 8, BotFill.Fill, 4, 1), (page.Setup.TimeLimit, page.Setup.MaxPlayers, page.Setup.Bots, page.Setup.SpyLives, page.Setup.GamesInARow));
        page.SetChecked(SessionRow.Revenge, true);
        page.SetChecked(SessionRow.Revenge, false);
        Assert.Equal(1, page.Setup.GamesInARow);
    }

    [Fact]
    public void AnotherModeStartsFromItsOwnRules()
    {
        CreateSessionModel page = Page();
        page.SelectMode(EGameMode.GM_DiskHunt);
        Assert.Equal("Map defaults", SessionDraft.RulesNote(page));
        page.SetNumber(SessionRow.DisksToTake, 3);
        Assert.Equal("1 changed", SessionDraft.RulesNote(page));
    }
}
