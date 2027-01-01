namespace OpenScct.Physics.Movement;

/// <summary>
/// Physics bookkeeping the driver keeps per pawn: the fall apex of pawns without an
/// <see cref="ISPlayerControllerPhysics"/> (others use fZMaxFalling) and the KillZ latch. A pawn port may own it with
/// <see cref="IPawnPhysicsStateOwner"/>.
/// </summary>
public sealed class PawnPhysicsState
{
    /// <summary>The mover that carries the GE this pawn holds (a GE attached to a mover). Null for every GE that does not move.</summary>
    public OpenScct.Core.Engine.Actor? TraversalBase;

    /// <summary>
    /// OpenSCCT: the horizontal speed of the mover this pawn left when it began to fall. physFalling adds it to the
    /// pawn's own motion, so a jump on a moving car lands where it started. Zero once the fall ends or the carried move
    /// is blocked.
    /// </summary>
    public OpenScct.Core.FVector AirCarry;

    /// <summary>Server, a client's pawn: true once a move of the client has said what its positions are told in.</summary>
    public bool ClientFrameTold;

    /// <summary>Server, a client's pawn: the mover the client's last move was told in (PhysicsDriver.SetClientFrame), or null for world positions.</summary>
    public OpenScct.Core.Engine.Actor? ClientFrame;
    /// <summary>Highest Z of the current airborne phase when the controller has no fZMaxFalling of its own.</summary>
    public float fZMaxFalling;

    /// <summary>Set while below KillZ, so FellOutOfWorld is raised once per fall.</summary>
    public bool bBelowKillZ;
}
