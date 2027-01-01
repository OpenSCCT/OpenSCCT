using OpenScct.Core;

namespace OpenScct.Game.AI;

/// <summary>Finds places where a merc can safely look at a camera screen (docs/AI.md, "camera network").</summary>
public sealed partial class AiWorld
{
    /// <summary>Most of its 16 directions that a sheltered place has open beyond each length (uu).</summary>
    private const float ShelterNear = 600f, ShelterFar = 1400f;
    private const int ShelterNearMost = 5, ShelterFarMost = 3;

    private byte[]? _shelter;

    /// <summary>True for a node with walls around it, such as a corner or a corridor. Measured once.</summary>
    internal bool Sheltered(int mercNode)
    {
        if (mercNode < 0) return false;
        _shelter ??= new byte[MercNav.NodeCount];
        ref byte known = ref _shelter[mercNode];
        if (known == 0) known = MeasureShelter(MercNav.Node(mercNode).Floor) ? (byte)1 : (byte)2;
        return known == 1;
    }

    private bool MeasureShelter(FVector floor)
    {
        FVector eye = floor + new FVector(0f, 0f, AiK.StandingHeight + AiK.EyeHeightStanding);
        int near = 0, far = 0;
        for (int i = 0; i < 16; i++)
        {
            FVector direction = new FRotator(0, i * 4096, 0).Vector();
            ChargeWork(AiK.TraceWork);
            if (!LineOpen(eye, eye + direction * ShelterNear)) continue;
            if (++near > ShelterNearMost) return false;
            ChargeWork(AiK.TraceWork);
            if (LineOpen(eye, eye + direction * ShelterFar) && ++far > ShelterFarMost) return false;
        }

        return true;
    }
}
