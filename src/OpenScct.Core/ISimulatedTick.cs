using OpenScct.Core.Engine;

namespace OpenScct.Core;

/// <summary>
/// A class's own simulated tick (UE2 AActor::TickSimulated). On a client, a service that handles a
/// <c>ROLE_SimulatedProxy</c> actor replaces its stock physics for that tick, as ASBasePawn::TickSimulated does for
/// other players' pawns (spec/native/net-proxy.md rules 10 to 15). Set it with <see cref="Level.SetService{T}"/>.
/// </summary>
public interface ISimulatedTick
{
    /// <summary>True when the actor's movement for this tick was done here (the stock physics is skipped).</summary>
    bool TickSimulated(Actor Actor, float DeltaSeconds);
}
