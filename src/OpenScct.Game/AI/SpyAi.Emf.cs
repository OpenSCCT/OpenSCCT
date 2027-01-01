using OpenScct.Core;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

public sealed partial class SpyAi
{
    /// <summary>True when a visible merc with the EMF glow looks this way and would see the spy's goggles.</summary>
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

    /// <summary>The <see cref="PawnVision.MercGlowMode"/> value of EMF.</summary>
    private const byte EmfGlow = 2;

    /// <summary>Cosine of half the angle in which a merc's view covers the spy (50 degrees).</summary>
    private const float EmfFacing = 0.64f;
}
