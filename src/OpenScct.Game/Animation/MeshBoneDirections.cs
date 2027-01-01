using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Provenance;

namespace OpenScct.Game.Animation;

/// <summary>
/// The bone direction controllers of a skeletal mesh instance (Actor.SetBoneDirection, spec/native/aim-ik.md rule 5): a
/// world rotation per bone that replaces its animated one. <see cref="ArmAim"/> sets them.
/// </summary>
public sealed class MeshBoneDirections
{
    private readonly List<BoneDirection> _controls = new(4);

    public IReadOnlyList<BoneDirection> All => _controls;

    /// <summary>Actor.SetBoneDirection in world space (space 1). Alpha 0 releases the bone to its animation.</summary>
    [Provenance(ProvenanceKind.Estimated, "SetBoneDirection space 1 read as the bone's world frame (its X axis down the bone, as the SPerso skeletons have it) set to the rotator's axes; the native (1109) is not decoded")]
    public void SetBoneDirection(Name bone, FRotator rotation, float alpha)
    {
        int i = IndexOf(bone);
        if (!(alpha > 0f))
        {
            if (i >= 0)
            {
                _controls.RemoveAt(i);
            }

            return;
        }

        var control = new BoneDirection(bone, rotation, alpha > 1f ? 1f : alpha);
        if (i >= 0)
        {
            _controls[i] = control;
        }
        else
        {
            _controls.Add(control);
        }
    }

    /// <summary>The world rotation <paramref name="bone"/> is held at, when a full controller holds it.</summary>
    public bool TryGetRotation(Name bone, out FRotator rotation)
    {
        int i = IndexOf(bone);
        if (i >= 0 && _controls[i].Alpha >= 1f)
        {
            rotation = _controls[i].Rotation;
            return true;
        }

        rotation = default;
        return false;
    }

    public void Clear() => _controls.Clear();

    private int IndexOf(Name bone)
    {
        for (int i = 0; i < _controls.Count; i++)
        {
            if (_controls[i].Bone == bone)
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>One bone direction controller. Alpha blends the world rotation over the animated pose.</summary>
public readonly record struct BoneDirection(Name Bone, FRotator Rotation, float Alpha);
