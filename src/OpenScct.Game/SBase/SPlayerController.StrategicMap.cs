using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Combat;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The state part of exec DisplayStrategicMap and its position request (spec/hud/strategic-map.md). The page itself is
// in game/Scripts/Play/PlayMenu.cs, which asks here first.
public partial class SPlayerController
{
    private static readonly Name CNAME_UpdateMinimapParams = new("UpdateMinimapParams");

    /// <summary>
    /// Whether the DisplayStrategicMap key (F7 in both stock layouts) may open the map. Not on a dedicated server or a
    /// tutorial map, nor while interacting with an object.
    /// </summary>
    [Uc("SBase.SPlayerController.DisplayStrategicMap", Sha1 = "152b2362073afb2e16e50399ead3c911bc1286d2")]
    [PortOf("uc:SBase.SPlayerController:DisplayStrategicMap", Spec = "spec/hud/strategic-map.md#rules")]
    public bool CanDisplayStrategicMap()
    {
        if (GameHost.IsDedicatedServerMode() || GadgetWorld.CurLevelIsTutorial(this))
        {
            return false;
        }

        Name s = GetStateName();
        return s != CNAME_s_InteractWithObject && s != CNAME_s_MenuInteraction_GoTo && s != CNAME_s_InteractWithObjectWaitingEvent &&
            s != CNAME_s_InteractWithObjectWaitingEventCrToSt;
    }

    /// <summary>The strategic map asks the server for positions (UpdateMinimapParams, reliable).</summary>
    public void RequestMinimapParams()
    {
        if (Role < ENetRole.ROLE_Authority)
        {
            CombatNet.ServerCall(this, new CombatCall(CNAME_UpdateMinimapParams));
            return;
        }

        PlayerReplicationInfo?.UpdateMinimapParams();
    }
}
