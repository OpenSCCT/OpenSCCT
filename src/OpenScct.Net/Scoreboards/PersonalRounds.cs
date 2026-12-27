using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Net.Discovery;

namespace OpenScct.Net.Scoreboards;

/// <summary>
/// One player's own round as a results report, and which rounds count. The master uses it for the rounds of accounts,
/// the game for the progress kept on this PC, so both count the same rounds the same way.
/// </summary>
public static class PersonalRounds
{
    /// <summary>
    /// The report of <paramref name="board"/> in which only <paramref name="participantId"/> carries
    /// <paramref name="accountId"/>, the player the round counts for.
    /// </summary>
    public static ResultsReport ReportOf(RoundScoreboard board, int participantId, long accountId)
    {
        ArgumentNullException.ThrowIfNull(board);
        return new ResultsReport
        {
            ServerId = "community", Map = board.Map, Mode = board.Mode, Scoreboard = board,
            WinningTeam = board.Winner, WinningReason = board.Reason,
            ObjectivesTaken = board.ObjectivesTaken, ObjectivesNeeded = board.ObjectivesNeeded,
            DurationSeconds = (int)Math.Clamp(board.ElapsedSeconds, 0, 86400),
            Rows = board.Rows.Select(p => new ResultsReportRow
            {
                AccountId = p.ParticipantId == participantId ? accountId : null,
                Name = p.Name, Team = p.Team, Score = p.Score, Kills = p.Kills, Deaths = p.Deaths,
                Bot = p.Bot, LeftEarly = p.LeftEarly, Feats = p.Stats ?? new Dictionary<string, int>(),
            }).ToArray(),
        };
    }

    /// <summary>A side won, and the round was played to its end by someone it can count for against someone else.</summary>
    public static bool Counts(ResultsReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var participants = report.Rows.Where(r => !r.LeftEarly && r.Team is 0 or 1).ToArray();
        return report.WinningTeam is 0 or 1 && participants.Any(r => !r.Bot && r.AccountId.HasValue) &&
            (report.Mode == 7 ? participants.Length >= 2 :
                participants.Any(r => r.Team == 0) && participants.Any(r => r.Team == 1));
    }
}
