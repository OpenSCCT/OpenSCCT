using OpenScct.Core;
using OpenScct.Physics.Conveyors;
using OpenScct.Provenance;

namespace OpenScct.Game.Svm;

/// <summary>
/// One item riding a conveyor. Belt is the belt's direction there, Spin the item's own turn and Scale 0 when faded out.
/// Mesh indexes the <see cref="Conveyor.ItemMeshes"/> of <paramref name="Origin"/>, where the item came from.
/// </summary>
public readonly record struct ConveyorItemPlace(FVector Location, FRotator Belt, int Spin, float Scale, int Mesh, Conveyor Origin);

/// <summary>
/// What the map builder and the game must agree on about a conveyor's look (spec/additions/conveyors.md#look).
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT addition: design values, spec/additions/conveyors.md#look")]
public static class ConveyorLayout
{
    /// <summary>Instance name suffix of the belt surface. Its texture V runs along the path.</summary>
    public const string BeltPart = ".Belt";

    /// <summary>Instance name suffix of the steps (escalator look). V runs along the path.</summary>
    public const string StepsPart = ".Steps";

    /// <summary>Instance name suffix of the drums at a frame's open ends. U runs once round each drum.</summary>
    public const string RollersPart = ".Rollers";

    /// <summary>uu of belt one texture repeat covers along the path.</summary>
    public const float BeltTile = 128f;

    /// <summary>Length of one escalator step (and of one texture repeat on the steps).</summary>
    public const float StepLength = 40f;

    /// <summary>
    /// Highest step rise the editor accepts without a warning (a 30 degree slope). Step length is fixed.
    /// </summary>
    public const float StepRise = 20f;

    /// <summary>Radius of a frame's end drums. Half of <see cref="FrameDepth"/> closes the frame's end.</summary>
    public const float RollerRadius = 16f;

    /// <summary>Height of the frame's side walls above the belt.</summary>
    public const float WallHeight = 24f;

    public const float WallThickness = 8f;

    /// <summary>Depth of the frame under the belt surface.</summary>
    public const float FrameDepth = 32f;

    public const float EdgeHeight = 4f;

    public const float BalustradeHeight = 96f;

    /// <summary>The number of items a conveyor starts with, spread along it (none without meshes).</summary>
    public static int ItemCount(Conveyor conveyor, ConveyorPath path)
    {
        if (conveyor.ItemMeshes.Count == 0 || conveyor.ItemSpacing <= 0f || path.Length <= 0f)
        {
            return 0;
        }

        return SvmMath.Max(1, SvmMath.Floor(path.Length / conveyor.ItemSpacing));
    }

    // A small integer hash, so items are the same on every machine and in the editor.
    internal static uint Hash(uint a, uint b)
    {
        uint x = (a * 0x9E3779B1u) ^ (b + 0x7F4A7C15u + (a << 6) + (a >> 2));
        x ^= x >> 16;
        x *= 0x85EBCA6Bu;
        x ^= x >> 13;
        x *= 0xC2B2AE35u;
        x ^= x >> 16;
        return x;
    }

    internal static float Unit(uint h) => (h >> 8) * (1f / 16777216f);
}
