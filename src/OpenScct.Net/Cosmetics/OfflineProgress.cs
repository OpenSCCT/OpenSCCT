using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core.Engine;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;

namespace OpenScct.Net.Cosmetics;

/// <summary>
/// The progress kept on this PC (docs/PLAYER-STATS.md "Offline progress"): the rounds that belong to no account, what
/// they earned, and the cosmetics the player unlocked for himself. It follows the master's rules for a counted round.
/// Nothing in it is ever sent to a master: a server on a master takes unlocks from the signed ticket only.
/// </summary>
public sealed class OfflineProgress
{
    public const int CurrentVersion = 1;

    /// <summary>Counted round ids kept, so a round saved twice counts once.</summary>
    public const int RememberedRounds = 1000;

    public int Version { get; set; } = CurrentVersion;

    public AccountStats Stats { get; set; } = new();

    public Dictionary<string, int> Feats { get; set; } = new(StringComparer.Ordinal);

    public List<MapCareerStats> Maps { get; set; } = [];

    /// <summary>Achievement ids and when each was earned.</summary>
    public Dictionary<string, DateTimeOffset> Earned { get; set; } = new(StringComparer.Ordinal);

    public int Prestige { get; set; }

    public int Xp { get; set; }

    public int BestLevel { get; set; } = 1;

    public long TotalXp { get; set; }

    public XpAward? LastAward { get; set; }

    /// <summary>The last nine rounds, newest first: W or L.</summary>
    public List<string> Recent { get; set; } = [];

    public List<string> Rounds { get; set; } = [];

    /// <summary>Cosmetics the player unlocked without the challenge. Offline only, and never shown as earned.</summary>
    public List<string> FreeUnlocks { get; set; } = [];

    /// <summary>The spy and merc cosmetics worn in offline sessions (catalogue ids).</summary>
    public string[] Spy { get; set; } = [];

    public string[] Merc { get; set; } = [];

    /// <summary>The match history from before this record existed was looked through. Stays true after a reset.</summary>
    public bool HistoryImported { get; set; }

    public PlayerRank Rank => PlayerRank.FromXp(Prestige, Xp);

    /// <summary>
    /// Whether a round belongs here: the session was linked to no master, or the player was signed in to no account
    /// of it. Every round counts either here or for the account, never for both.
    /// </summary>
    public static bool IsOffline(ArchivedScoreboard entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return string.IsNullOrEmpty(entry.Master) || (entry.AccountId == 0 && entry.FetchedAccounts.Count == 0);
    }

    /// <summary>Counts a finished offline round for the local player. False when it does not count or already did.</summary>
    public bool Count(ArchivedScoreboard entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        RoundScoreboard board = entry.Scoreboard;
        if (!entry.PlayedLocally || entry.LeftEarly || !IsOffline(entry) || !board.Completed || board.Practice || board.Partial ||
            !Guid.TryParse(board.RoundId, out Guid id) || Rounds.Contains(id.ToString("N")))
        {
            return false;
        }

        ResultsReport report = PersonalRounds.ReportOf(board, entry.LocalParticipantId, accountId: 0);
        if (!PersonalRounds.Counts(report))
        {
            return false;
        }

        Rounds.Add(id.ToString("N"));
        if (Rounds.Count > RememberedRounds)
        {
            Rounds.RemoveRange(0, Rounds.Count - RememberedRounds);
        }

        Apply(report.Rows.First(r => r.AccountId.HasValue), report, board.EndedUtc ?? board.StartedUtc);
        return true;
    }

