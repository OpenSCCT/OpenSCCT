using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The crawling body (docs/CRAWLSPACES.md). A crawling pawn is a crouched one (bIsCrouched, zone configuration 1) with a
// lower cylinder, so everything that asks for a crouched pawn finds one, and the cylinder says the rest.
public partial class SBasePawn
{
    /// <summary>
    /// Crouched with the crawling body. Read from the cylinder, which prediction, replication and demos already carry.
    /// </summary>
    public bool IsCrawling => bIsCrouched && CollisionHeight < CrouchHeight - 1f;

    /// <summary>How far the body is down in the crawl's pose (0 to 1), where it is in a stride (0 to 1), and how wide the stride is. Presentation only (<see cref="Animation.CrawlPose"/>).</summary>
    public float CrawlBlend, CrawlPhase, CrawlStride;

    /// <summary>The point under the pawn's middle at the bottom of its cylinder.</summary>
    public FVector Feet => new(Location.X, Location.Y, Location.Z - CollisionHeight);

    /// <summary>How far the mesh's origin lies above the feet, the same in every stance on the floor.</summary>
    public float MeshAboveFeet => Defaults.CollisionHeight + Defaults.PrePivot.Z;

    /// <summary>
    /// Changes between the crouched and the crawling body. The feet and the mesh stay where they are. The caller has
    /// checked that the crouched body fits.
    /// </summary>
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
