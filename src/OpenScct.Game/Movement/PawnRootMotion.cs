using OpenScct.Core;
using OpenScct.Game.SBase;
using OpenScct.Physics.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.Movement;

/// <summary>
/// The root motion of a pawn's base channel for PHYS_RootMotion. While locked, each call returns how far the clip's
/// root moved since the last one, turned by the yaw at the lock.
/// </summary>
public sealed class PawnRootMotion : IRootMotionMesh
{
    public readonly record struct State(int LockType, FVector LockedRoot, FVector LastRoot, float LastYaw, int LockYaw, int Carried, int Serial);

    public State Capture() => new(RootLockType, LockedRoot, _lastRoot, _lastRootYaw, _lockYaw, _carried, _serial);

    public void Restore(in State state)
    {
        RootLockType = state.LockType; LockedRoot = state.LockedRoot; _lastRoot = state.LastRoot;
        _lastRootYaw = state.LastYaw; _lockYaw = state.LockYaw; _carried = state.Carried; _serial = state.Serial;
    }

    private readonly SBasePawn _pawn;
    private FVector _lastRoot;
    private float _lastRootYaw;
    private int _lockYaw;
    private int _carried;
    private int _serial = -1;

    public PawnRootMotion(SBasePawn pawn)
    {
        _pawn = pawn;
    }

    public int RootLockType { get; private set; }

    /// <summary>The clip root when the lock was set, in pawn space (coop.md rule 24, anim.md rule 3.4).</summary>
    public FVector LockedRoot { get; private set; }

    /// <summary>
    /// The turn carried from the lock to <paramref name="clipFrame"/>. With lock bit 2 the drawn pose turns the root
    /// back by it (anim.md rule 3.5).
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "pose build game 0x109ba4f0 at 0x109bcbac: the forward bit-2 turn is yaw(0x250) - yaw(0x1f0), negated for a bone clip mirrored or a track clip not mirrored (the GetRootRotationDelta 0x109b7f30 sign rules), so it is minus the root turn the actor took since the lock")]
    public int CarriedRootTurn(PawnAnimChannel c, float clipFrame)
    {
        System.ArgumentNullException.ThrowIfNull(c);
        if (RootLockType == 0 || c.Clip is null || c.Serial != _serial)
        {
            return RootLockType == 0 ? 0 : _carried;
        }

        int turn = SvmMath.Round(c.Clip.RootYawAt(clipFrame)) - SvmMath.Round(_lastRootYaw);
        return _carried + (c.bMirror ? -turn : turn);
    }

    /// <summary>
    /// Locks the root at the clip's current frame and the pawn's place and yaw, or unlocks it with 0.
    /// </summary>
    [UcNative("USkeletalMeshInstance::LockRootMotion", Editor = 0x11105e70)]
    [PortOf("eng:USkeletalMeshInstance::LockRootMotion", Spec = "spec/native/anim.md#5-root-motion-lockrootmotion-getrootlocationdelta-getrootrotationdelta")]
    [Provenance(ProvenanceKind.Decoded, "anim.md root motion rule 1: lock frame from Location and Rotation, vLocationBeforeRM and rRotBeforeRM, first delta zero")]
    public void LockRootMotion(int LockType)
    {
        RootLockType = LockType;
        PawnAnimChannel c = _pawn.PawnAnim[0];
        _serial = c.Serial;
        _lastRoot = RootOf(c);
        LockedRoot = _lastRoot;
        _lastRootYaw = c.Clip?.RootYawAt(c.ClipFrame) ?? 0f;
        _lockYaw = _pawn.Rotation.Yaw;
        _carried = 0;
        if (LockType != 0)
        {
            _pawn.vLocationBeforeRM = _pawn.Location;
            _pawn.rRotBeforeRM = _pawn.Rotation.Yaw;
        }
    }

    /// <summary>The root bone's world movement and turn since the last call.</summary>
    [Provenance(ProvenanceKind.Decoded, "anim.md root motion rules 2 and 3: channel 0 root in the lock frame, delta since the last call")]
    [Provenance(ProvenanceKind.Measured, "golden moveset.spy-wall-jump frame 36: a new clip on channel 0 while locked takes its first delta from the previous clip's last root position, both absolute (ANSWERS-moveset.md finding 2)")]
    [Provenance(ProvenanceKind.Measured, "golden traversal.spy-ledge-pull-up: the yaw follows the root's turn during the lock-3 climb (16380 to 17755), and the end placement takes it back")]
    public void AdvanceRootMotion(out FVector DeltaLocation, out FRotator DeltaRotation)
    {
        DeltaRotation = default;
        PawnAnimChannel c = _pawn.PawnAnim[0];
        if (RootLockType == 0 || c.Clip is null)
        {
            DeltaLocation = default;
            return;
        }

        if (c.Serial != _serial)
        {
            _serial = c.Serial;
            _lastRootYaw = c.Clip.RootYawAt(c.bBackward ? c.EndFrame : 0f);
        }

        FVector root = RootOf(c);
        FVector local = root - _lastRoot;
        _lastRoot = root;
        if (c.bMirror)
        {
            local.Y = -local.Y;
        }

        DeltaLocation = MovementMath.ToWorld(default, new FRotator(0, _lockYaw, 0), local);

        // The root's turn (GetRootRotationDelta, anim.md rule 5.4), mirrored with the clip. Rounding the running value
        // makes the turns add up to the clip's.
        float rootYaw = c.Clip.RootYawAt(c.ClipFrame);
        int turn = SvmMath.Round(rootYaw) - SvmMath.Round(_lastRootYaw);
        _lastRootYaw = rootYaw;
        DeltaRotation = new FRotator(0, c.bMirror ? -turn : turn, 0);
        _carried += DeltaRotation.Yaw;
    }

    // The sampled clip position. A backward clip's frame rises from 0 while its key runs from the end (ANSWERS-anim.md
    // A5).
    private static FVector RootOf(PawnAnimChannel c) => c.Clip?.RootAt(c.ClipFrame) ?? default;
}
