using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Game.Svm;
using OpenScct.Provenance;

namespace OpenScct.Game.Objectives;

/// <summary>
/// The objective side of the panel hack and hold states (spec/objectives/switch-hack.md rules 9 to 18), without
/// animations or camera.
/// </summary>
public static class SwitchHackRules
{
    /// <summary>
    /// s_Hack_GoTo.BeginState (rule 9): walk to the panel's use spot. False when no switch is selected.
    /// </summary>
    [Uc("SBase.SPlayerController.s_Hack_GoTo.BeginState", Sha1 = "55078391729f39356d138733df6def0520226f6b")]
    [PortOf("uc:SBase.SPlayerController:s_Hack_GoTo.BeginState", Spec = "spec/objectives/switch-hack.md#rules")]
    public static bool GoToBeginState(SPlayerController pc, out FVector Facing) => AimAtSelectedSwitch(pc, out Facing);

    /// <summary><c>s_Maintain_GoTo.BeginState</c>, objective part (rule 18): as the hack walk.</summary>
    [Uc("SBase.SPlayerController.s_Maintain_GoTo.BeginState", Sha1 = "9786c6c569b23cf830ae230f62356f5ff80ba095")]
    [PortOf("uc:SBase.SPlayerController:s_Maintain_GoTo.BeginState", Spec = "spec/objectives/switch-hack.md#rules")]
    public static bool MaintainGoToBeginState(SPlayerController pc, out FVector Facing) => AimAtSelectedSwitch(pc, out Facing);

    /// <summary>
    /// s_Hack_Enter.BeginState / s_Maintain_Enter.AnimEnd: tells the server that the hack or hold starts.
    /// </summary>
    [Uc("SBase.SPlayerController.s_Hack_Enter.BeginState", Sha1 = "78469abb737d0dfa935f9b96adfb7ec91d4fd813")]
    [PortOf("uc:SBase.SPlayerController:s_Hack_Enter.BeginState", Spec = "spec/objectives/switch-hack.md#rules")]
    public static void EnterStart(SPlayerController pc)
    {
        pc.UsedInterraction = pc.IManager?.GetCurrentInteraction();
        InteractionMenuRules.Interaction(pc, pc.UsedInterraction, K.SubStart);
    }

    /// <summary>
    /// s_Hack_Use.BeginState (server, rule 12): starts the hack timer, or 3 s when there is no panel.
    /// </summary>
    [Uc("SBase.SPlayerController.s_Hack_Use.BeginState", Sha1 = "819b9dc67ac10f09411406a4e97c7ca19e5a7807")]
    [PortOf("uc:SBase.SPlayerController:s_Hack_Use.BeginState", Spec = "spec/objectives/switch-hack.md#rules")]
    public static void UseBeginState(SPlayerController pc)
    {
        if (pc.Role != ENetRole.ROLE_Authority)
        {
            return;
        }

        SInterrupteur? sw = FindHackableSwitch(pc);
        if (sw is null)
        {
            pc.SetTimer(K.NoTargetFallbackTimer, true);
            return;
        }

        int seconds = HackSeconds(sw);
        pc.SetTimer(seconds, true);
        if (sw.TriggerInteraction is { } entry && entry.IsInState(K.s_Hacking))
        {
            entry.MinTriggerTime = ObjectiveNatives.PreciseElapsedTime(pc.Level) + seconds;
        }
    }

    /// <summary>A panel's hack seconds on the server: the map's time plus the host's extra time. 0 stays 0.</summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT addition: Alternate Mode's extra hack time")]
    public static int HackSeconds(SInterrupteur sw) =>
        sw.iHackingTime > 0 ? sw.iHackingTime + SGameInfo.ExtraHackSeconds(sw.Level) : sw.iHackingTime;

    /// <summary>
    /// <c>s_Hack_Use.Timer</c> (server, rule 13): a living player leaves with the success label. OpenSCCT: the hack counts
    /// here. In the original it counts when the owner has answered, a round trip later, and is lost if he moves or is hit.
    /// </summary>
    [Uc("SBase.SPlayerController.s_Hack_Use.Timer", Sha1 = "069fdbab5825b7a43ec9355daf8403b28f312cfb")]
    [PortOf("uc:SBase.SPlayerController:s_Hack_Use.Timer", Spec = "spec/objectives/switch-hack.md#rules")]
    public static void UseTimer(SPlayerController pc)
    {
        if (ObjectiveNatives.IsAlive(pc) && InteractionAuthorization.TakeFinishedHack(pc) is { } entry)
        {
            entry.eventPostInteract(pc, K.SubSuccess);
        }

        // The panel's event may have ended the round or hurt the player.
        if (ObjectiveNatives.IsAlive(pc) && pc.IsInState(K.s_Hack_Use))
        {
            ObjectiveNatives.MirrorState(pc, K.s_Hack_Leave, K.TriggerHack_Successfull);
        }
    }

