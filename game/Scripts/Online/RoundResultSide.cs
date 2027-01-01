using OpenScct.Server.Online;

namespace OpenScctGame.Online;

/// <summary>
/// The side the local player played, from the round's own results. The lobby's side is wrong for a Revenge round's
/// second game (spec/game/lobby-and-match-creation.md).
/// </summary>
public static class RoundResultSide
{
    /// <summary>The local player's team (0 spies, 1 mercs): from their results row, else their lobby side.</summary>
    public static byte LocalTeam(MatchResults results, int localId, byte? lobbyTeam)
    {
        foreach (ResultRow r in results.Rows)
        {
            if (r.Id == localId)
            {
                return r.Team;
            }
        }

        return lobbyTeam ?? 0;
    }
}
