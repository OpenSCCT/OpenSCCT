using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenScct.Net.Cosmetics;
using OpenScct.Net.Discovery;
using OpenScct.Net.Scoreboards;

namespace OpenScctGame.UI;

/// <summary>An achievement on its way: how far it is and what it unlocks.</summary>
public sealed record CareerUnlock(Achievement Achievement, int Current, int Target, IReadOnlyList<CosmeticItem> Rewards);

/// <summary>A played match as the Career page lists it. The side is unknown where only the account's history has it.</summary>
public sealed record CareerMatch(string Map, int Mode, int? Team, string Outcome, DateTimeOffset When, ArchivedScoreboard? Record);

/// <summary>What the "In the light" Career page says (docs/MENUS.md). The numbers come from <see cref="StatsModel"/>.</summary>
public static class CareerModel
{
    /// <summary>The unearned achievements nearest to their goal, nearest first. Those done in a single round have no way to measure.</summary>
    public static IReadOnlyList<CareerUnlock> Closest(AccountInfo account, Func<CosmeticItem, bool> wearable, int most)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(wearable);
        var reported = account.Achievements.GroupBy(a => a.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return
        [
            .. Achievements.All
                .Select(a => (Achievement: a, Progress: reported.GetValueOrDefault(a.Id), Rewards: Rewards(a, wearable)))
                .Where(a => a.Progress is { Earned: null, Target: > 1 } p && p.Current < p.Target && a.Rewards.Count > 0)
                .Select(a => new CareerUnlock(a.Achievement, Math.Max(0, a.Progress!.Current), a.Progress.Target, a.Rewards))
                .OrderByDescending(u => (double)u.Current / u.Target).ThenBy(u => u.Target).Take(most),
        ];
    }

    /// <summary>
    /// Whether it can still be earned. One with looks needs a look that can be worn. One without looks that is named after a
    /// gun ("Compact SMG · Gold mastery") needs that gun: the stats list a gun for a new player only while the game has it.
    /// </summary>
    public static bool Earnable(Achievement achievement, Func<CosmeticItem, bool> wearable)
    {
        ArgumentNullException.ThrowIfNull(achievement);
        if (achievement.Rewards.Count > 0) return Rewards(achievement, wearable).Count > 0;
        int gun = achievement.Title.IndexOf(" · ", StringComparison.Ordinal);
        return gun < 0 || achievement.Category != AchievementCategory.Weapons || Guns.Value.Contains(achievement.Title[..gun]);
    }

    private static readonly Lazy<HashSet<string>> Guns = new(() =>
        [.. Groups("Weapons", StatsModel.Build(new AccountInfo { Career = new CareerStats() })).Select(g => g.Title)]);

    public static IReadOnlyList<CosmeticItem> Rewards(Achievement achievement, Func<CosmeticItem, bool> wearable)
    {
        ArgumentNullException.ThrowIfNull(achievement);
        return [.. achievement.Rewards.Select(CosmeticCatalog.Find).OfType<CosmeticItem>().Where(wearable)];
    }

    /// <summary>"Unlocks Sand for both sides", "Unlocks Digital", "Unlocks Woodland and one more".</summary>
    public static string RewardWords(IReadOnlyList<CosmeticItem> rewards)
    {
        ArgumentNullException.ThrowIfNull(rewards);
        if (rewards.Count == 0) return string.Empty;
        string name = "Unlocks " + rewards[0].Name;
        if (rewards.Count == 1) return name;
        if (rewards.All(r => r.Name == rewards[0].Name)) return rewards.Select(r => r.Side).Distinct().Count() == 2 ? name + " for both sides" : name;
        return name + (rewards.Count == 2 ? " and one more" : string.Create(CultureInfo.InvariantCulture, $" and {rewards.Count - 1} more"));
    }

