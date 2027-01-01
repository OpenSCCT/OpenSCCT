using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Game.Movement;

/// <summary>
/// Where the root bone is drawn during a root-motion lock (anim.md rule 3.4, coop.md rule 24): bone(t) + R(lock) -
/// R(t), with R the root that physics samples. Without a root track this pins the bone.
/// </summary>
public static class RootLockPose
{
    /// <summary>
    /// The offset for the sampled root bone. False without root data, when the caller must pin the root.
    /// </summary>
    public static bool Offset(PawnClip? clip, float clipFrame, bool mirror, FVector lockedRoot, out FVector offset) =>
        Offset(clip, clipFrame, mirror, lockedRoot, 1, false, false, out offset);

    /// <summary>
    /// The same for lock <paramref name="lockType"/> (rules 3.4 and 5.6). Backward play gives 2 R(lock) - R(0) - R(t),
    /// or only -R(t) with lock bit 2. Bit 4 restores its vertical part.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "pose build game 0x109ba4f0 (bone 0 with lock 0x184 > 0): forward bone + field 0x1f0 - field 0x250; backward without bit 2 bone + 2 x 0x1f0 - 0x2b0 - 0x250; backward with bit 2 bone - 0x250 turned, bit 4 Z = bone.z + 2 x 0x1f0.z - 0x2b0.z - 0x250.z; root update game 0x109b9c40 writes 0x250 (current frame) and 0x2b0 (frame 0), LockRootMotion game 0x109b82b0 copies 0x250 to 0x1f0")]
    public static bool Offset(PawnClip? clip, float clipFrame, bool mirror, FVector lockedRoot, int lockType, bool backward,
        bool loop, out FVector offset)
    {
        offset = default;
        if (clip is null || (clip.RootTrack is null && clip.Root is not { Length: > 0 }))
        {
            return false;
        }

        FVector now = clip.RootAt(clipFrame);
        if (!backward)
        {
            offset = lockedRoot - now;
        }
        else
        {
            FVector start = clip.RootAt(loop ? 1f : 1f - (1f / clip.Frames));
            FVector full = (lockedRoot * 2f) - start - now;
            if ((lockType & 2) == 0)
            {
                offset = full;
            }
            else
            {
                offset = new FVector(-now.X, -now.Y, (lockType & 4) != 0 ? full.Z : -now.Z);
            }
        }

        if (mirror)
        {
            offset.Y = -offset.Y;
        }

        return true;
    }
}