    /// <summary>s_Hack_Use.PlayerMove cancel test (input machine, rule 16): moving or the draw-weapon button.</summary>
    [Uc("SBase.SPlayerController.s_Hack_Use.PlayerMove", Sha1 = "8ecdb26e1abddeb4e7557d7a83e3cacab803cfe7")]
    [PortOf("uc:SBase.SPlayerController:s_Hack_Use.PlayerMove", Spec = "spec/objectives/switch-hack.md#rules")]
    public static bool UseShouldCancel(SPlayerController pc) =>
        SvmMath.Abs(pc.aStrafe) > K.CancelInputThreshold || SvmMath.Abs(pc.aForward) > K.CancelInputThreshold || pc.bFireMode == 1;

    /// <summary><c>s_Maintain_Use.PlayerMove</c> cancel test (rule 18): input only, no fire-mode test.</summary>
    [Uc("SBase.SPlayerController.s_Maintain_Use.PlayerMove", Sha1 = "653cf77c096b00edda3ca59b6882014603ba5525")]
    [PortOf("uc:SBase.SPlayerController:s_Maintain_Use.PlayerMove", Spec = "spec/objectives/switch-hack.md#rules")]
    public static bool MaintainShouldCancel(SPlayerController pc) =>
        SvmMath.Abs(pc.aStrafe) > K.CancelInputThreshold || SvmMath.Abs(pc.aForward) > K.CancelInputThreshold;

    /// <summary>The InteractionPost of a leave (rules 14 and 16): sub-index 1 after success, else 0.</summary>
    [Uc("SBase.SPlayerController.s_Hack_FastLeave.BeginState", Sha1 = "2f08be68a33ff1063637f864eaa46dcb7ab5fa5c")]
    [Uc("SBase.SPlayerController.s_Hack_Leave@code", Sha1 = "992babfe32f63a63b95a3531ad4303e5d5a19a08")]
    [PortOf("uc:SBase.SPlayerController:s_Hack_FastLeave.BeginState", Spec = "spec/objectives/switch-hack.md#rules")]
    [PortOf("uc:SBase.SPlayerController:s_Hack_Leave@code", Spec = "spec/objectives/switch-hack.md#rules")]
    public static void PostAndForget(SPlayerController pc, bool success)
    {
        InteractionMenuRules.InteractionPost(pc, pc.UsedInterraction, success ? K.SubSuccess : K.SubFailed);
        pc.UsedInterraction = null;
    }

    /// <summary>s_Maintain_Use.BeginState (rule 18): tells the server the hold has started.</summary>
    [Uc("SBase.SPlayerController.s_Maintain_Use.BeginState", Sha1 = "b8505be034a78895d565349781b76037ab8c5203")]
    [PortOf("uc:SBase.SPlayerController:s_Maintain_Use.BeginState", Spec = "spec/objectives/switch-hack.md#rules")]
    public static void MaintainUseBeginState(SPlayerController pc) =>
        InteractionMenuRules.InteractionPost(pc, pc.UsedInterraction, K.SubHoldStarted);

    /// <summary>s_Hack_Enter.PawnTakeDamage (rule 10): a living player leaves with the failed label.</summary>
    [Uc("SBase.SPlayerController.s_Hack_Enter.PawnTakeDamage", Sha1 = "59d3a8b15e4c620e1244c92cf3a37f5c57b37529")]
    [PortOf("uc:SBase.SPlayerController:s_Hack_Enter.PawnTakeDamage", Spec = "spec/objectives/switch-hack.md#rules")]
    public static void EnterTakeDamage(SPlayerController pc)
    {
        if (ObjectiveNatives.IsAlive(pc))
        {
            ObjectiveNatives.MirrorState(pc, K.s_Hack_Leave, K.TriggerHack_Failed);
        }
    }

    /// <summary>
    /// The panel whose hack time counts, within 200 uu. Converted Double Agent doors have one on each side, so the
    /// panel the player is using comes first.
    /// </summary>
    public static SInterrupteur? FindHackableSwitch(SPlayerController pc)
    {
        if (pc.Pawn is not { } pawn) return null;
        return ObjectiveNatives.FirstWithin<HackPanel>(pc.XLevel, pawn.Location, K.SwitchHackSearchRadius, p =>
                   p.TriggerInteraction is { } entry && ReferenceEquals(entry.InstigatorTempo, pc) && entry.IsInState(K.s_Hacking)) ??
               ObjectiveNatives.FirstWithin<SInterrupteur>(pc.XLevel, pawn.Location, K.SwitchHackSearchRadius, static s => s.iHackingTime != 0);
    }

    private static bool AimAtSelectedSwitch(SPlayerController pc, out FVector Facing)
    {
        Facing = default;
        SInterrupteur? sw = (pc.IManager?.GetCurrentInteraction() as STriggerInteraction)?.OwnerInterrupteur;
        if (sw is null || pc.Pawn is not { } pawn)
        {
            return false;
        }

        sw.GetUseSpot(pawn, out FVector spot, out Facing);
        if (pawn is SBasePawn sp)
        {
            sp.vVandammePos = spot;
        }

        return true;
    }
}
