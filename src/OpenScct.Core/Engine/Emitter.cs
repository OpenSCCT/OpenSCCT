using OpenScct.Provenance;

namespace OpenScct.Core.Engine;

/// <summary>
/// Engine.Emitter: a map particle system (spec/devices/events.md, Network; spec/native/emitters.md). The views hold the
/// particles, so the simulation raises <see cref="NAME_ReplicateTrigger"/> and the views fire the drawn copy.
/// </summary>
public partial class Emitter
{
    /// <summary>The notify a triggered emitter raises (the name of the original's broadcast function).</summary>
    public static readonly Name NAME_ReplicateTrigger = new("ReplicateTrigger");

    /// <summary>
    /// Emitter.Trigger. Not simulated, so a client's copy absorbs the call (events.md rule 7) and fires from the
    /// relayed notify.
    /// </summary>
    [Uc("Engine.Emitter.Trigger")]
    [PortOf("uc:Engine.Emitter:Trigger", Spec = "spec/devices/events.md#network")]
    protected internal override void Trigger(Actor? Other, Pawn? EventInstigator)
    {
        if (Role < ENetRole.ROLE_AutonomousProxy)
        {
            return;
        }

        ReplicateTrigger();
    }

    /// <summary>
    /// Emitter.ReplicateTrigger (simulated, authority to clients): every sub-emitter's Trigger. Raises the notify the
    /// views act on, which the device-event relay carries to the clients.
    /// </summary>
    [Uc("Engine.Emitter.ReplicateTrigger")]
    [PortOf("uc:Engine.Emitter:ReplicateTrigger", Spec = "spec/devices/events.md#network")]
    [Provenance(ProvenanceKind.Estimated,
        "The original broadcasts ReplicateTrigger to clients when bNetworkTrigger makes the emitter a relevant proxy (PreBeginPlay); the rewrite keeps map emitters unreplicated and relays the notify to every client instead, so an emitter without bNetworkTrigger (seen only on the server's own screen in the original) also fires on remote clients")]
    public void ReplicateTrigger() => XLevel.World.Events.Notify(this, NAME_ReplicateTrigger);

    /// <summary>True once <see cref="Kill"/> ended this emitter: the views let its live particles run out.</summary>
    public bool Killed { get; private set; }

    /// <summary>
    /// Emitter.Kill (native 1155): stops spawning particles (spec/native/emitters.md rule 4). The simulation destroys
    /// the actor at once. A view keeps drawing the live particles until they die.
    /// </summary>
    [UcNative("AEmitter::execKill")]
    [PortOf("nat:Engine.Emitter.Kill", Spec = "spec/native/emitters.md#rules")]
    [Provenance(ProvenanceKind.Estimated, "The actor is destroyed at once instead of when its last particle dies; only the drawn particles outlive it")]
    public void Kill()
    {
        if (bDeleteMe)
        {
            return;
        }

        Killed = true;
        Destroy();
    }
}
