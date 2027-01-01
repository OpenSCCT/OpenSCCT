using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;

namespace OpenScct.Game.SBase;

// OpenSCCT: the mid-round gear change (spec/additions/gear-change.md). The owner asks for the new kit and the server
// answers now or next spawn.
public partial class SPlayerController
{
    private static readonly Name CNAME_ServerChangeGear = new("ServerChangeGear");
    private static readonly Name CNAME_ClientGearChangeResult = new("ClientGearChangeResult");

    /// <summary>Owner to server: the player saved a new kit; the game info decides when it goes on.</summary>
    public void ServerChangeGear()
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            CombatNet.ServerCall(this, new CombatCall(CNAME_ServerChangeGear));
            return;
        }

        if (Level.Game is not SGameInfo game)
        {
            return;
        }

        GearChangeResult result = game.CanChangeGearNow(this, out float wait);
        if (result == GearChangeResult.Now && Pawn is SBasePawn pawn)
        {
            game.ChangeGearNow(pawn);
        }

        ClientGearChangeResult(result, wait);
    }

    /// <summary>Server to owner: the answer, shown on the owner's HUD.</summary>
    public void ClientGearChangeResult(GearChangeResult Result, float WaitSeconds)
    {
        if (IsRemotePlayer)
        {
            CombatNet.ClientCall(this, new CombatCall(CNAME_ClientGearChangeResult) { Int1 = (int)Result, Float1 = WaitSeconds });
            return;
        }

        XLevel?.GetService<IGearChangeFeedback>()?.GearChangeAnswered(Result, WaitSeconds);
    }
}
