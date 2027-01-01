using System.Collections.Generic;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Objectives;

/// <summary>The HUD lists the objective code fills (spec/objectives/messages.md rules 8 and 9).</summary>
public static class ObjectiveHud
{
    /// <summary>
    /// An objective's triggers. Dynamic channels can replace PS2 map triggers, so those are found through their
    /// replicated link. The HUD asks every frame, so the usual answer is the objective's own array.
    /// </summary>
    public static IReadOnlyList<SObjectiveTrigger?> PresentationTriggers(SObjective objective)
    {
        bool ps2 = false;
        foreach (SObjectiveTrigger? trigger in objective.Triggers)
            if (trigger is { bPS2Objective: true }) { ps2 = true; break; }
        if (!ps2 || objective.XLevel is not { } level) return objective.Triggers;
        var shown = new List<SObjectiveTrigger?>();
        foreach (SObjectiveTrigger? trigger in objective.Triggers)
            if (trigger is not { bPS2Objective: true }) shown.Add(trigger);
        foreach (SObjectiveTrigger trigger in level.AllActors<SObjectiveTrigger>())
            if (trigger.bPS2Objective && !trigger.bDeleteMe && ReferenceEquals(trigger.Objective, objective))
                shown.Add(trigger);
        return shown;
    }

    /// <summary>True when <paramref name="zone"/> takes the carrier's PS2 disk on touch.</summary>
    public static bool IsPs2DeliveryDestination(SFlagDropZone zone, SBasePawn? carrier) =>
        !zone.bDeleteMe && carrier is { SPawnType: PawnType.SPAWNOFFENSE, CarriedFlag: { bPS2Objective: true } flag } &&
        flag.Objective is not { ObjectiveTaken: true } && System.Array.IndexOf(flag.DropZone, zone) >= 0;

    /// <summary>SHud.AddRemoveActorOnHud: adds the actor at the front once, or removes every copy.</summary>
    [Provenance(ProvenanceKind.Decoded, "messages.md rule 8: ActorToDraw added at the front, removed by every match")]
    public static void AddRemoveActorOnHud(SHud hud, Actor A, bool bAdd)
    {
        if (bAdd)
        {
            if (!hud.ActorToDraw.Contains(A))
            {
                hud.ActorToDraw.Insert(0, A);
            }

            return;
        }

        hud.ActorToDraw.RemoveAll(a => ReferenceEquals(a, A));
    }

    /// <summary><c>SHud.AddObjective(Trigger)</c>: the trigger joins the merc radar list once.</summary>
    [UcNative("ASHud::execAddObjective", Exe = 0x10A91C50, Editor = 0x111C31C0)]
    [PortOf("nat:SBase.SHud.AddObjective", Spec = "spec/objectives/messages.md#rules")]
    [Provenance(ProvenanceKind.Estimated, "Expected list upkeep of SHud.ObjectivesList; drawing is the HUD port's")]
    public static void AddObjective(SHud hud, SObjectiveTrigger Trigger)
    {
        if (!hud.ObjectivesList.Contains(Trigger))
        {
            hud.ObjectivesList.Add(Trigger);
        }
    }

    /// <summary><c>SHud.RemoveObjective(Trigger)</c>: every copy leaves the merc radar list.</summary>
    [UcNative("ASHud::execRemoveObjective", Exe = 0x10A91CF0, Editor = 0x111C32C0)]
    [PortOf("nat:SBase.SHud.RemoveObjective", Spec = "spec/objectives/messages.md#rules")]
    [Provenance(ProvenanceKind.Estimated, "Expected list upkeep of SHud.ObjectivesList; drawing is the HUD port's")]
    public static void RemoveObjective(SHud hud, SObjectiveTrigger Trigger) =>
        hud.ObjectivesList.RemoveAll(t => ReferenceEquals(t, Trigger));
}
