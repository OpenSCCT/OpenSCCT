using Godot;

namespace OpenScctGame.UI;

public partial class LobbyRoomScreen
{
    private void OpenLastGame()
    {
        if (Session?.LastScoreboard is { } board)
            RoundScoreboardDialog.Open(this, board, Session.LastScoreboardLocalParticipantId, maps: _mapCatalog);
    }

    private static string Outcome(OpenScct.Net.Scoreboards.RoundScoreboard board) =>
        board.Partial ? "Incomplete" : board.Winner == 0 ? "Spies win" : board.Winner == 1 ? "Mercenaries win" : "Round stopped";
}
