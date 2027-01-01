using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;

namespace OpenScct.Game.SBase;

// The mid-round gear change's calls (an OpenSCCT addition, spec/additions/gear-change.md): the owner asks the server
// to put its newly saved kit on, and the server answers whether it went on now or waits for the next spawn.
public partial class SPlayerController
{
    private static readonly Name CNAME_ServerChangeGear = new("ServerChangeGear");
    private static readonly Name CNAME_ClientGearChangeResult = new("ClientGearChangeResult");

    /// <summary>On the owner's machine: asks the server to take the kit this player just saved.</summary>
    public void ServerChangeGear() => ServerChangeGear(XLevel?.GetService<ILoadoutSource>()?.Weapon(false) ?? default);

    /// <summary>
    /// Owner to server: the player saved a new kit; the game info decides when it goes on. Merc Deathmatch keeps its
    /// own respawn gun, so it needs the saved one (none from older clients).
    /// </summary>
    public void ServerChangeGear(ClassRef SavedGun)
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            CombatNet.ServerCall(this, new CombatCall(CNAME_ServerChangeGear) { Name1 = new Name(SavedGun.Path ?? "") });
            return;
        }

        if (Level.Game is not SGameInfo game)
        {
            return;
        }

        GearChangeResult result = game.CanChangeGearNow(this, out float wait);
        if (result != GearChangeResult.Cooldown)
        {
            TakeSavedRespawnWeapon(SavedGun);
        }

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