    /// <summary>The last matches of the shown progress, newest first: the scoreboards of this PC and, online, the account's history.</summary>
    public static IReadOnlyList<CareerMatch> Matches(IEnumerable<ArchivedScoreboard> archive, IEnumerable<MatchHistoryEntry> history, bool offline,
        string master, long accountId, int most)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(history);
        ArchivedScoreboard[] mine = [.. archive.Where(e => offline
            ? e.PlayedLocally && OfflineProgress.IsOffline(e) && !e.Scoreboard.Practice
            : ScoreboardArchive.CanQuery(e, master, accountId))];
        var found = mine.Select(Match).ToList();
        if (!offline)
        {
            found.AddRange(history.Where(h => !mine.Any(e => e.Scoreboard.MatchId == h.Id || (h.RoundId is { Length: > 0 } round && Same(round, e.Scoreboard.RoundId))))
                .Select(h => new CareerMatch(h.Map, h.Mode, null, Outcome(h.Winner, null), h.Ended.AddSeconds(-h.DurationSeconds), null)));
        }

        return [.. found.OrderByDescending(m => m.When).Take(most)];

        static bool Same(string a, string b) => Guid.TryParse(a, out Guid x) && Guid.TryParse(b, out Guid y) ? x == y : a == b;
    }

    /// <summary>A kept round's mode. The oldest records say nothing for Story.</summary>
    public static OpenScct.Core.EGameMode ModeOf(int mode) => mode == 0 ? OpenScct.Core.EGameMode.GM_Multi : (OpenScct.Core.EGameMode)(byte)mode;

    /// <summary>What a list says of one record. The side is only known where the record says which player was this one.</summary>
    public static CareerMatch Match(ArchivedScoreboard entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        RoundScoreboard board = entry.Scoreboard;
        int? team = entry.LocalParticipantId >= 0 && board.Rows.FirstOrDefault(r => r.ParticipantId == entry.LocalParticipantId) is { Team: 0 or 1 } own ? own.Team : null;
        string outcome = entry.LeftEarly ? "Left early" : board.Partial || !board.Completed ? "Unfinished" : Outcome(board.Winner, team);
        return new CareerMatch(board.Map, board.Mode, team, outcome, board.StartedUtc, entry);
    }

    private static string Outcome(int winner, int? team) => winner switch
    {
        0 or 1 when team is { } side => side == winner ? "Won" : "Lost",
        0 => "Spies won",
        1 => "Mercs won",
        _ => "Stopped",
    };

    /// <summary>"Today", "Yesterday", then the date.</summary>
    public static string Day(DateTimeOffset when, DateTimeOffset now)
    {
        DateTime day = when.ToLocalTime().Date, today = now.ToLocalTime().Date;
        return day == today ? "Today" : day == today.AddDays(-1) ? "Yesterday"
            : day.ToString(day.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>A category's rows under headings. Every row is in one group.</summary>
    public static IReadOnlyList<(string Title, IReadOnlyList<StatsModel.Row> Rows)> Groups(string category, IEnumerable<StatsModel.Row> all)
    {
        const string part = " · ";
        ArgumentNullException.ThrowIfNull(all);
        StatsModel.Row[] rows = [.. all.Where(r => r.Category == category)];
        return [.. rows.GroupBy(Title).Select(g => (g.Key, (IReadOnlyList<StatsModel.Row>)[.. g.Select(r => r.Label.Contains(part, StringComparison.Ordinal)
            ? r with { Label = r.Label[(r.Label.IndexOf(part, StringComparison.Ordinal) + part.Length)..] } : r)]))];

        string Title(StatsModel.Row row)
        {
            string label = row.Label;
            if (label.IndexOf(part, StringComparison.Ordinal) is > 0 and var at) return label[..at];
            return category switch
            {
                "Weapons" => "Shooting",
                "Gadgets" => "Both sides",
                "Maps" => "Maps",
                "Progression" => label.EndsWith("earned", StringComparison.Ordinal) || label.EndsWith("unlocked", StringComparison.Ordinal) ? "Unlocks" : "Rank and experience",
                _ when label is "Wins" or "Losses" || label.StartsWith("Rounds", StringComparison.Ordinal) || label.StartsWith("Win rate", StringComparison.Ordinal) => "Rounds",
                _ when label.StartsWith("Deaths from", StringComparison.Ordinal) || label.EndsWith("received", StringComparison.Ordinal) || label.EndsWith("taken", StringComparison.Ordinal) ||
                    label is "Suicides" or "Team kills" or "Environmental deaths" or "Alarms triggered" => "Setbacks",
                _ => category == "Overview" ? "Combat" : "Actions",
            };
        }
    }
}
