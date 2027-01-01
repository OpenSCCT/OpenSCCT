using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The crawling body (docs/CRAWLSPACES.md): a crouched pawn (bIsCrouched, zone configuration 1) with a lower cylinder.
public partial class SBasePawn
{
    /// <summary>True when crouched with the crawling body, read from the cylinder.</summary>
    public bool IsCrawling => bIsCrouched && CollisionHeight < CrouchHeight - 1f;

    /// <summary>The crawl's depth, stride phase and stride width, 0 to 1 (<see cref="Animation.CrawlPose"/>).</summary>
    public float CrawlBlend, CrawlPhase, CrawlStride;

    /// <summary>The point under the pawn's middle at the bottom of its cylinder.</summary>
    public FVector Feet => new(Location.X, Location.Y, Location.Z - CollisionHeight);

    /// <summary>How far the mesh's origin lies above the feet, the same in every stance on the floor.</summary>
    public float MeshAboveFeet => Defaults.CollisionHeight + Defaults.PrePivot.Z;

    /// <summary>Changes between crouched and crawling. The caller checks that the crouched body fits.</summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: the crouch's own order of steps, with another height")]
    public void SetCrawling(bool crawl)
    {
        if (crawl == IsCrawling || !bIsCrouched)
        {
            return;
        }

        float height = crawl ? Crawling.HalfHeight : CrouchHeight;
        float lower = CollisionHeight - height;
        MovementNatives.SetCollisionSize(this, CrouchRadius, height);
        MovementNatives.FarMoveActor(this, Location - new FVector(0f, 0f, lower));
        PrePivot += new FVector(0f, 0f, lower);
        OldZ -= lower;
        BaseEyeHeight = crawl ? Crawling.EyeHeight : SvmMath.Min(0.8f * CrouchHeight, CrouchHeight - 10f);
        if (!XLevel.World.IsReplaying)
        {
            EyeHeight += lower;
        }
    }
}
