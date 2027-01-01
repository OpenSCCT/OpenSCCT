using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Objectives;

/// <summary>
/// The calls the objective code sends to other machines (spec/objectives/messages.md#network). Without a network layer
/// <see cref="ObjectiveNetLocal"/> is used.
/// <list type="bullet">
/// <item>Multicasts (function flag 0x01000000): the caller has already run the function here. Send it to every client,
/// where it runs with Role below Authority and is not sent again.</item>
/// <item>Owner-client functions and localized messages: run them here for a local player, else send them to the
/// player.</item>
/// </list>
/// </summary>
public interface IObjectiveNet
{
    /// <summary>Multicast <c>SObjective.AddRemoveObjectiveOnClientHud(Add)</c>.</summary>
    void AddRemoveObjectiveOnClientHud(SObjective Objective, bool Add);

    /// <summary>Multicast <c>SObjectiveTrigger.AddRemoveObjectiveForRadar(bAdd)</c>.</summary>
    void AddRemoveObjectiveForRadar(SObjectiveTrigger Trigger, bool bAdd);

    /// <summary>Multicast <c>STriggerInteraction.AddRemoveActorOnClientHud(Instigator, Add)</c>.</summary>
    void AddRemoveActorOnClientHud(STriggerInteraction Interaction, SPlayerController? Instigator, bool Add);

    /// <summary>Multicast <c>SFlag.SetFlagCarrier(taken)</c>.</summary>
    void SetFlagCarrier(SFlag Flag, bool taken);

    /// <summary>Multicast <c>SBombTargetInteraction.Update(Remove)</c> (bomb-target.md rule 15).</summary>
    void UpdateBombInteraction(SBombTargetInteraction Interaction, bool Remove)
    {
    }

    /// <summary>Reliable owner-client <c>SInteractionManager.AddObjetOnClient(Obj, i)</c>.</summary>
    void AddObjetOnClient(SInteractionManager Manager, SInteractObject? Obj, int i);

    /// <summary>Reliable owner-client <c>SInteractionManager.RemoveInteractionObjOnClient(Object)</c>.</summary>
    void RemoveInteractionObjOnClient(SInteractionManager Manager, SInteractObject? Object);

    /// <summary>Reliable owner-client ReceiveLocalizedMessage(SGameMessages). The receiver builds the text.</summary>
    void ReceiveLocalizedMessage(PlayerController Receiver, int Switch, Actor? OptionalObject);
}

/// <summary>
/// The <see cref="IObjectiveNet"/> used when none is installed: multicasts go nowhere and owner-client functions run
/// here. Localized messages go to the level's <see cref="IGameHost"/>.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "Local delivery of SCCT client functions; the real routing belongs to OpenScct.Net")]
public sealed class ObjectiveNetLocal : IObjectiveNet
{
    public static readonly ObjectiveNetLocal Instance = new();

    public static readonly ClassRef SGameMessagesClass = new("SBase.SGameMessages");

    public static readonly Name NAME_ReceiveLocalizedMessage = new("ReceiveLocalizedMessage");

    private ObjectiveNetLocal()
    {
    }

    public void AddRemoveObjectiveOnClientHud(SObjective Objective, bool Add)
    {
    }

    public void AddRemoveObjectiveForRadar(SObjectiveTrigger Trigger, bool bAdd)
    {
    }

    public void AddRemoveActorOnClientHud(STriggerInteraction Interaction, SPlayerController? Instigator, bool Add)
    {
    }

    public void SetFlagCarrier(SFlag Flag, bool taken)
    {
    }

    public void AddObjetOnClient(SInteractionManager Manager, SInteractObject? Obj, int i) => Manager.AddObjetOnClient(Obj, i);

    public void RemoveInteractionObjOnClient(SInteractionManager Manager, SInteractObject? Object) =>
        Manager.RemoveInteractionObjOnClient(Object);

    public void ReceiveLocalizedMessage(PlayerController Receiver, int Switch, Actor? OptionalObject) =>
        (Receiver.XLevel.GetService<IGameHost>() ?? NullGameHost.Instance).ClientCall(Receiver,
            new GameCall(NAME_ReceiveLocalizedMessage) { Class = SGameMessagesClass, Int = Switch, Object = OptionalObject });
}
