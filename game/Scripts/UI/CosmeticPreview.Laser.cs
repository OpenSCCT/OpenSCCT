using System;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScctGame.Render.Characters;
using OpenScctGame.Render.Materials;

namespace OpenScctGame.UI;

public partial class CosmeticPreview
{
    // In gun lengths, so the picture does not depend on the model's scale. A beam this short is a picture of the
    // colour, not of the game's thin line.
    private const float LaserLength = 0.9f, LaserWidth = 0.035f, LaserDotWidth = 0.16f;

    private Node3D? _laser;
    private EffectMaterial? _laserBeam, _laserDot;
    private bool _laserOn;

    /// <summary>The pistol's laser in an item's colour (retail red for null), as bright as the game draws them against each other.</summary>
    private void ShowLaser(bool on, CosmeticItem? item)
    {
        _frameNext |= on != _laserOn;
        _laserOn = on;
        if (_laser is not null) _laser.Visible = on;
        if (!on || _model is null) return;
        if (_laser is null) BuildLaser(_model);
        (float r, float g, float b) = item is null ? (1f, 0f, 0f) : LaserColour.Recolour(1f, 0f, 0f, item.Rgb, LaserColour.DisplayPower);
        _laserBeam!.AlbedoColor = _laserDot!.AlbedoColor = new Color(r, g, b);
    }

    private void ClearLaser() => (_laser, _laserBeam, _laserDot) = (null, null, null);

    /// <summary>Puts the laser on the pistol's emitter bone and widens the framed box (turntable space) to hold it.</summary>
    private Aabb PlaceLaser(Aabb gun, Transform3D toTable)
    {
        if (!_laserOn || _laser is null || _model is null) return gun;
        int bone = _model.Skeleton.FindBone("Laser");
        if (bone < 0) bone = _model.Skeleton.FindBone("FX");
        if (bone < 0) return gun;
        Transform3D emitter = toTable * _model.Skeleton.GlobalTransform * _model.Skeleton.GetBoneGlobalPose(bone);
        Vector3 start = emitter.Origin, along = emitter.Basis.X.Normalized();
        float size = gun.GetLongestAxisSize();
        Vector3 up = Mathf.Abs(along.Y) > 0.99f ? Vector3.Right : Vector3.Up;
        Vector3 side = along.Cross(up).Normalized();
        _laser.GlobalTransform = toTable.AffineInverse() * new Transform3D(new Basis(along, side.Cross(along), side), start);
        float length = size * LaserLength;
        foreach (Node child in _laser.GetChildren())
        {
            if (child is not MeshInstance3D { Mesh: QuadMesh quad } part) continue;
            bool dot = part.Name == "Dot";
            part.Position = new Vector3(dot ? length : length * 0.5f, 0f, 0f);
            quad.Size = dot ? Vector2.One * (size * LaserDotWidth) : new Vector2(length, size * LaserWidth);
        }

        return gun.Expand(start + (along * (length + (size * LaserDotWidth * 0.5f))));
    }

    private void BuildLaser(SkeletalModel model)
    {
        _laser = new Node3D { Name = "Laser" };
        _laserBeam = Glow(LaserTexture(across: false), BaseMaterial3D.BillboardModeEnum.Disabled);
        _laserDot = Glow(LaserTexture(across: true), BaseMaterial3D.BillboardModeEnum.Enabled);
        // Two crossed strips read as a line from every side.
        foreach (float turn in new[] { 0f, 90f })
            _laser.AddChild(new MeshInstance3D { Mesh = new QuadMesh(), MaterialOverride = _laserBeam, RotationDegrees = new Vector3(turn, 0f, 0f) });
        _laser.AddChild(new MeshInstance3D { Name = "Dot", Mesh = new QuadMesh(), MaterialOverride = _laserDot });
        model.Root.AddChild(_laser);
    }

    private static EffectMaterial Glow(Texture2D texture, BaseMaterial3D.BillboardModeEnum billboard) => new()
    {
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        BillboardMode = billboard, DisplayTexture = true, AlbedoTexture = texture,
    };

    /// <summary>White, solid along the middle and clear at the edges: a strip for the beam or a disc for the dot.</summary>
    private static ImageTexture LaserTexture(bool across)
    {
        const int Size = 64;
        using Image image = Image.CreateEmpty(Size, Size, false, Image.Format.Rgba8);
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                float dy = ((y + 0.5f) / Size * 2f) - 1f, dx = across ? ((x + 0.5f) / Size * 2f) - 1f : 0f;
                float a = Math.Clamp(1.4f * (1f - MathF.Sqrt((dx * dx) + (dy * dy))), 0f, 1f);
                image.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
            }
        }

        return ImageTexture.CreateFromImage(image);
    }
}
