using System;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Net.Discovery;

namespace OpenScct.Net.Cosmetics;

/// <summary>
/// The Pacifist achievement's streak (docs/ONLINE.md "Achievements"): matches in a row finished as a spy without a kill. A match
/// is one counted round, as everywhere in the stats. When the sides swap, the round after the swap is a match of its own.
/// </summary>
public static class Pacifist
{
    public const int Target = 5;

    /// <summary>
    /// The streak after a counted round, or null when the round leaves it alone: played as a merc, left early, or without a
    /// single point or spy action, so waiting in a corner earns nothing. A reached target stays.
    /// </summary>
    public static int? After(int streak, ResultsReportRow row, ResultsReport report)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(report);
        if (row.Team != 0 || row.LeftEarly || report.Mode == (int)EGameMode.GM_MercDeathMatch || streak >= Target)
        {
            return null;
        }

        // A merc the spy killed with the merc's own mine is no kill on the scoreboard.
        if (row.Kills > 0 || Feat(row, FeatKeys.EnemyKills) > 0 || Feat(row, FeatKeys.SpyMineKills) > 0)
        {
            return 0;
        }

        return TookPart(row) ? streak + 1 : null;
    }

    private static bool TookPart(ResultsReportRow row) =>
        row.Score > 0 || row.Feats.Any(f => f.Value > 0 && f.Key.StartsWith("spy.", StringComparison.Ordinal));

    private static int Feat(ResultsReportRow row, string key) => row.Feats.TryGetValue(key, out int value) ? value : 0;
}
