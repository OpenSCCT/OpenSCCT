using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Objectives;

/// <summary>What releasing Use in the menu does (interaction-system.md rule 14).</summary>
public enum EMenuRelease
{
    /// <summary>Use is still held, or the release was already handled for this menu.</summary>
    None,

    /// <summary>Give entry: a gadget charge went to the mate; back to the previous state.</summary>
    Give,

    /// <summary>Exit: back to the previous state.</summary>
    Leave,

    /// <summary>Plain switch, mine or sticky cam: the press-button state (crouched players stand first).</summary>
    PressButton,

    /// <summary>Any other entry: InteractionInit went to the server, which decides the next state.</summary>
    InteractionInitSent,
}

/// <summary>
/// The objective side of the Use menu (spec/objectives/interaction-system.md rules 10 to 19), without animations or HUD
/// texts.
/// </summary>
public static class InteractionMenuRules
{
    /// <summary><c>SPlayerController.CanAddInteract</c>: every entry may join the menu.</summary>
    [Uc("SBase.SPlayerController.CanAddInteract", Sha1 = "a40381ccfdf342092554b33966344721f68fd6c2")]
    [PortOf("uc:SBase.SPlayerController:CanAddInteract", Spec = "spec/objectives/interaction-system.md#rules")]
    public static bool CanAddInteract(SPlayerController pc, SInteractObject IntObj) => true;

    /// <summary>
    /// DoInteraction (rule 11): opens the menu when an entry other than Exit is usable. True when it opened.
    /// </summary>
    [Uc("SBase.SPlayerController.DoInteraction", Sha1 = "f5ce506da1120de79540f11990bb198fde90e71f")]
    [PortOf("uc:SBase.SPlayerController:DoInteraction", Spec = "spec/objectives/interaction-system.md#rules")]
    public static bool DoInteraction(SPlayerController pc, bool canInteract)
    {
        if (pc.bUsing > 0 && pc.bCanCheckUsingButton && canInteract && pc.IManager is { } manager &&
            manager.HasUsableInteractions())
        {
            ObjectiveNatives.ChangeState(pc, K.s_MenuInteraction);
            return true;
        }

        if (!pc.bCanCheckUsingButton && pc.bUsing == 0)
        {
            pc.bCanCheckUsingButton = true;
        }

        return false;
    }

    /// <summary><c>s_MenuInteraction.BeginState</c>, menu part (rule 12): the first usable entry is selected.</summary>
    [Uc("SBase.SPlayerController.s_MenuInteraction.BeginState", Sha1 = "fbc03ce0cba4c5ed911195b86a67cdac068da460")]
    [PortOf("uc:SBase.SPlayerController:s_MenuInteraction.BeginState", Spec = "spec/objectives/interaction-system.md#rules")]
    public static void MenuBeginState(SPlayerController pc)
    {
        pc.IManager?.SelectFirstViewAbleItem();
        pc.bCanCheckUsingButton = true;
    }

    /// <summary>
    /// The Use release in s_MenuInteraction (rule 14). On <see cref="EMenuRelease.PressButton"/> the caller picks the
    /// standing or crouched press state.
    /// </summary>
    [Uc("SBase.SPlayerController.s_MenuInteraction.PlayerMove", Sha1 = "3a9193e29e3c3aea762145118b0c882a7fa34e1b")]
    [PortOf("uc:SBase.SPlayerController:s_MenuInteraction.PlayerMove", Spec = "spec/objectives/interaction-system.md#rules")]
    public static EMenuRelease MenuRelease(SPlayerController pc)
    {
        if (pc.bUsing != 0 || pc.IManager is not { } manager)
        {
            return EMenuRelease.None;
        }

        SInteractObject? entry = manager.GetCurrentInteraction();
        if (entry is SShareObjectInteraction share)
        {
            pc.GiveSelectedGadget(share);
            ObjectiveNatives.ChangeState(pc, pc.PreviousState, Name.None, true);
            return share.aActorToInteractWith is not null ? EMenuRelease.Give : EMenuRelease.Leave;
        }

        if (entry is SLeaveInteraction)
        {
            ObjectiveNatives.ChangeState(pc, pc.PreviousState, Name.None, true);
            return EMenuRelease.Leave;
        }

        if (!pc.bCanCheckUsingButton || entry is null)
        {
            return EMenuRelease.None;
        }

        pc.bCanCheckUsingButton = false;
        if (IsButtonEntry(entry))
        {
            if (entry is SMineProxInteraction)
            {
                manager.SelectedInteractions = GetBestMineIndexToRemove(pc);
            }

            return EMenuRelease.PressButton;
        }

        InteractionInit(pc, entry, manager.SelectedSubInteractions);
        return EMenuRelease.InteractionInitSent;
    }

