using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core.Engine;
using OpenScct.Master;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>The Pacifist streak, the same in an account and in the offline record.</summary>
public sealed class PacifistTests
{
    private const string Id = "spy_pacifist", Light = "spy.light.white";

    private static ArchivedScoreboard Round(int team = 0, int kills = 0, int score = 5, string? feat = null, int mode = 5, bool practice = false)
    {
        DateTimeOffset end = DateTimeOffset.UtcNow;
        return new ArchivedScoreboard
        {
            LocalParticipantId = 1, PlayedLocally = true, Master = "",
            Scoreboard = new RoundScoreboard
            {
                RoundId = Guid.NewGuid().ToString("N"), Map = "SteeE", Mode = mode, Winner = 1, Completed = true, Practice = practice,
                StartedUtc = end.AddSeconds(-90), EndedUtc = end, ElapsedSeconds = 90, AsOfSeconds = 90,
                Rows =
                [
                    new ScoreboardPlayer
                    {
                        ParticipantId = 1, Name = "Player", Team = team, Score = score, Kills = kills,
                        Stats = feat is null ? new Dictionary<string, int>() : new Dictionary<string, int> { [feat] = 1 },
                    },
                    new ScoreboardPlayer { ParticipantId = 2, Name = "Bot", Team = 1 - team, Bot = true, Stats = new Dictionary<string, int>() },
                ],
            },
        };
    }

    [Fact]
    public void Five_spy_matches_in_a_row_without_a_kill_give_the_white_light_online_and_offline()
    {
        using var store = AccountStore.Open(":memory:");
        long id = store.GetOrCreate("pacifist").Id;
        var offline = new OfflineProgress();
        void Play(ArchivedScoreboard round, int streak)
        {
            Assert.True(offline.Count(round));
            store.ApplyResults(PersonalRounds.ReportOf(round.Scoreboard, 1, id), "test");
            Assert.Equal(streak, offline.Feats.GetValueOrDefault(FeatKeys.SpyPacifistStreak));
            Assert.Equal(streak, store.Progress(id).Feat(FeatKeys.SpyPacifistStreak));
        }

        Play(Round(), 1);
        Play(Round(feat: FeatKeys.SpyStickyKos), 2);
        Play(Round(feat: FeatKeys.SpyGrabKos), 3);
        Play(Round(team: 1, kills: 9), 3); // As a merc: left alone.
        Play(Round(mode: 7, kills: 2), 3); // Both sides are mercs.
        Play(Round(score: 0), 3); // Did nothing.
        Play(Round(score: 0, feat: FeatKeys.SpyObjectives), 4);
        Play(Round(kills: 1), 0);
        Play(Round(), 1);
        Play(Round(feat: FeatKeys.SpyMineKills), 0);
        Play(Round(feat: FeatKeys.SpyPacifistStreak), 1); // Sent by a server: not added.
        Assert.False(offline.Count(Round(practice: true)));
        for (int n = 2; n < Pacifist.Target; n++) Play(Round(), n);
        Assert.False(offline.Earned.ContainsKey(Id) || store.Earned(id).ContainsKey(Id));
        Assert.DoesNotContain(Light, store.Unlocked(id));
        AchievementInfo shown = offline.ToAccount("Player").Achievements.Single(a => a.Id == Id);
        Assert.Equal((4, 5), (shown.Current, shown.Target));

        Play(Round(), 5);
        Assert.True(offline.Earned.ContainsKey(Id) && store.Earned(id).ContainsKey(Id));
        Assert.Contains(Light, store.Unlocked(id));
        Assert.Contains(Light, offline.EarnedUnlocks());
        Play(Round(kills: 3), 5); // Earned is earned.
    }

    [Fact]
    public void An_offline_record_from_before_takes_the_streak_from_its_counted_rounds()
    {
        ArchivedScoreboard[] rounds = [Round(kills: 1), Round(), Round(team: 1, kills: 4), Round()];
        OfflineProgress Old(params ArchivedScoreboard[] counted) => new() { Rounds = counted.Select(r => r.Scoreboard.RoundId).ToList() };

        OfflineProgress old = Old(rounds);
        Assert.True(old.RecountPacifist(() => rounds.Append(Round(kills: 1)).Reverse()));
        Assert.Equal(2, old.Feats[FeatKeys.SpyPacifistStreak]);
        Assert.False(old.RecountPacifist(() => throw new InvalidOperationException()));

        // A round missing from the history could hold a kill.
        OfflineProgress gap = Old(rounds);
        gap.RecountPacifist(() => rounds.Where(r => r != rounds[2]));
        Assert.Equal(1, gap.Feats[FeatKeys.SpyPacifistStreak]);

        // Enough before a later kill: the next counted round gives it.
        ArchivedScoreboard[] done = [.. Enumerable.Range(0, 5).Select(_ => Round()), Round(kills: 1)];
        OfflineProgress ready = Old(done);
        ready.RecountPacifist(() => done);
        Assert.True(ready.Count(Round(team: 1)));
        Assert.True(ready.Earned.ContainsKey(Id));
        Assert.False(new OfflineProgress().RecountPacifist(() => throw new InvalidOperationException()));
    }
}
