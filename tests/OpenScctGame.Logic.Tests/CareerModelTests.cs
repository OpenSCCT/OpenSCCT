using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using OpenScctGame.UI;
using Xunit;

namespace OpenScctGame.Logic.Tests;

public class CareerModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);

    private static ArchivedScoreboard Round(int team, int winner, long account, int hoursAgo = 1) => new()
    {
        Master = account > 0 ? "https://master.example/" : string.Empty,
        AccountId = account,
        PlayedLocally = true,
        LocalParticipantId = 7,
        Scoreboard = new RoundScoreboard
        {
            RoundId = Guid.NewGuid().ToString("N"), Map = "Stee", Winner = winner, Completed = true, StartedUtc = Now.AddHours(-hoursAgo),
            Rows = [new ScoreboardPlayer { ParticipantId = 7, Team = team }],
        },
    };

    [Fact]
    public void OnlineAndOfflineMatchesStayApart()
    {
        ArchivedScoreboard[] archive = [Round(0, 0, 5), Round(1, 0, 0), Round(1, 1, 9)];
        CareerMatch online = Assert.Single(CareerModel.Matches(archive, [], false, "https://master.example", 5, 4));
        Assert.Equal((0, "Won"), (online.Team, online.Outcome));
        CareerMatch offline = Assert.Single(CareerModel.Matches(archive, [], true, "https://master.example", 5, 4));
        Assert.Equal((1, "Lost"), (offline.Team, offline.Outcome));
    }

    [Fact]
    public void AMatchInBothHistoriesShowsOnceAndAnUnknownSideIsNotGuessed()
    {
        ArchivedScoreboard own = Round(0, 0, 5);
        MatchHistoryEntry[] history =
        [
            new() { Id = 1, RoundId = own.Scoreboard.RoundId, Map = "Stee", Ended = Now },
            new() { Id = 2, RoundId = Guid.NewGuid().ToString("N"), Map = "Aqua", Winner = 1, Ended = Now.AddDays(-1) },
        ];
        IReadOnlyList<CareerMatch> found = CareerModel.Matches([own], history, false, "https://master.example", 5, 4);
        Assert.Equal(["Won", "Mercs won"], found.Select(m => m.Outcome));
        Assert.Null(found[1].Team);
    }

    [Fact]
    public void TheNearestUnlockComesFirstAndWhatCannotBeWornIsLeftOut()
    {
        Achievement[] some = [.. Achievements.All.Where(a => a.Rewards.Count > 0).Take(3)];
        var account = new AccountInfo
        {
            Achievements =
            [
                new() { Id = some[0].Id, Current = 5, Target = 10 },
                new() { Id = some[1].Id, Current = 9, Target = 10 },
                new() { Id = some[2].Id, Current = 10, Target = 10, Earned = Now },
            ],
        };
        Assert.Equal([some[1].Id, some[0].Id], CareerModel.Closest(account, _ => true, 3).Select(u => u.Achievement.Id));
        Assert.Empty(CareerModel.Closest(account, _ => false, 3));
    }

    [Fact]
    public void AnAchievementForAGunNeedsTheGun()
    {
        Achievement some = Achievements.All.First();
        Assert.True(CareerModel.Earnable(some with { Category = AchievementCategory.Weapons, Rewards = [], Title = "SMG family · 10 kills" }, _ => false));
        Assert.False(CareerModel.Earnable(some with { Category = AchievementCategory.Weapons, Rewards = [], Title = "Blunderbuss · 10 kills" }, _ => true));
        Assert.True(CareerModel.Earnable(some with { Rewards = [], Title = "For the record" }, _ => false));
    }

    [Fact]
    public void EveryCounterIsInOneGroup()
    {
        IReadOnlyList<StatsModel.Row> rows = StatsModel.Build(new AccountInfo { Career = new() { Maps = [new() { Map = "Stee", SpyWins = 1 }] } });
        foreach (string category in StatsModel.Categories)
        {
            var groups = CareerModel.Groups(category, rows);
            Assert.Equal(rows.Count(r => r.Category == category), groups.Sum(g => g.Rows.Count));
            Assert.All(groups, g => Assert.NotEmpty(g.Title));
        }
    }

    [Theory]
    [InlineData(1, 0, false, "Won")]
    [InlineData(1, 1, false, "Lost")]
    [InlineData(-1, 1, false, "Mercs won")]
    [InlineData(9, 0, false, "Spies won")]
    [InlineData(1, 255, false, "Stopped")]
    [InlineData(1, 0, true, "Left early")]
    public void AMatchNamesASideOnlyWhenTheRecordDoes(int own, int winner, bool left, string outcome)
    {
        var record = new ArchivedScoreboard
        {
            LocalParticipantId = own, LeftEarly = left,
            Scoreboard = new RoundScoreboard { Map = "Stee", Winner = winner, Completed = true, Rows = [new() { ParticipantId = 1, Team = 0 }] },
        };
        CareerMatch match = CareerModel.Match(record);
        Assert.Equal(outcome, match.Outcome);
        Assert.Equal(own == 1 ? 0 : null, match.Team);
    }

    [Fact]
    public void DaysReadAsPeopleSayThem()
    {
        DateTimeOffset noon = new(new DateTime(2026, 6, 10, 12, 0, 0, DateTimeKind.Local));
        Assert.Equal("Today", CareerModel.Day(noon.AddHours(-2), noon));
        Assert.Equal("Yesterday", CareerModel.Day(noon.AddDays(-1), noon));
        Assert.Equal("1 Jun", CareerModel.Day(noon.AddDays(-9), noon));
        Assert.Equal("10 Jun 2025", CareerModel.Day(noon.AddYears(-1), noon));
    }
}
