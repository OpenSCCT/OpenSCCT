using OpenScct.Core.Uc;

namespace OpenScct.Core.Engine;

/// <summary>
/// Engine natives that need the collision world. OpenScct.Game's DeviceNatives installs them as a level service over
/// the physics driver. Without the service the natives only change the actor's own fields, and nothing encroaches or
/// blocks.
/// </summary>
public interface IActorNatives
{
    /// <summary>UnrealScript SetCollision: the actor's flags changed; update touches and the collision world.</summary>
    void SetCollision(Actor Actor, bool NewColActors, bool NewBlockActors, bool NewBlockPlayers);

    /// <summary>UnrealScript SetStaticMesh: the actor's mesh changed; its collision follows the new mesh.</summary>
    void SetStaticMesh(Actor Actor, AssetRef NewStaticMesh);

    /// <summary>UnrealScript SetPhysics.</summary>
    void SetPhysics(Actor Actor, EPhysics NewPhysics);

    /// <summary>UnrealScript SetLocation (a teleport that fails when the new spot is blocked).</summary>
    bool SetLocation(Actor Actor, FVector NewLocation);

    /// <summary>
    /// Moves an encroacher (a mover) by <paramref name="Delta"/>. Actors in the way are pushed by the step. If one
    /// still overlaps, EncroachingOn may refuse the step (true), which then moves nothing. Otherwise it gets
    /// EncroachedBy. Actors based on the encroacher ride along. Returns false when the step was refused.
    /// </summary>
    bool MoveEncroacher(Actor Actor, FVector Delta, FRotator NewRotation);

    /// <summary>UnrealScript FastTrace: true when nothing in the world blocks the line.</summary>
    bool FastTrace(FVector End, FVector Start);
}
