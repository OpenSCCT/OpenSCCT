using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

/// <summary>
/// SBase.SLiftDoor: a cabin door that rides an SLift (spec/devices/lift.md). It also replicates BasePos and Base, so
/// clients carry it with the cabin.
/// </summary>
public partial class SLiftDoor
{
    /// <summary>Runs the Mover reaction while moving, but never refuses the step: the script returns nothing.</summary>
    [Uc("SBase.SLiftDoor.EncroachingOn", Sha1 = "c4c841c35c3e9b5eec844b61a53492d9586b5291")]
    [PortOf("uc:SBase.SLiftDoor:EncroachingOn", Spec = "spec/devices/lift.md#rules")]
    protected override bool EncroachingOn(Actor? Other)
    {
        // Not simulated: on a client the engine's call returns false (mover.md, Network).
        if (Role < ENetRole.ROLE_Authority || CurrentKey == PreviousKey)
        {
            return false;
        }

        base.EncroachingOn(Other);
        return false;
    }
}
