using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Objectives;

/// <summary>Mission counters other classes read (spec/objectives/missions.md rule 32).</summary>
public static class MissionRules
{
    /// <summary>GetObjectivesLeft() (rule 32), summed over missions with a game mode. The HUD shows it.</summary>
    [Uc("SBase.SPlayerController.GetObjectivesLeft", Sha1 = "40341ef5a95a6dce04a883be7fc6af5584869b41")]
    [PortOf("uc:SBase.SPlayerController:GetObjectivesLeft", Spec = "spec/objectives/missions.md#rules")]
    [PortOf("nat:Engine.Actor.AllObjectives", Spec = "spec/objectives/missions.md#rules")]
    public static int GetObjectivesLeft(Level level)
    {
        int total = 0;
        foreach (SMission mission in level.AllActors<SMission>())
        {
            if (mission.GameMode != EGameMode.GM_Undefined)
            {
                total += mission.TotalObjectivesLeft;
            }
        }

        return total;
    }
}
