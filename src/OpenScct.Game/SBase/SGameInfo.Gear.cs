using OpenScct.Game.Equipment;

namespace OpenScct.Game.SBase;

// OpenSCCT: the mid-round gear change (spec/additions/gear-change.md). The server decides whether a new kit goes on
// now. Otherwise the next spawn asks the player's machine for it.
public partial class SGameInfo
{
    /// <summary>
    /// The new kit goes on now if the pawn spawned at most <see cref="GearK.SwapWindowSeconds"/> ago and has used none
    /// of it, or in a practice round. Otherwise at the next spawn.
    /// </summary>
    public virtual GearChangeResult CanChangeGearNow(SPlayerController PC, out float WaitSeconds)
    {
        WaitSeconds = 0f;
        if (PC.Pawn is SBasePawn { bDeleteMe: false, Health: > 0 } pawn &&
            (Modes.PracticeRules.IsOn(this) ||
             (Level.TimeSeconds - pawn.LastStartTime <= GearK.SwapWindowSeconds && !Loadouts.HasUsedKit(pawn))))
        {
            return GearChangeResult.Now;
        }

        return GearChangeResult.NextSpawn;
    }

    /// <summary>Swaps the pawn's kit now. The spawn time is kept, so the swap window does not start again.</summary>
    public void ChangeGearNow(SBasePawn Pawn)
    {
        Pawn.SelectedGadget?.Unload();
        Ports.DeleteAllInventory(Pawn);
        AddDefaultInventory(Pawn);
    }
}
