using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenScct.Core.Engine;
using OpenScct.Master;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;
using Xunit;

namespace OpenScct.Integration.Tests.Online;

/// <summary>The progress kept on this PC (docs/PLAYER-STATS.md "Offline progress").</summary>
public sealed class OfflineProgressTests
{
    private const string Master = "https://master.test";

    private static ArchivedScoreboard Round(int team = 1, int winner = 1, string? master = null, long account = 0, string map = "SteeE",
        int score = 40, int kills = 30, Dictionary<string, int>? feats = null, DateTimeOffset? ended = null)
    {
        DateTimeOffset end = ended ?? DateTimeOffset.UtcNow;
        return new ArchivedScoreboard
        {
            LocalParticipantId = 1, PlayedLocally = true, Master = master ?? "", AccountId = account,
            Scoreboard = new RoundScoreboard
            {
                RoundId = Guid.NewGuid().ToString("N"), Map = map, Mode = 5, Winner = winner, Reason = 0, Completed = true, Master = master,
                StartedUtc = end.AddSeconds(-90), EndedUtc = end, ElapsedSeconds = 90, AsOfSeconds = 90,
                Rows =
                [
                    new ScoreboardPlayer { ParticipantId = 1, Name = "Player", Team = team, Score = score, Kills = kills, Deaths = 2, Stats = feats ?? [] },
                    new ScoreboardPlayer { ParticipantId = 2, Name = "Bot", Team = 1 - team, Bot = true, Stats = new Dictionary<string, int>() },
                ],
            },
        };
    }

    [Fact]
    public void Offline_rounds_earn_what_the_master_would_give()
    {
        using var store = AccountStore.Open(":memory:");
        long id = store.GetOrCreate("parity").Id;
        var offline = new OfflineProgress();
        string gun = FeatKeys.GunKills("ar");
        for (int n = 0; n < 60; n++)
        {
            ArchivedScoreboard round = Round(team: n % 3 == 0 ? 0 : 1, winner: n % 4 == 0 ? 0 : 1, map: n % 2 == 0 ? "SteeE" : "TestBox",
                feats: new Dictionary<string, int> { [gun] = 30, [FeatKeys.SpyObjectives] = 2, [FeatKeys.MercHeadshots] = 5000, ["not.a.feat"] = 9 });
            Assert.True(offline.Count(round));
            store.ApplyResults(PersonalRounds.ReportOf(round.Scoreboard, 1, id), "test");
        }

        AccountInfo mine = offline.ToAccount("Player");
        Assert.Equal(JsonSerializer.Serialize(store.Progress(id).Stats), JsonSerializer.Serialize(mine.Stats));
        Assert.Equal(store.Progress(id).Feats.OrderBy(f => f.Key), mine.Career!.Feats.OrderBy(f => f.Key));
        Assert.Equal(store.Earned(id).Keys.Order(), offline.Earned.Keys.Order());
        Assert.NotEmpty(offline.Earned);
        Assert.Equal(store.Unlocked(id).Order(), mine.Unlocked.Order());
        ProgressInfo online = store.ProgressInfo(id), local = mine.Progress!;
        Assert.Equal((online.Level, online.Xp, online.TotalXp, online.BestLevel), (local.Level, local.Xp, local.TotalXp, local.BestLevel));
        Assert.Equal(online.Titles, local.Titles);
        Assert.Equal(online.LastAward! with { When = default, NewTitles = [] }, local.LastAward! with { When = default, NewTitles = [] });
        foreach (MapCareerStats map in mine.Career.Maps)
        {
            Assert.Equal((store.Progress(id).MapWin(map.Map, 0), store.Progress(id).MapWin(map.Map, 1)), (map.SpyWins, map.MercWins));
        }
    }

    [Fact]
    public void Only_finished_rounds_that_belong_to_no_account_count_once()
    {
        var offline = new OfflineProgress();
        ArchivedScoreboard good = Round();
        Assert.True(offline.Count(good));
        Assert.False(offline.Count(good));
        Assert.False(offline.Count(Round(master: Master, account: 7)));
        Assert.False(offline.Count(Round(master: Master) with { FetchedAccounts = [7] }));
        Assert.False(offline.Count(Round() with { LeftEarly = true }));
        Assert.False(offline.Count(Round() with { PlayedLocally = false }));
        Assert.False(offline.Count(Round() with { LocalParticipantId = 9 }));
        foreach (Func<RoundScoreboard, RoundScoreboard> spoil in new Func<RoundScoreboard, RoundScoreboard>[]
        {
            b => b with { Practice = true }, b => b with { Partial = true }, b => b with { Completed = false }, b => b with { Winner = 255 },
            b => b with { Rows = [b.Rows[0]] }, b => b with { RoundId = "x" },
        })
        {
            ArchivedScoreboard round = Round();
            Assert.False(offline.Count(round with { Scoreboard = spoil(round.Scoreboard) }));
        }

        // A guest on a server with a master: no account can get the round, so it stays on this PC.
        Assert.True(offline.Count(Round(master: Master)));
        Assert.Equal(2, offline.Stats.Matches);
    }