    /// <summary>
    /// GetBestMineIndexToRemove (mine-launcher.md rule 26): selects the usable mine or sticky cam furthest along the
    /// view axis. Ties keep the first.
    /// </summary>
    [UcNative("ASPlayerController::execGetBestMineIndexToRemove", Exe = 0x10ab24a0, Editor = 0x111f2030)]
    [PortOf("nat:SBase.SPlayerController.GetBestMineIndexToRemove", Spec = "spec/equipment/mine-launcher.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "game 0x10ab24a0: X axis of UnitCoords / Rotation (MyDesiredRotation for SPAWNDEFENSE), eye = Location + EyeHeight Z + WalkBob, IsA SMineProxInteraction, CanUse, strict greater")]
    public static int GetBestMineIndexToRemove(SPlayerController pc)
    {
        if (pc.IManager is not { } manager)
        {
            return 0;
        }

        int best = manager.SelectedInteractions;
        if (pc.Pawn is not { } pawn)
        {
            return best;
        }

        FVector axis = FCoords.FromRotator(pc.SPawnType == PawnType.SPAWNDEFENSE ? pc.MyDesiredRotation : pawn.Rotation).XAxis;
        FVector eye = pawn.Location + new FVector(0f, 0f, pawn.EyeHeight) + pawn.WalkBob;
        for (int i = 0; i < manager.NbObjects && i < manager.Interactions.Length; i++)
        {
            if (manager.Interactions[i] is not SMineProxInteraction { Owner: { } placed } entry || !entry.CanUse(pc))
            {
                continue;
            }

            Actor? bestObject = (uint)best < (uint)manager.Interactions.Length ? manager.Interactions[best]?.Owner : null;
            if (bestObject is null || ((placed.Location - eye) | axis) > ((bestObject.Location - eye) | axis))
            {
                best = i;
            }
        }

        return best;
    }

    /// <summary>A plain switch or a wall gadget: pressed with a button animation.</summary>
    public static bool IsButtonEntry(SInteractObject entry) =>
        entry is STriggerInteraction { bHackable: false, bMaintain: false } or SMineProxInteraction or SStickyCamInteraction
            or SMineTrapInteraction;

    /// <summary>
    /// The press animation ended (rule 19), so the server is told to use the entry. The caller plays
    /// SA_HANDINTERACT_BACK.
    /// </summary>
    [Uc("SBase.SPlayerController.s_InteractWithObjectWaitingEvent.AnimEnd", Sha1 = "0f27e380c87135472794dfd551eb1eb29a2cd5df")]
    [PortOf("uc:SBase.SPlayerController:s_InteractWithObjectWaitingEvent.AnimEnd", Spec = "spec/objectives/interaction-system.md#rules")]
    public static void PressButtonAnimEnd(SPlayerController pc)
    {
        if (pc.IManager?.GetCurrentInteraction() is { } entry)
        {
            InteractionInit(pc, entry, pc.IManager.SelectedSubInteractions);
        }
    }

    // ---- reliable client-to-server calls (rule 17) -------------------------------------------------------------

    /// <summary>InteractionInit(Obj, Index) (server): checks the request and lets the object decide.</summary>
    [Uc("SBase.SPlayerController.InteractionInit", Sha1 = "dfb163e2813cc884d84449c5ff7e75c261c2e1ba")]
    [PortOf("uc:SBase.SPlayerController:InteractionInit", Spec = "spec/objectives/interaction-system.md#rules")]
    [PortOf("rep:SBase.SPlayerController.InteractionInit", Spec = "spec/objectives/interaction-system.md#network")]
    public static void InteractionInit(SPlayerController pc, SInteractObject? Obj, int Index)
    {
        if (SendToServer(pc, "InteractionInit", Obj, Index))
        {
            pc.StartUseWalk(Obj);
            return;
        }

        if (!InteractionAuthorization.Begin(pc, Obj, Index))
        {
            // The request can arrive before the owner's movement or menu state. Always answer a refused use, or the
            // owner can wait in the menu forever.
            if (ObjectiveNatives.IsAlive(pc) && pc.eventCanInteract())
            {
                pc.InvalidateOwnerStateAcknowledgement();
                ObjectiveNatives.MirrorState(pc, pc.IsInState(K.s_MenuInteraction) ? pc.PreviousState : pc.GetStateName(), Name.None, true);
            }
            return;
        }

        Obj!.iLastUsedTime = SvmMath.Trunc(pc.XLevel.WorldTimeSeconds);
        Obj.eventInitInteract(pc, Index);
    }

    /// <summary><c>SPlayerController.Interaction(Obj, Index)</c> (server).</summary>
    [Uc("SBase.SPlayerController.Interaction", Sha1 = "c68a94b766257c79fcfd1e115e1cb20ee9643210")]
    [PortOf("uc:SBase.SPlayerController:Interaction", Spec = "spec/objectives/interaction-system.md#rules")]
    [PortOf("rep:SBase.SPlayerController.Interaction", Spec = "spec/objectives/interaction-system.md#network")]
    public static void Interaction(SPlayerController pc, SInteractObject? Obj, int Index)
    {
        if (SendToServer(pc, "Interaction", Obj, Index))
        {
            return;
        }

        if (InteractionAuthorization.Start(pc, Obj, Index))
        {
            Obj!.eventInteract(pc, Index);
        }
    }

    /// <summary><c>SPlayerController.InteractionPost(Obj, Index)</c> (server).</summary>
    [Uc("SBase.SPlayerController.InteractionPost", Sha1 = "99d1f0eb7238317b493200d0c9519e97d25dfffb")]
    [PortOf("uc:SBase.SPlayerController:InteractionPost", Spec = "spec/objectives/interaction-system.md#rules")]
    [PortOf("rep:SBase.SPlayerController.InteractionPost", Spec = "spec/objectives/interaction-system.md#network")]
    public static void InteractionPost(SPlayerController pc, SInteractObject? Obj, int Index)
    {
        if (SendToServer(pc, "InteractionPost", Obj, Index))
        {
            return;
        }

        if (InteractionAuthorization.Finish(pc, Obj, Index))
        {
            Obj!.eventPostInteract(pc, Index);
        }
    }

    /// <summary>Sends one of the three calls from a client to the server (rule 17). True when sent.</summary>
    private static bool SendToServer(SPlayerController pc, string function, SInteractObject? Obj, int Index)
    {
        if (pc.Role >= ENetRole.ROLE_Authority)
        {
            return false;
        }

        GameFlow.GameFlowServices.Host(pc).ServerCall(pc, new GameCall(function) { Actor = Obj, Int = Index });
        return true;
    }

    /// <summary>Possess, manager part (rule 9): the first possession spawns the controller's menu.</summary>
    [PortOf("uc:SBase.SPlayerController:Possess", Spec = "spec/objectives/interaction-system.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "interaction-system.md rule 9: spawned once per controller on the server, kept across respawns")]
    public static SInteractionManager? EnsureManager(SPlayerController pc)
    {
        if (pc.IManager is { bDeleteMe: false })
        {
            return pc.IManager;
        }

        pc.IManager = ObjectiveNatives.Spawn<SInteractionManager>(pc, pc, pc.Location, pc.Rotation);
        return pc.IManager;
    }
}
