using System.Collections.Generic;
using Godot;
using OpenScct.Game.Animation;
using OpenScct.Provenance;
using OpenScctGame.Render.Characters;

namespace OpenScctGame.Views;

/// <summary>
/// The spy's arms and hacking unit in first person: the same pose as the third-person body (<see cref="RemoteHackPose"/>),
/// raised before the eyes.
/// </summary>
internal sealed class SpyFirstPersonHack
{
    // Metres from the eye: X forward, Y up, Z right.
    [Provenance(ProvenanceKind.Estimated, "Double Agent has no first-person view of the unit. The shoulders are brought forward until the arm is in the picture")]
    private static readonly Vector3 s_shoulder = new(.10f, -.20f, .07f);

    [Provenance(ProvenanceKind.Estimated, "how far the arms come up from below")]
    private const float Rise = .30f;

    private readonly Skeleton3D _skeleton;
    private readonly HackingUnitView _unit;
    private readonly int _upperL, _upperR;
    private readonly List<(Vector3 Position, Quaternion Rotation)> _stock = [];

    public SpyFirstPersonHack(SkeletalModel arms)
    {
        _skeleton = arms.Skeleton;
        _upperL = _skeleton.FindBone("B L UpperArm");
        _upperR = _skeleton.FindBone("B R UpperArm");
        for (int i = 0; i < _skeleton.GetBoneCount(); i++)
        {
            _stock.Add((_skeleton.GetBonePosePosition(i), _skeleton.GetBonePoseRotation(i)));
        }

        _unit = HackingUnitView.AddTo(_skeleton, firstPerson: true);
        _unit.SetShown(false);
    }

    public bool Shown { get; private set; }

    /// <summary>Gives the arms back to the pistol.</summary>
    public void Hide()
    {
        if (Shown)
        {
            Shown = false;
            _unit.SetShown(false);
            Restore();
        }
    }

    public void Draw(Transform3D view, float blend, float typing, float pitch)
    {
        Shown = true;
        Restore();
        Transform3D toSkeleton = _skeleton.GlobalTransform.AffineInverse() * view;
        float up = blend * blend * (3f - 2f * blend);
        Vector3 at = s_shoulder + Vector3.Down * (Rise * (1f - up));
        Put(_upperR, toSkeleton * at);
        Put(_upperL, toSkeleton * new Vector3(at.X, at.Y, -at.Z));
        var frame = new CrawlFrame(default, Axis(toSkeleton.Basis.X), Axis(toSkeleton.Basis.Z), Axis(toSkeleton.Basis.Y));
        var bones = new Bones(_skeleton);
        // The view looks at the target already.
        RemoteHackPose.ApplyArms(ref bones, frame, 1f, blend >= 1f ? typing : 0f, pitch);
        _unit.Draw(frame, typing);
    }

    private static System.Numerics.Vector3 Axis(Vector3 a) => new(a.X / 100f, a.Y / 100f, a.Z / 100f);

    private void Put(int bone, Vector3 at) =>
        _skeleton.SetBonePosePosition(bone, _skeleton.GetBoneGlobalPose(_skeleton.GetBoneParent(bone)).AffineInverse() * at);

    private void Restore()
    {
        for (int i = 0; i < _stock.Count; i++)
        {
            _skeleton.SetBonePosePosition(i, _stock[i].Position);
            _skeleton.SetBonePoseRotation(i, _stock[i].Rotation);
        }
    }

    private readonly struct Bones(Skeleton3D skeleton) : ICrawlSkeleton
    {
        public bool TryPosition(string bone, out System.Numerics.Vector3 position)
        {
            int b = skeleton.FindBone(bone);
            Vector3 at = b < 0 ? default : skeleton.GetBoneGlobalPose(b).Origin;
            position = new System.Numerics.Vector3(at.X, at.Y, at.Z);
            return b >= 0;
        }

        public void Turn(string bone, System.Numerics.Quaternion rotation)
        {
            int b = skeleton.FindBone(bone);
            if (b < 0)
            {
                return;
            }

            int up = skeleton.GetBoneParent(b);
            Quaternion parent = up < 0 ? Quaternion.Identity : skeleton.GetBoneGlobalPose(up).Basis.GetRotationQuaternion();
            var turn = new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W);
            skeleton.SetBonePoseRotation(b, (parent.Inverse() * turn * parent * skeleton.GetBonePoseRotation(b)).Normalized());
        }

        public void Move(System.Numerics.Vector3 offset)
        {
        }
    }
}
