using OpenScct.Core;
using OpenScct.Core.Engine;

namespace OpenScct.Physics.Movement;

/// <summary>
/// The Mover fields PHYS_MovingBrush reads and writes, for a mover the driver moves. Implement it explicitly, because
/// the Mover class has fields of the same names.
/// </summary>
public interface IMovingBrush
{
    float PhysAlpha { get; set; }

    float PhysRate { get; }

    /// <summary>Target key of the current leg.</summary>
    int KeyNum { get; }

    FVector OldPos { get; }

    FRotator OldRot { get; }

    FVector BasePos { get; }

    FRotator BaseRot { get; }

    /// <summary>Mover.MoverGlideType: MV_GlideByTime eases the legs, MV_MoveByTime moves linearly.</summary>
    EMoverGlideType MoverGlideType { get; }

    FVector GetKeyPos(int Index);

    FRotator GetKeyRot(int Index);

    /// <summary>Called when a leg reaches its key (the mover's KeyFrameReached event).</summary>
    void eventKeyFrameReached();
}