    /// <summary>AccountStore.ApplyResults for one player; OfflineProgressTests keeps the two alike.</summary>
    private void Apply(ResultsReportRow row, ResultsReport report, DateTimeOffset when)
    {
        bool won = row.Team == report.WinningTeam;
        RoleRoundStats Role(RoleRoundStats? before) =>
            new() { Matches = (before?.Matches ?? 0) + 1, Wins = (before?.Wins ?? 0) + (won ? 1 : 0) };
        Stats = Stats with
        {
            Matches = Stats.Matches + 1,
            SpyWins = Stats.SpyWins + (won && row.Team == 0 ? 1 : 0),
            MercWins = Stats.MercWins + (won && row.Team == 1 ? 1 : 0),
            Losses = Stats.Losses + (won ? 0 : 1),
            Kills = Stats.Kills + Math.Clamp(row.Kills, 0, 1000),
            Deaths = Stats.Deaths + Math.Clamp(row.Deaths, 0, 1000),
            SpyRounds = row.Team == 0 ? Role(Stats.SpyRounds) : Stats.SpyRounds,
            MercRounds = row.Team == 1 ? Role(Stats.MercRounds) : Stats.MercRounds,
        };
        foreach ((string feat, int value) in row.Feats)
        {
            if (value > 0 && Array.IndexOf(FeatKeys.All, feat) >= 0)
            {
                Feats[feat] = Feats.GetValueOrDefault(feat) +
                    Math.Min(value, CareerStatCounters.RoundLimit(feat, CareerStatCounters.MaxFeatPerRound));
            }
        }

        if (Pacifist.After(Feats.GetValueOrDefault(FeatKeys.SpyPacifistStreak), row, report) is { } streak)
        {
            Feats[FeatKeys.SpyPacifistStreak] = streak;
        }

        if (won && CosmeticCatalog.BaseMap(report.Map) is { } map)
        {
            int at = Maps.FindIndex(m => m.Map == map);
            MapCareerStats before = at >= 0 ? Maps[at] : new MapCareerStats { Map = map };
            MapCareerStats after = before with
            {
                SpyWins = before.SpyWins + (row.Team == 0 ? 1 : 0), MercWins = before.MercWins + (row.Team == 1 ? 1 : 0),
            };
            if (at >= 0)
            {
                Maps[at] = after;
            }
            else
            {
                Maps.Add(after);
            }
        }

        PlayerRank rankBefore = Rank;
        var titlesBefore = Titles().ToHashSet(StringComparer.Ordinal);
        AccountProgress progress = Progress();
        int achievementXp = 0;
        foreach (Achievement a in Achievements.All)
        {
            if (!progress.Earned.Contains(a.Id) && a.Earned(progress, row, report))
            {
                progress.Earned.Add(a.Id);
                Earned[a.Id] = when;
                achievementXp += Progression.XpOf(a);
            }
        }

        RoundXp round = Progression.ForRound(row, report);
        int total = round.Total + achievementXp;
        Xp = Math.Min(Xp + total, PlayerRank.CapXp);
        TotalXp += total;
        PlayerRank rankAfter = Rank;
        BestLevel = Math.Max(BestLevel, rankAfter.Level);
        LastAward = new XpAward
        {
            When = when, Map = report.Map, Score = round.Score, Finish = round.Finish, Win = round.Win, Objectives = round.Objectives,
            Achievements = achievementXp, Total = total, LevelBefore = rankBefore.Level, LevelAfter = rankAfter.Level,
            Prestige = rankAfter.Prestige, NewTitles = Titles().Where(t => !titlesBefore.Contains(t)).ToList(),
        };
        Recent.Insert(0, won ? "W" : "L");
        if (Recent.Count > 9)
        {
            Recent.RemoveRange(9, Recent.Count - 9);
        }
    }

    /// <summary>
    /// Fills in the pacifist streak of a record from before it was kept, from the match history. Only the counted rounds are
    /// used, in the order they counted. One that is no longer in the history might hold a kill, so it starts the streak again.
    /// The achievement itself comes with the next counted round. True when the record changed.
    /// </summary>
    public bool RecountPacifist(Func<IEnumerable<ArchivedScoreboard>> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (Rounds.Count == 0 || Feats.ContainsKey(FeatKeys.SpyPacifistStreak))
        {
            return false;
        }

        var byId = new Dictionary<string, ArchivedScoreboard>(StringComparer.Ordinal);
        foreach (ArchivedScoreboard entry in history())
        {
            if (Guid.TryParse(entry.Scoreboard.RoundId, out Guid id))
            {
                byId[id.ToString("N")] = entry;
            }
        }

        int streak = 0;
        foreach (string id in Rounds)
        {
            if (!byId.TryGetValue(id, out ArchivedScoreboard? entry))
            {
                streak = streak >= Pacifist.Target ? streak : 0;
                continue;
            }

            ResultsReport report = PersonalRounds.ReportOf(entry.Scoreboard, entry.LocalParticipantId, accountId: 0);
            if (report.Rows.FirstOrDefault(r => r.AccountId.HasValue) is { } row)
            {
                streak = Pacifist.After(streak, row, report) ?? streak;
            }
        }

        Feats[FeatKeys.SpyPacifistStreak] = streak;
        return true;
    }

    private AccountProgress Progress() => new()
    {
        Stats = Stats, Feats = Feats, Earned = new HashSet<string>(Earned.Keys, StringComparer.Ordinal),
        MapWins = Maps.SelectMany(m => new[] { (Key: (m.Map, 0), Wins: m.SpyWins), (Key: (m.Map, 1), Wins: m.MercWins) })
            .ToDictionary(m => m.Key, m => m.Wins),
    };

    private List<string> Titles() =>
        TitleCatalog.Unlocked(Prestige, Rank.Level, BestLevel, Earned.Keys).Select(t => t.Id).ToList();

    /// <summary>Moves a level 55 record to the next prestige, as the account's own does.</summary>
    public bool EnterPrestige()
    {
        if (!Rank.CanPrestige)
        {
            return false;
        }

        Prestige++;
        Xp = 0;
        LastAward = null;
        return true;
    }

