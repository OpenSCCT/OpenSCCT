using Godot;
using OpenScct.Game.Animation;
using OpenScct.Provenance;

namespace OpenScctGame.Views;

/// <summary>
/// The hacking unit on the right forearm of a spy who hacks from a distance (<see cref="RemoteHackPose"/>). OpenSCCT's own
/// small model: Double Agent's is not shipped. Its lit screen faces the spy and is seen by everyone.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "shape and place; Double Agent hangs its unit on the right hand too (PipoGun.positionInHand -10, -15, 5) and lights it")]
public sealed partial class HackingUnitView : Node3D
{
    [Provenance(ProvenanceKind.Decoded, "Double Agent PipoGun.colour_InHack 170, 243, 255")]
    private static readonly Color s_lit = new(170f / 255f, 243f / 255f, 1f);

    private Skeleton3D _skeleton = null!;
    private StandardMaterial3D _screen = null!;
    private int _fore, _hand;

    public static HackingUnitView AddTo(Skeleton3D skeleton)
    {
        var view = new HackingUnitView
        {
            Name = "HackingUnit",
            _skeleton = skeleton,
            _fore = skeleton.FindBone("B R ForeArm"),
            _hand = skeleton.FindBone("B R Hand"),
            _screen = new StandardMaterial3D
            {
                AlbedoColor = s_lit * 0.4f,
                EmissionEnabled = true,
                Emission = s_lit,
                EmissionEnergyMultiplier = 1.2f,
            },
        };
        var body = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.055f, 0.06f), Metallic = 0.4f, Roughness = 0.55f };
        // In uu: toward the elbow, up, toward the spy.
        view.Part(new Vector3(15f, 9f, 2.4f), Vector3.Zero, body);
        view.Part(new Vector3(11f, 6.4f, 0.3f), new Vector3(0.8f, 0.3f, 1.3f), view._screen);
        view.Part(new Vector3(9f, 2.5f, 5f), new Vector3(0f, -4.6f, 0f), body);
        view.Part(new Vector3(1.1f, 7f, 1.1f), new Vector3(-6.4f, 7f, -0.4f), body);
        view.Part(new Vector3(1.4f, 1f, 1.4f), new Vector3(-6.4f, 10.6f, -0.4f), view._screen);
        skeleton.AddChild(view);
        return view;
    }

    private void Part(Vector3 size, Vector3 at, Material material) =>
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = material }, Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

    public void SetShown(bool shown) => Visible = shown;

    /// <summary>Puts the unit on the forearm. <paramref name="frame"/> is the body's, in the skeleton's space.</summary>
    public void Draw(in CrawlFrame frame, float typing)
    {
        if (_fore < 0 || _hand < 0)
        {
            Visible = false;
            return;
        }

        float unit = frame.Up.Length();
        Vector3 elbow = _skeleton.GetBoneGlobalPose(_fore).Origin, wrist = _skeleton.GetBoneGlobalPose(_hand).Origin;
        Vector3 along = (wrist - elbow).Normalized();
        var ahead = new Vector3(frame.Forward.X, frame.Forward.Y, frame.Forward.Z);
        Vector3 toSpy = (along * along.Dot(ahead) - ahead).Normalized();
        Vector3 up = toSpy.Cross(along).Normalized();
        if (up.Dot(new Vector3(frame.Up.X, frame.Up.Y, frame.Up.Z)) < 0f)
        {
            up = -up;
        }

        Transform = new Transform3D(new Basis(up.Cross(toSpy) * unit, up * unit, toSpy * unit), wrist - along * (8f * unit) + up * (8.5f * unit));
        // It flickers with the presses.
        _screen.EmissionEnergyMultiplier = 1.1f + 0.35f * Mathf.Sin(typing * 31f);
        Visible = true;
    }
}
