using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;

namespace OpenScct.Game.Devices;

/// <summary>Calls from the devices into the HUD, the game rules and the equipment. A level service.</summary>
public interface IDeviceHooks
{
    /// <summary>A malfunction marker for a gameplay object at <paramref name="Location"/> on a player's HUD.</summary>
    void AddGPOOnHud(SPlayerController Controller, FVector Location);

    /// <summary>Removes the malfunction marker at <paramref name="Location"/>.</summary>
    void RemoveGPOFromHud(SPlayerController Controller, FVector Location);

    /// <summary>Shows a map hint on a player's HUD. An empty text clears it.</summary>
    void AddTutoMapMessage(SPlayerController Controller, string Message);

    void BroadcastTeamLocalizedMessage(int Team, ClassRef MessageClass, int Switch, Actor? OptionalObject);

    /// <summary>The pawn's gadget of class <paramref name="GadgetClass"/> (or a subclass), or null.</summary>
    Actor? FindGadgetType(SBasePawn Pawn, ClassRef GadgetClass);

    /// <summary>Refills a weapon or gadget completely.</summary>
    void FullReload(Actor Item);

    /// <summary>The local player's profile (SPersistentData(GetPersistentData()).PlayerProfile), or null.</summary>
    USPlayerProfile? GetPlayerProfile();
}
