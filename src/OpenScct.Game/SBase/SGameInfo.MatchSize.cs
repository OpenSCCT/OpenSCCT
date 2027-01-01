using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Modes;

namespace OpenScct.Game.SBase;

// OpenSCCT's match-size rules at the round start (spec/additions/match-size-rules.md).
public partial class SGameInfo
{
    /// <summary>The URL's SvmMatchPlayers (editor Play): replaces the roster count in the rules, 0 for none.</summary>
    private int _matchPlayersOption;

    /// <summary>
    /// Applies the map's match-size rules, if any. Bots count and spectators do not, unless the URL names a count.
    /// Clients learn it from <see cref="GameReplicationInfo.MatchPlayers"/>.
    /// </summary>
    private void ApplyMatchSizeRules()
    {
        if (MatchSizeRules.For(XLevel) is not { } rules)
        {
            return;
        }

        int players = _matchPlayersOption > 0 ? _matchPlayersOption : CountMatchPlayers();
        rules.Apply(players);
        if (GameReplicationInfo is { } gri)
        {
            gri.MatchPlayers = players;
        }
    }

    private int CountMatchPlayers()
    {
        int players = 0;
        for (Controller? c = Level.ControllerList; c is not null; c = c.nextController)
        {
            if (c.PlayerReplicationInfo is { bOnlySpectator: false, bIsSpectator: false })
            {
                players++;
            }
        }

        return players;
    }
}