    /// <summary>What the offline rounds unlocked: achievement rewards, and the level finishes of the retired pistols so a saved look keeps them.</summary>
    public IReadOnlyList<string> EarnedUnlocks()
    {
        var ids = new List<string>(Achievements.Unlocked(Earned.Keys));
        int level = Rank.Level;
        foreach (RetiredSidearm pistol in RetiredSidearms.All)
        {
            if (level >= pistol.Level + 5)
            {
                ids.Add($"merc.{pistol.Id}.night_ops");
            }

            if (level >= pistol.Level + 10)
            {
                ids.Add($"merc.{pistol.Id}.cryo");
            }
        }

        ids.AddRange(Progression.RankRewards(Rank));
        return ids.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Everything that may be worn offline: earned here, or unlocked without the challenge.</summary>
    public IReadOnlyList<string> Unlocked() =>
        EarnedUnlocks().Concat(FreeUnlocks.Where(i => CosmeticCatalog.Find(i) is not null)).Distinct(StringComparer.Ordinal).ToList();

    public bool Unlock(string item)
    {
        if (CosmeticCatalog.Find(item) is not { Free: false } known || Unlocked().Contains(known.BaseId, StringComparer.Ordinal))
        {
            return false;
        }

        FreeUnlocks.Add(known.BaseId);
        return true;
    }

    /// <summary>Unlocks every cosmetic; returns how many were still locked.</summary>
    public int UnlockAll()
    {
        var open = Unlocked().ToHashSet(StringComparer.Ordinal);
        var locked = CosmeticCatalog.All.Select(i => i.Id).Where(id => !open.Contains(id)).ToList();
        FreeUnlocks.AddRange(locked);
        return locked.Count;
    }

    /// <summary>The offline look of a side, with only what is unlocked here.</summary>
    public CosmeticLook Look(CosmeticSide side) =>
        CosmeticLook.FromIds(side, side == CosmeticSide.Spy ? Spy : Merc).Validate(side, CosmeticUnlocks.Of(Unlocked()));

    public void Wear(CosmeticSide side, CosmeticLook look)
    {
        look = look.Validate(side, CosmeticUnlocks.Of(Unlocked()));
        string[] ids = CosmeticCatalog.SlotsOf(side).Select(s => look[s]?.Id).OfType<string>().ToArray();
        if (side == CosmeticSide.Spy)
        {
            Spy = ids;
        }
        else
        {
            Merc = ids;
        }
    }

    /// <summary>
    /// Fills a new record from what this PC already holds: the offline rounds of the match history, oldest first, and
    /// the look worn until now. Worn items stay open even when an account earned them. Runs once; returns the rounds counted.
    /// </summary>
    public int ImportHistory(IEnumerable<ArchivedScoreboard> history, IEnumerable<string> wornSpy, IEnumerable<string> wornMerc)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (HistoryImported)
        {
            return 0;
        }

        HistoryImported = true;
        int counted = history.OrderBy(e => e.Scoreboard.EndedUtc ?? e.Scoreboard.StartedUtc).Count(Count);
        foreach ((CosmeticSide side, IEnumerable<string> worn) in new[] { (CosmeticSide.Spy, wornSpy), (CosmeticSide.Merc, wornMerc) })
        {
            string[] ids = worn.Where(i => CosmeticCatalog.Find(i)?.Side == side).ToArray();
            foreach (string id in ids)
            {
                Unlock(id);
            }

            Wear(side, CosmeticLook.FromIds(side, ids));
        }

        return counted;
    }

    /// <summary>The record in the shape the stats, achievements and Armoury pages show for an account.</summary>
    public AccountInfo ToAccount(string name)
    {
        AccountProgress progress = Progress();
        PlayerRank rank = Rank;
        return new AccountInfo
        {
            Name = name, Stats = Stats, RecentResults = Recent.ToArray(), Unlocked = Unlocked(),
            Career = new CareerStats
            {
                Feats = new Dictionary<string, int>(Feats), Maps = Maps.OrderBy(m => m.Map, StringComparer.Ordinal).ToArray(),
            },
            Progress = new ProgressInfo
            {
                Prestige = rank.Prestige, Level = rank.Level, Xp = Xp, TotalXp = TotalXp, BestLevel = Math.Max(BestLevel, rank.Level),
                Titles = Titles(), LastAward = LastAward,
            },
            Achievements = Achievements.All.Select(a =>
            {
                bool done = Earned.TryGetValue(a.Id, out DateTimeOffset at);
                (int current, int target) = a.Goal(progress);
                return new AchievementInfo
                {
                    Id = a.Id, Title = a.Title, Description = a.Description, Earned = done ? at : null, Category = a.Category.ToString(),
                    Current = done ? target : Math.Min(current, target), Target = target, Rewards = a.Rewards,
                };
            }).ToArray(),
        };
    }
}