    [Fact]
    public void Free_unlocks_are_worn_offline_but_never_count_as_earned()
    {
        var offline = new OfflineProgress();
        CosmeticItem item = CosmeticCatalog.For(CosmeticSide.Spy, CosmeticSlot.Body).First();
        CosmeticLook look = CosmeticLook.Default.With(CosmeticSlot.Body, item);
        offline.Wear(CosmeticSide.Spy, look);
        Assert.True(offline.Look(CosmeticSide.Spy).IsDefault);
        Assert.True(offline.Unlock(item.Id));
        Assert.False(offline.Unlock(item.Id));
        Assert.False(offline.Unlock("spy.nothing"));
        offline.Wear(CosmeticSide.Spy, look);
        Assert.Equal(look, offline.Look(CosmeticSide.Spy));
        Assert.Equal(CosmeticCatalog.All.Count - 1, offline.UnlockAll());
        Assert.Equal(CosmeticCatalog.All.Count, offline.Unlocked().Count);
        Assert.Empty(offline.EarnedUnlocks());
        Assert.All(offline.ToAccount("Player").Achievements, a => Assert.Null(a.Earned));
        Assert.Equal(0, offline.TotalXp);
    }

    [Fact]
    public void Existing_offline_history_and_the_worn_look_move_in_once()
    {
        var offline = new OfflineProgress();
        CosmeticItem item = CosmeticCatalog.For(CosmeticSide.Merc, CosmeticSlot.Body).First();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        ArchivedScoreboard[] history =
        [
            Round(ended: now, winner: 0), Round(ended: now.AddDays(-1)), Round(master: Master, account: 7),
        ];
        Assert.Equal(2, offline.ImportHistory(history, [], [item.Id, "merc.gone"]));
        Assert.Equal(["L", "W"], offline.Recent);
        Assert.Same(item, offline.Look(CosmeticSide.Merc)[CosmeticSlot.Body]);
        Assert.Equal(0, offline.ImportHistory([Round()], [], []));
        Assert.Equal(2, offline.Stats.Matches);
    }

    [Fact]
    public void A_reset_keeps_a_backup_and_does_not_bring_the_history_back()
    {
        string folder = Directory.CreateTempSubdirectory("offline-progress").FullName;
        try
        {
            var file = new OfflineProgressFile(Path.Combine(folder, "offline-progress.json"));
            Assert.Null(file.Load(out string? problem));
            Assert.Null(problem);
            var record = new OfflineProgress();
            ArchivedScoreboard round = Round();
            record.ImportHistory([round], [], []);
            record.UnlockAll();
            file.Save(record);
            OfflineProgress loaded = file.Load(out problem)!;
            Assert.Equal(JsonSerializer.Serialize(record), JsonSerializer.Serialize(loaded));

            byte[] saved = File.ReadAllBytes(file.FilePath);
            Assert.StartsWith("{" + Environment.NewLine + "  \"version\": 1,", System.Text.Encoding.UTF8.GetString(saved), StringComparison.Ordinal);
            file.Save(loaded);
            Assert.Equal(saved, File.ReadAllBytes(file.FilePath));

            OfflineProgress fresh = file.Reset(loaded);
            Assert.Equal((0, 0L, 0), (fresh.Stats.Matches, fresh.TotalXp, fresh.Unlocked().Count));
            Assert.Equal(0, fresh.ImportHistory([round], [], []));
            string backup = Assert.Single(Directory.GetFiles(folder, "*before-reset*"));
            Assert.Equal(1, new OfflineProgressFile(backup).Load(out _)!.Stats.Matches);

            File.WriteAllText(file.FilePath, "{ \"version\": 1, \"stats\": ");
            Assert.Null(file.Load(out problem));
            Assert.Contains("unreadable", problem, StringComparison.Ordinal);
            Assert.Single(Directory.GetFiles(folder, "*unreadable*"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
