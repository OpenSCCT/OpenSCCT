using OpenScct.Core;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

public sealed partial class SpyAi
{
    /// <summary>
    /// A merc in sight looks this way with the EMF glow on his goggles, near enough for it and with nothing solid
    /// between: goggles left on would show the spy to him, thin cover or not. Read from what the spy sees: the merc
    /// himself, where he faces and the colour of his lenses.
    /// </summary>
    public bool WatchedInEmf()
    {
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (!c.BodyVisible || c.Pawn is not SPAWNDEFENSE merc || PawnVision.MercGlowMode(merc) != EmfGlow || c.Pose is not { } pose) continue;
            FVector to = AiSight.BodyCenter(Pawn) - c.BelievedEye;
            float distance = to.Size();
            if (distance is < 1f or > AiEmfView.FogEnd || ((to / distance) | new FRotator(0, pose.Rotation.Yaw, 0).Vector()) < EmfFacing) continue;
            if (World.EmfThrough(c.BelievedEye, AiSight.BodyCenter(Pawn)) > 0f) return true;
        }

        return false;
    }

    /// <summary><see cref="PawnVision.MercGlowMode"/> of EMF.</summary>
    private const byte EmfGlow = 2;

    /// <summary>Cosine of the half angle in which a merc's view takes the spy in (50 degrees).</summary>
    private const float EmfFacing = 0.64f;
}
