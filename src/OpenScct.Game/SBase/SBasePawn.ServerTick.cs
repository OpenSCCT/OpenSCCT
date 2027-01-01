using OpenScct.Core.Engine;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The server's tick of a remote player's pawn, which replaces the engine's stalled move catch-up
// (spec/native/net-moves.md rule 18).
public partial class SBasePawn
{
    /// <summary>Seconds without a move after which a falling remote pawn's physics catches up (rule 18).</summary>
    [Provenance(ProvenanceKind.Decoded, "ASBasePawn::Tick editor 0x11205fb0: 0.1 compared with Level.TimeSeconds - ServerTimeStamp")]
    public const float FallingCatchUpDelay = 0.1f;

    /// <summary>
    /// Runs the moves a remote player does not send (rule 18): root motion, following a parent, a repositioning the
    /// server controls, and a fall whose moves stopped for over 0.1 s.
    /// </summary>
    [UcNative("ASBasePawn::Tick", Editor = 0x11205fb0)]
    [PortOf("eng:ASBasePawn::Tick", Spec = "spec/native/net-moves.md#rules")]
    protected override void CatchUpRemoteAutonomous(PlayerController pc)
    {
        var commands = XLevel.GetService<OpenScct.Game.Animation.INetworkPawnCommands>();
        if (commands?.DrivesPawn(this) == true) return;
        float now = XLevel.TimeSeconds;
        if (pc is SPlayerController { bGameEnded: true } || commands?.SimulatesCorpseOnWorldClock(this) == true)
        {
            // Input stops at death and results but the body keeps moving on the owner's clock, so the server must move
            // it too. Waiting for the falling catch-up threshold would freeze a blasted body for 0.1 s between large
            // steps.
            Acceleration = default;
            XLevel.PhysicsDriver?.performPhysics(this, XLevel.DeltaTime);
            pc.ServerTimeStamp = now;
            return;
        }
        if (Physics == EPhysics.PHYS_Repositionnal && commands?.RepositionsHeldPawnOnWorldClock(this) == true)
        {
            // Modern input sends no moves for a held target, so its SA_REPOS is advanced here.
            // Use the world's tick: the last move stamp is on the owner's input clock, which can start seconds later.
            XLevel.PhysicsDriver?.performPhysics(this, XLevel.DeltaTime);
            pc.ServerTimeStamp = now;
            return;
        }
        float elapsed = now - pc.ServerTimeStamp;
        if (Physics is EPhysics.PHYS_RootMotion or EPhysics.PHYS_FollowParent ||
            (Physics == EPhysics.PHYS_Repositionnal && bServerControlsRepos))
        {
            XLevel.PhysicsDriver?.performPhysics(this, elapsed);
            pc.ServerTimeStamp = now;
        }
        else if (Physics == EPhysics.PHYS_Falling && elapsed > FallingCatchUpDelay && pc.ServerTimeStamp != 0f)
        {
            XLevel.PhysicsDriver?.performPhysics(this, elapsed);
            pc.CurrentTimeStamp += elapsed;
            pc.ServerTimeStamp = now;
        }
    }
}
