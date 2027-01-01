using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// Who is with whom (docs/AI.md, "Merc Deathmatch").
public sealed partial class AiWorld
{
    /// <summary>Merc Deathmatch: all mercs share a team index, but nobody has teammates.</summary>
    public bool FreeForAll { get; private set; }

    private void ReadSides()
    {
        FreeForAll = (Level.Info.Game as SGameInfo)?.MatchInfo?.GameMode == EGameMode.GM_MercDeathMatch ||
            Level.Info.Game?.GameReplicationInfo?.GameMode == EGameMode.GM_MercDeathMatch;
        foreach (AiTeamBoard team in Teams) team.Shared = !FreeForAll;
    }
}
