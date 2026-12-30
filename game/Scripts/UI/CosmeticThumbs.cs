using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScctGame.Render.Characters;

namespace OpenScctGame.UI;

/// <summary>
/// Small pictures of cosmetics for the menus (Armoury, Achievements): a camo item's built texture for its slot, or a
/// colour swatch for a tint or light hue. Made once per item and size.
/// </summary>
public static class CosmeticThumbs
{
    private static readonly Dictionary<(string Id, int Size), Texture2D?> s_cache = new();

    /// <summary>The item's picture at <paramref name="size"/> pixels square, or null when its texture was not built.</summary>
    public static Texture2D? For(CosmeticItem item, int size = 40)
    {
        ArgumentNullException.ThrowIfNull(item);
        // Not kept: there are as many as colours.
        if (item.Own) return ImageTexture.CreateFromImage(item.Kind == CosmeticKind.Laser ? LaserDot(item, size) : Swatch(new Color(item.Colour.R, item.Colour.G, item.Colour.B), size));
        if (s_cache.TryGetValue((item.Id, size), out Texture2D? cached))
        {
            return cached;
        }

        Image? image = null;
        switch (item.Kind)
        {
            case CosmeticKind.Texture or CosmeticKind.Tint when ThumbFile(item) is { } path && File.Exists(path):
                image = Image.LoadFromFile(path);
                image?.Resize(size, size, Image.Interpolation.Lanczos);
                break;
            case CosmeticKind.Texture when CamoTexture(item) is { } path && File.Exists(path):
                image = Image.LoadFromFile(path);
                image?.Resize(size, size, Image.Interpolation.Bilinear);
                break;
            case CosmeticKind.Headwear:
                return s_cache[(item.Id, size)] = Face(item.Pattern, size);
            case CosmeticKind.Tint:
                (float r, float g, float b) = item.Colour;
                image = Swatch(new Color(r, g, b), size);
                break;
            case CosmeticKind.Hue:
                image = Swatch(Color.FromHsv(item.Hue / 360f, 0.85f, 1f), size);
                break;
            case CosmeticKind.WhiteLight:
                image = Swatch(Colors.White, size);
                break;
            case CosmeticKind.Laser:
                image = LaserDot(item, size);
                break;
        }

        Texture2D? texture = image is null ? null : ImageTexture.CreateFromImage(image);
        s_cache[(item.Id, size)] = texture;
        return texture;
    }

    /// <summary>The merc's face in a balaclava (<see cref="BalaclavaPaint"/>; null for the retail one), or null without the built content.</summary>
    public static Texture2D? Face(string? cut, int size)
    {
        string path = Path.Combine(SkeletalModel.DefaultSharedRoot(), "chars", "SPerso", "textures", PawnCosmetics.MercFace.Replace('.', '_') + ".png");
        if (!File.Exists(path)) return null;
        using Image own = Image.LoadFromFile(path);
        using Image face = cut is null ? (Image)own.Duplicate() : PawnCosmetics.Paint(own, cut);
        int wide = face.GetWidth();
        // The face lies in the middle of the picture.
        Image part = face.GetRegion(new Rect2I((int)(wide * 0.385f), (int)(wide * 0.38f), (int)(wide * 0.52f), (int)(wide * 0.52f)));
        part.Resize(size, size, Image.Interpolation.Lanczos);
        return ImageTexture.CreateFromImage(part);
    }

    /// <summary>The laser's dot on black: a white core in a glow of the item's colour.</summary>
    private static Image LaserDot(CosmeticItem item, int size)
    {
        (float r, float g, float b) = item.Colour;
        Image image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x + 0.5f - (size * 0.5f), y + 0.5f - (size * 0.5f)).Length() / (size * 0.5f);
                float glow = Mathf.Clamp(1.15f - d, 0f, 1f), core = Mathf.Clamp(1f - (d * 3f), 0f, 1f);
                glow *= glow;
                image.SetPixel(x, y, new Color(Mathf.Lerp(r * glow, 1f, core), Mathf.Lerp(g * glow, 1f, core), Mathf.Lerp(b * glow, 1f, core)));
            }
        }

        return image;
    }

    private static Image Swatch(Color colour, int size)
    {
        Image image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        image.Fill(colour);
        return image;
    }

    /// <summary>The content builder's flat picture of the item's pattern (chars/thumbs/cosmetic_&lt;pattern&gt;.png).</summary>
    private static string? ThumbFile(CosmeticItem item) => Pattern(item).Length == 0
        ? null
        : Path.Combine(SkeletalModel.DefaultSharedRoot(), "chars", "thumbs", "cosmetic_" + Pattern(item) + ".png");

    private static string Pattern(CosmeticItem item) => item.Kind == CosmeticKind.Tint
        ? "tint_" + item.Rgb.ToString("x6")
        : item.Pattern;

    /// <summary>The built camo texture that shows the item best (the content builder's file for the slot's main texture).</summary>
    private static string? CamoTexture(CosmeticItem item)
    {
        (string package, string stem) = (item.Slot, item.Side) switch
        {
            (CosmeticSlot.Body, CosmeticSide.Spy) => ("SPerso", "SPersoTextures_Shadw_agent"),
            (CosmeticSlot.Body, CosmeticSide.Merc) => ("SPerso", "SPersoTextures_DEF_01_A_Body"),
            (CosmeticSlot.Pistol, _) => ("SWeaponFirst", "SWeaponTex_p190"),
            (CosmeticSlot.GunAr, _) => ("SWeaponFirst", "SWeaponTex_M160"),
            (CosmeticSlot.GunSmg, _) => ("SWeaponFirst", "SWeaponTex_Hk81"),
            (CosmeticSlot.GunShotgun, _) => ("SWeaponFirst", "SWeaponTex_shotgun"),
            _ => (string.Empty, string.Empty),
        };
        return package.Length == 0
            ? null
            : Path.Combine(SkeletalModel.DefaultSharedRoot(), "chars", package, "textures", "cosmetic_" + item.Pattern + "_" + stem + ".png");
    }
}
