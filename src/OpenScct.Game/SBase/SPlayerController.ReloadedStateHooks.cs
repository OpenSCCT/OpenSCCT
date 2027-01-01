using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.Movement;
using EK = OpenScct.Game.Equipment.K;
using K = OpenScct.Game.Objectives.K;
using OpenScct.Physics.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// Reloaded's state entry hooks that change gameplay (spec/native/reloaded-hooks.md "State entry hooks"): the fast leave
// of a hack (rl:fix.ko_after_interrupt), the quick exit of a sticky cam (rl:fix.stickycam_stuck) and the jump start
// time for the waist ledge grab (spec/movement/ledge.md "Reloaded ledge assist").
public partial class SPlayerController
{
    /// <summary>Level.TimeSeconds when this controller last entered s_PlayerJump (-1: never).</summary>
    public float ReloadedJumpStartTime = -1f;

    /// <summary>This machine's player entered a hack's fast leave. The next tick asks for walking again.</summary>
    public bool bReloadedFastLeavePending;

    /// <summary>This machine's player entered s_UseObject_StickyCam_Leave. A later state change clears it.</summary>
    public bool bReloadedStickyLeavePending;

    /// <summary>The pistol was out when the sticky cam leave started, so the quick exit keeps it.</summary>
    public bool bReloadedStickyLeaveArmed;

    /// <summary>The quick exit set bFireMode for one frame; the next local tick lowers it again.</summary>
    public bool bReloadedStickyFireModeHeld;

    /// <summary>After each state change: remembers the jump time and flags a fast leave.</summary>
    [PortOf("rl:fix.ko_after_interrupt", Spec = "spec/native/reloaded-hooks.md#state-entry-hooks")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core OnNewState 0x10017d70: s_PlayerJump stores the time; s_Computer_FastLeave and s_Hack_FastLeave set a flag (0x10017ca0) that the frame hook 0x100a74d0 turns into one GotoWaitingState call on the next frame")]
    [Provenance(ProvenanceKind.Estimated, "The jump time is kept for every controller (Reloaded keeps it for the local player only), so the server and the owner's prediction agree")]
    private void ReloadedStateEntered(Name newState)
    {
        if (newState == MovementStateNames.s_PlayerJump)
        {
            ReloadedJumpStartTime = Level.TimeSeconds;
        }

        if ((newState == K.s_Computer_FastLeave || newState == K.s_Hack_FastLeave) && IAmOnClient())
        {
            bReloadedFastLeavePending = true;
        }

        if (IAmOnClient())
        {
            // Every state entry clears the sticky cam flag first; the leave state sets it again.
            bReloadedStickyLeavePending = false;
            if (newState == GadgetStates.s_UseObject_StickyCam_Leave)
            {
                ReloadedStickyCamLeaveEntered();
            }
        }
    }

    /// <summary>
    /// Entry of s_UseObject_StickyCam_Leave (rl:fix.stickycam_stuck): the next frame leaves without waiting for the
    /// palm clip, and a drawn pistol stays out. The cam gadget is ready again if the HUD last switched to it (slot 1).
    /// Otherwise a quick gadget waits at most 0.15 s more.
    /// </summary>
    [PortOf("rl:fix.stickycam_stuck", Spec = "spec/native/reloaded-hooks.md#state-entry-hooks")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x10017cb0: flag 0x1036ae73 set; 0x1036ae80 = (Pawn.WeaponLoaded != 0); with Pawn.SelectedGadget an SGadStickyCam: myHUD.LastSwitchGadget == 1 -> LastUsed = now - RefireRate - 0.1, else fDateLaunchedLastQuickGadget = max(it, now - 1.85)")]
    private void ReloadedStickyCamLeaveEntered()
    {
        bReloadedStickyLeavePending = true;
        bReloadedStickyLeaveArmed = false;
        if (SBPawn is not SPawnAttaque spy)
        {
            return;
        }

        bReloadedStickyLeaveArmed = spy.WeaponLoaded != 0;
        if (spy.SelectedGadget is not SGadStickyCam cam)
        {
            return;
        }

        float now = Level.TimeSeconds;
        if (myHUD is { LastSwitchGadget: 1 })
        {
            cam.LastUsed = now - cam.RefireRate - EK.ReloadedStickyLeaveRearmMargin;
        }
        else if (now - EK.ReloadedStickyLeaveQuickFloor > fDateLaunchedLastQuickGadget)
        {
            fDateLaunchedLastQuickGadget = now - EK.ReloadedStickyLeaveQuickFloor;
        }
    }

    /// <summary>
    /// Sends GotoWaitingState again in the tick after a hack's fast leave. The first one reaches the server before the
    /// fast leave's own ChangeState, which would leave the server in the fast leave, where the spy cannot be knocked
    /// out or elbowed.
    /// </summary>
    [PortOf("rl:fix.ko_after_interrupt", Spec = "spec/native/reloaded-hooks.md#state-entry-hooks")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100a74d0: flag 0x1036ae81 set -> FUN_1000a1d0 (script GotoWaitingState on the local controller), flag cleared")]
    private void ReloadedLocalTick()
    {
        ReloadedStickyLeaveTick();
        if (!bReloadedFastLeavePending)
        {
            return;
        }

        bReloadedFastLeavePending = false;
        if (SBPawn is not null)
        {
            GotoWaitingState();
        }
    }

    /// <summary>The quick exit of a sticky cam. Raises bFireMode for one frame to keep a drawn pistol out.</summary>
    [PortOf("rl:fix.stickycam_stuck", Spec = "spec/native/reloaded-hooks.md#state-entry-hooks")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x100a74d0: flag 0x1036ae72 set and 0x1036ae73 clear -> bFireMode (PC +0xc1e) = 0; 0x1036ae73 set -> FUN_1000a1d0 (GotoWaitingState), then with 0x1036ae80 bFireMode = 1 and 0x1036ae72 set")]
    [Provenance(ProvenanceKind.Estimated, "The input layer copies the held keys onto bFireMode each frame; the raised value is re-applied by NativeComputeControlVariables for the one frame Reloaded keeps it")]
    private void ReloadedStickyLeaveTick()
    {
        if (bReloadedStickyFireModeHeld && !bReloadedStickyLeavePending)
        {
            bReloadedStickyFireModeHeld = false;
            bFireMode = 0;
            return;
        }

        if (!bReloadedStickyLeavePending || bReloadedStickyFireModeHeld || SBPawn is null)
        {
            return;
        }

        // The state change clears the pending flag (a refused change leaves it set, and the call is made again).
        bool armed = bReloadedStickyLeaveArmed;
        GotoWaitingState();
        if (armed)
        {
            bFireMode = 1;
            bReloadedStickyFireModeHeld = true;
        }
    }

    /// <summary>
    /// Reloaded's WaistLedge hook: no waist grab until 1/64 s after s_PlayerJump began, so a jump does not catch a
    /// ledge in its first frame.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x1001a210 at game 0x10ab2df0 (eventWaistLedge): sent only when the high resolution time since the s_PlayerJump entry is at least 1e9 / 64 ns")]
    private bool ReloadedWaistLedgeBlocked() =>
        ReloadedJumpStartTime >= 0f && Level.TimeSeconds - ReloadedJumpStartTime < MovementK.ReloadedWaistAfterJump;

    /// <summary>Reloaded: the ledge hang test of the wall jump climb takes a deeper window.</summary>
    bool ISPlayerControllerPhysics.bInWallJumpSalto => StateNode.Name == MovementStateNames.s_WallJumpSalto;
}
