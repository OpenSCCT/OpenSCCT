using OpenScct.Provenance;

namespace OpenScct.Game.Equipment;

// The room the server leaves an honest owner in its checks of weapon and gadget calls
// (spec/combat/damage-pipeline.md, "Owner calls"). All of it is OpenSCCT's own; the original checks nothing.
public static partial class K
{
    [Provenance(ProvenanceKind.Estimated, "Seconds between two weapon sounds an owner may ask for, on average")]
    public const float OwnerSoundInterval = 0.05f;

    [Provenance(ProvenanceKind.Estimated, "Saved-up weapon sounds, in seconds: a delayed batch")]
    public const float OwnerSoundBurst = 0.5f;

    [Provenance(ProvenanceKind.Estimated, "The most shots in a row the spread counts: more than the largest magazine")]
    public const int OwnerBurstMost = 255;

    [Provenance(ProvenanceKind.Estimated, "A shot already under way when the server's copy of the spy put the pistol back")]
    public const float OwnerDrawnGrace = 0.5f;

    [Provenance(ProvenanceKind.Estimated, "Seconds between two pistol clicks, on average: as fast as a player can click")]
    public const float OwnerClickInterval = 0.1f;

    [Provenance(ProvenanceKind.Estimated, "Saved-up pistol clicks, in seconds: a delayed batch")]
    public const float OwnerClickBurst = 0.5f;

    [Provenance(ProvenanceKind.Estimated, "How far the claimed pistol may be from the server's: pose and position differences of a moving spy")]
    public const float OwnerMuzzleSlack = 60f;
}
