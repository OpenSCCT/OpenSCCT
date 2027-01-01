using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Provenance;

namespace OpenScctGame.Render;

/// <summary>
/// The bounding spheres of static meshes with baked vertex colours, over which the original fits their dynamic lights
/// (docs/RENDERING.md#dynamic-lights). Each vertex carries its instance's row (UV2.x = row + 1, 0 for none). A row is
/// the centre (the mesh's own space) and radius in metres.
/// </summary>
[PortOf("eng:Render.DynamicLights", Spec = "docs/RENDERING.md#dynamic-lights")]
public sealed class MeshLightSpheres
{
    public const string TextureParameter = "svm_mesh_spheres";

    /// <summary>Texels in a row of the texture. Must match svm_world.gdshaderinc vertex().</summary>
    public const int Width = 256;

    private static readonly StringName s_textureName = TextureParameter;
    private static bool s_globalAdded;

    // Index 0 is "no sphere".
    private readonly List<Vector4> _spheres = [default];
    private Image? _image;
    private ImageTexture? _texture;
    private int _written;

    public MeshLightSpheres()
    {
        EnsureGlobals();
        Flush();
    }

    public int Count => _spheres.Count - 1;

    /// <summary>The largest radius added (metres).</summary>
    public float LargestRadius { get; private set; }

    /// <summary>
    /// Adds a sphere (metres, mesh space) and returns its vertices' value. Needs a <see cref="Flush"/>.
    /// </summary>
    public int Add(Vector3 centre, float radius)
    {
        _spheres.Add(new Vector4(centre.X, centre.Y, centre.Z, MathF.Max(radius, 0f)));
        LargestRadius = MathF.Max(LargestRadius, radius);
        return _spheres.Count - 1;
    }

    /// <summary>The sphere a vertex value names (w 0 for none).</summary>
    public Vector4 Get(int index) => index > 0 && index < _spheres.Count ? _spheres[index] : default;

    /// <summary>Writes the spheres added since the last call into the texture and makes it current.</summary>
    public void Flush()
    {
        if (_texture is not null && _written == _spheres.Count)
        {
            return;
        }

        int rows = Math.Max(1, (_spheres.Count + Width - 1) / Width);
        bool grown = _image is null || _image.GetHeight() < rows;
        if (grown)
        {
            // Whole rows of headroom, so late additions do not each make a new texture.
            _image = Image.CreateEmpty(Width, Mathf.NearestPo2(rows), false, Image.Format.Rgbaf);
            _written = 0;
        }

        for (int i = _written; i < _spheres.Count; i++)
        {
            Vector4 s = _spheres[i];
            _image!.SetPixel(i % Width, i / Width, new Color(s.X, s.Y, s.Z, s.W));
        }

        _written = _spheres.Count;
        if (grown || _texture is null)
        {
            _texture = ImageTexture.CreateFromImage(_image!);
            ShaderGlobals.Set(s_textureName, _texture);
        }
        else
        {
            _texture.Update(_image!);
        }
    }

    public static void EnsureGlobals()
    {
        if (s_globalAdded)
        {
            return;
        }

        ShaderGlobals.Add(s_textureName, RenderingServer.GlobalShaderParameterType.Sampler2D,
            ImageTexture.CreateFromImage(Image.CreateEmpty(Width, 1, false, Image.Format.Rgbaf)));
        s_globalAdded = true;
    }
}
