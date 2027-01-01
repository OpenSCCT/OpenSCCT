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

    [Provenance(ProvenanceKind.Estimated, "Seconds of refire time a remote owner's gadget can have saved: two uses can arrive together after a pause")]
    public const float OwnerGadgetSlack = 2f;

    [Provenance(ProvenanceKind.Estimated, "Shots with the random stream after a skipped number: skipping to a chosen spread costs more than it brings")]
    public const int OwnerUnseededShots = 10;

    [Provenance(ProvenanceKind.Estimated, "A shot already under way when the server's copy of the spy put the pistol back")]
    public const float OwnerDrawnGrace = 1f;

    [Provenance(ProvenanceKind.Estimated, "How far the claimed pistol may be from the server's: pose and position differences of a moving spy")]
    public const float OwnerMuzzleSlack = 120f;

    [Provenance(ProvenanceKind.Estimated, "How much sooner than the refire time a gadget call may follow the last one: network jitter")]
    public const float OwnerRefireSlack = 1f;

    [Provenance(ProvenanceKind.Estimated, "How long the owner's machine may take to answer an ammo crate")]
    public const float OwnerFullReloadWindow = 5f;

    [Provenance(ProvenanceKind.Estimated, "Added to a gadget's reach from the server's eye point: position differences of a moving player")]
    public const float OwnerReachSlack = 80f;

    [Provenance(ProvenanceKind.Estimated, "A placed device lies this close to the surface that carries it")]
    public const float OwnerSurfaceDepth = 24f;

    [Provenance(ProvenanceKind.Estimated, "Two mines closer than this were put on the same spot (12.5 uu between them, less the offset from the wall)")]
    public const float OwnerMineSpacing = 6f;

    [Provenance(ProvenanceKind.Estimated, "A mate in reach of a gift, and the bomb spot in reach of the spy")]
    public const float OwnerHandReach = 300f;

    [Provenance(ProvenanceKind.Estimated, "The least time a plant takes: half of the measured clip of about 1 s")]
    public const float OwnerPlantTime = 0.5f;

    [Provenance(ProvenanceKind.Estimated, "The longest cloak fade or flicker an owner asks for (the decoded ones last 1 to 2 s)")]
    public const float OwnerGlassLongest = 5f;

    [Provenance(ProvenanceKind.Estimated, "The hardest hand throw: 1000 uu/s forward and up at a full charge, rounded up")]
    public const float OwnerThrowFastest = 1450f;

    [Provenance(ProvenanceKind.Estimated, "How far the server's copy of a spy's battery may run below empty before it acts: 5 s of cloak or 2 shots")]
    public const float OwnerBatterySlack = 40f;

    [Provenance(ProvenanceKind.Estimated, "The server's copy of a spy's battery refills this much faster, so differences die out")]
    public const float OwnerBatteryRefill = 1.3f;

    [Provenance(ProvenanceKind.Estimated, "Seconds of automatic fire that may arrive at once: a link stall of a second and its jitter")]
    public const float OwnerShotBurst = 1.25f;

    [Provenance(ProvenanceKind.Estimated, "How long before the end of the server's reload the owner's first shot may come: 6 ticks of jitter and command order")]
    public const float OwnerReloadLead = 0.1f;

    [Provenance(ProvenanceKind.Estimated, "The shot allowance costs this share of the gun's interval, so steady fire saves up for the next delay")]
    public const float OwnerShotRefill = 0.9f;

    [Provenance(ProvenanceKind.Estimated, "How far in front of its surface a device's sight is tested")]
    public const float OwnerSurfaceLift = 4f;

    [Provenance(ProvenanceKind.Estimated, "The farthest a throw starts from the thrower's eye or middle: a merc's hand is 80 uu behind the rifle's muzzle and 40 forward")]
    public const float OwnerThrowReach = 200f;
}
