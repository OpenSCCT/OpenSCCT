using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.Movement;

/// <summary>
/// The movement calls a client sends to the server (state-and-network.md, "Traversal data to the server").
/// </summary>
public interface IMovementNet
{
    /// <summary>ServerGetZipP(P1, P2), reliable.</summary>
    void ServerGetZipP(SPlayerController PC, FVector P1, FVector P2);

    /// <summary>ServerGetNewZipP(P1, P2), reliable.</summary>
    void ServerGetNewZipP(SPlayerController PC, FVector P1, FVector P2);

    /// <summary>ServerGetZipPAndNormal(P1, P2, N x 1000), reliable.</summary>
    void ServerGetZipPAndNormal(SPlayerController PC, FVector P1, FVector P2, FVector NormalX1000);

    /// <summary>ServerSetInfoForVandamme(vVandammePos, dir x 1000), reliable.</summary>
    void ServerSetInfoForVandamme(SPlayerController PC, FVector Position, FVector DirX1000);

    /// <summary>ServerSetWallJumpDir(dir x 1000), reliable.</summary>
    void ServerSetWallJumpDir(SPlayerController PC, FVector DirX1000);

    /// <summary>UpdateDesiredRotation(Rot), unreliable.</summary>
    void UpdateDesiredRotation(SPlayerController PC, FRotator Rot);

    /// <summary>ReplicateActionToServer or ReplicateActionToServerWithVelocity, reliable.</summary>
    void ReplicateActionToServer(SPlayerController PC, int[] Actions, int Count, bool bWithVelocity);

    /// <summary>ServerPlayLandingSound, unreliable.</summary>
    void ServerPlayLandingSound(SPlayerController PC);

    /// <summary>MyReplicateMove (native): saves the move, applies it to the own pawn and sends it.</summary>
    void MyReplicateMove(SPlayerController PC, float DeltaTime, FVector NewAccel);

    /// <summary>MyReplicateMoveWithoutMoving (native): the client flushes the move so far at a physics event.</summary>
    void MyReplicateMoveWithoutMoving(SPlayerController PC, float LeftTime, FVector NewAccel);

    /// <summary>SetMateTarget(tgt), reliable. Dropped without a network layer.</summary>
    void SetMateTarget(SPlayerController PC, SBasePawn? Target)
    {
    }

    /// <summary>AskServerToStartCoopInteraction(), reliable. Dropped without a network layer.</summary>
    void AskServerToStartCoopInteraction(SPlayerController PC)
    {
    }

    /// <summary>
    /// UpdatePositionForServer(NewLocation, NewRotation), unreliable. Dropped without a network layer.
    /// </summary>
    void UpdatePositionForServer(SPlayerController PC, FVector NewLocation, FRotator NewRotation)
    {
    }
}

/// <summary>The level's <see cref="IMovementNet"/>, and the RPC vector rounding.</summary>
public static class MovementNet
{
    /// <summary>The level's network calls, or <see cref="MovementNetLocal"/>.</summary>
    public static IMovementNet Of(Actor actor) => actor.XLevel?.GetService<IMovementNet>() ?? MovementNetLocal.Instance;

    /// <summary>A vector RPC parameter: scaled, then each component rounded to the nearest integer.</summary>
    [Provenance(ProvenanceKind.Decoded, "state-and-network.md: vector RPC parameters are sent as rounded integers (x 1000 unit vectors, x 100 velocities)")]
    public static FVector Scaled(FVector v, float scale) =>
        new(SvmMath.Round(v.X * scale), SvmMath.Round(v.Y * scale), SvmMath.Round(v.Z * scale));
}

/// <summary>No network: the calls are dropped (they are never made on the server's own machine).</summary>
public sealed class MovementNetLocal : IMovementNet
{
    public static readonly MovementNetLocal Instance = new();

    private MovementNetLocal()
    {
    }

    public void ServerGetZipP(SPlayerController PC, FVector P1, FVector P2)
    {
    }

    public void ServerGetNewZipP(SPlayerController PC, FVector P1, FVector P2)
    {
    }

    public void ServerGetZipPAndNormal(SPlayerController PC, FVector P1, FVector P2, FVector NormalX1000)
    {
    }

    public void ServerSetInfoForVandamme(SPlayerController PC, FVector Position, FVector DirX1000)
    {
    }

    public void ServerSetWallJumpDir(SPlayerController PC, FVector DirX1000)
    {
    }

    public void UpdateDesiredRotation(SPlayerController PC, FRotator Rot)
    {
    }

    public void ReplicateActionToServer(SPlayerController PC, int[] Actions, int Count, bool bWithVelocity)
    {
    }

    public void ServerPlayLandingSound(SPlayerController PC)
    {
    }

    /// <summary>Without a network layer the move is applied here, as the server's own player's would be.</summary>
    public void MyReplicateMove(SPlayerController PC, float DeltaTime, FVector NewAccel) => PC.eventMyProcessMove(DeltaTime, NewAccel);

    public void MyReplicateMoveWithoutMoving(SPlayerController PC, float LeftTime, FVector NewAccel)
    {
    }
}
