using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Net.Cosmetics;
using OpenScctGame.Render;
using OpenScctGame.Render.Characters;
using OpenScctGame.Render.Materials;

namespace OpenScctGame.Fx;

/// <summary>
/// The spy's laser colour from the Armoury (OpenSCCT's own): the retail beam, start glow and dot textures with each texel
/// in the colour, as bright to the eye as the retail red (<see cref="LaserColour"/>). The shaders stay as they are, so both
/// renderers draw it. Night, thermal, motion and EMF vision keep the retail textures: some of them read a colour channel
/// as heat or field strength, where another colour would show up more or less than the red.
/// </summary>
public sealed partial class SpyLaserView
{
    private sealed record ColourLook(EffectMaterial? Beam, EffectMaterial? Fin, Texture2D Dot);

    private readonly Dictionary<uint, ColourLook> _colourLooks = [];

    /// <summary>The colour each pistol's nodes are drawn in now (0 for the retail red).</summary>
    private readonly Dictionary<SWeaponAttaque, uint> _drawnColours = new(ReferenceEqualityComparer.Instance);

    private Image? _dotImage;

    /// <summary>The colour (0xRRGGBB) a pistol's laser is drawn in, 0 for the retail red.</summary>
    public uint DrawnColour(SWeaponAttaque pistol) => _drawnColours.GetValueOrDefault(pistol);

    private static uint ColourOf(SWeaponAttaque pistol) => MaterialCompiler.Vision != RenderK.RendMapNormal ? 0
        : PawnCosmetics.LookOf(pistol.Instigator as Pawn)[CosmeticSlot.Laser]?.Rgb ?? 0;

    private void ApplyColour(SWeaponAttaque pistol, MeshInstance3D beam, MeshInstance3D dot)
    {
        uint rgb = ColourOf(pistol);
        if (_drawnColours.GetValueOrDefault(pistol) == rgb) return;
        _drawnColours[pistol] = rgb;
        ColourLook? look = rgb == 0 ? null : LookIn(rgb);
        EffectMaterial? body = look is null ? _beamLook : look.Beam;
        if (_packedBeam) ApplyBeamLook(beam, body, look is null ? _finLook : look.Fin, showFin: true);
        else if (beam.MaterialOverride is EffectMaterial standIn) standIn.AlbedoColor = StandInColour(rgb);
        ((ShaderMaterial)dot.MaterialOverride).SetShaderParameter("proj_tex", look?.Dot ?? DotTextureOrStandIn());
    }

    private void AnimateBeams(float time)
    {
        AnimateBeam(_beamLook, time);
        foreach (ColourLook look in _colourLooks.Values) AnimateBeam(look.Beam, time);
    }

    private ColourLook LookIn(uint rgb)
    {
        if (_colourLooks.TryGetValue(rgb, out ColourLook? look)) return look;
        _ = DotTextureOrStandIn();
        look = new ColourLook(ColouredBeam(BeamTexture, rgb), ColouredBeam(FinTexture, rgb),
            ImageTexture.CreateFromImage(Recoloured(_dotImage!, rgb, LaserColour.DecodedPower)));
        _colourLooks[rgb] = look;
        return look;
    }

    // The thermal pass keeps the retail texture as its mask: only the light added to the picture changes.
    private EffectMaterial? ColouredBeam(string texture, uint rgb)
    {
        if (WeaponBeamMaterial(Map, texture) is not { } material) return null;
        string path = Path.Combine(Path.GetDirectoryName(Map!.Pack!.GameplayGlb!)!, "textures", texture + ".png");
        using Image? image = Image.LoadFromFile(path);
        if (image is null || image.IsEmpty()) return material;
        using Image coloured = Recoloured(image, rgb, LaserColour.DisplayPower);
        material.AlbedoTexture = ImageTexture.CreateFromImage(coloured);
        return material;
    }

    private static Image Recoloured(Image source, uint rgb, float power)
    {
        var image = (Image)source.Duplicate();
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        byte[] data = image.GetData();
        var known = new Dictionary<int, (byte R, byte G, byte B)>();
        for (int i = 0; i < data.Length; i += 4)
        {
            int key = data[i] | (data[i + 1] << 8) | (data[i + 2] << 16);
            if (!known.TryGetValue(key, out var texel))
            {
                (float r, float g, float b) = LaserColour.Recolour(data[i] / 255f, data[i + 1] / 255f, data[i + 2] / 255f, rgb, power);
                known[key] = texel = (Level(r), Level(g), Level(b));
            }

            (data[i], data[i + 1], data[i + 2]) = texel;
        }

        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, data);
        return image;

        static byte Level(float value) => (byte)Math.Clamp(MathF.Round(value * 255f), 0f, 255f);
    }

    /// <summary>The plain bar's colour when the content has no beam mesh.</summary>
    private static Color StandInColour(uint rgb)
    {
        if (rgb == 0) return new Color(1f, 0.08f, 0.05f, 0.7f);
        (float r, float g, float b) = LaserColour.Recolour(1f, 0.08f, 0.05f, rgb, LaserColour.DisplayPower);
        return new Color(r, g, b, 0.7f);
    }
}
