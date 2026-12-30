using System;
using Godot;
using OpenScct.Content;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Net.Cosmetics;
using OpenScct.Game.Animation;
using OpenScct.Game.Equipment;
using OpenScctGame.Options;

namespace OpenScctGame.Render.Characters;

/// <summary>A light's new colour: its hue turned by <paramref name="Radians"/>, or <paramref name="White"/> at the same luminance.</summary>
public readonly record struct LightTurn(float Radians, bool White = false);

/// <summary>
/// OpenSCCT's own cosmetics on the drawn models: a pawn's look (replicated on its PlayerReplicationInfo) turned into
/// camo textures, tints and light hues. Lights change colour only: brightness and size stay retail.
/// </summary>
public static class PawnCosmetics
{
    /// <summary>
    /// The retail goggle glow's hue, degrees: a yellow green, not pure green. Measured on the converted textures,
    /// weighted by saturation: the lens self-illumination (Shadw_agent under its SI mask) 75, the beam (goggle_green) 67.
    /// At 120 every light colour came out about 50 degrees short (amber pink, cyan green, violet blue).
    /// </summary>
    public const float SpyRetailHue = 71f;

    /// <summary>The retail merc torch and lamp orange's hue, degrees (RenderK.TorchHue 21 of 255).</summary>
    public const float MercRetailHue = 21f * 360f / 255f;

    /// <summary>The merc's face with its balaclava, as the mesh names the material.</summary>
    public const string MercFace = "SPersoTextures.DEF_01_A_Face";

    /// <summary>The outfits of the map being drawn (set when a map is built; none between maps).</summary>
    public static MapOutfits Outfits { get; set; } = MapOutfits.None;

    /// <summary>
    /// The look drawn on the pawn (retail when there is none). The local player's own pawn wears the Armoury's choice
    /// while "hide mine" keeps it off the servers; other players' pawns are drawn retail while "hide others" is on.
    /// A map outfit on the pawn's team then decides what is left (spec/additions/map-outfits.md): by default the map's
    /// look wins on the body when the outfit dresses the body (a body texture or a model; a head texture alone leaves
    /// the body camo), and the light hue and gun skins stay; "none" draws the team retail.
    /// </summary>
    public static CosmeticLook LookOf(Pawn? pawn)
    {
        if (pawn?.PlayerReplicationInfo is not { } pri)
        {
            return CosmeticLook.Default;
        }

        GameSettings settings = SettingsStore.Current;
        bool mine = ReferenceEquals(pawn.Level?.GetLocalPlayerController()?.PlayerReplicationInfo, pri);
        CosmeticLook look = mine
            ? !settings.CosmeticsHideMine ? new CosmeticLook(pri.SvmLook, pri.SvmLookExtra)
                : OfflineProgressStore.InOfflineSession ? OfflineProgressStore.OwnLook(SideOf(pawn)) : settings.OwnLook(SideOf(pawn))
            : settings.CosmeticsHideOthers ? CosmeticLook.Default : new CosmeticLook(pri.SvmLook, pri.SvmLookExtra);
        TeamOutfit? outfit = Outfits.For(spy: pawn is not SPAWNDEFENSE);
        // A map's own head hides the balaclava, as its own body does the armour's finish.
        if (outfit is { Cosmetics: OutfitCosmetics.Map } && (outfit.Head is not null || outfit.Model is not null)) look = look.With(CosmeticSlot.Headwear, null);
        return outfit?.Cosmetics switch
        {
            OutfitCosmetics.Map when outfit.Body is not null || outfit.Model is not null => look.With(CosmeticSlot.Body, null),
            OutfitCosmetics.None => CosmeticLook.Default,
            _ => look,
        };
    }

    public static CosmeticSide SideOf(Pawn pawn) => pawn is SPAWNDEFENSE ? CosmeticSide.Merc : CosmeticSide.Spy;

    /// <summary>The look's gun item for the merc's current gun class, or the spy's pistol item.</summary>
    public static CosmeticItem? GunItem(Pawn pawn, SWeapon? carriedWeapon = null)
    {
        CosmeticLook look = LookOf(pawn);
        if (pawn is not SBasePawn sb)
        {
            return null;
        }

        if (pawn is SPawnAttaque or OpenScct.Game.Svm.SpyClone)
        {
            return look[CosmeticSlot.Pistol];
        }

        if (sb is not SPAWNDEFENSE merc) return null;
        SWeapon? displayed = carriedWeapon ?? merc.PrimaryWeapon;
        return displayed switch
        {
            SWeaponDefense_Uzi or OpenScct.Game.Svm.CompactSMG => look[CosmeticSlot.GunSmg],
            SWeaponDefense_Shotgun => look[CosmeticSlot.GunShotgun],
            SWeaponDefense => look[CosmeticSlot.GunAr],
            _ => look.WeaponItem(merc.WeaponDummy?.Mesh.Path),
        };
    }

    /// <summary>What the item does to the side's retail light colour, or null for retail.</summary>
    public static LightTurn? HueTurn(CosmeticItem? light, CosmeticSide side)
    {
        if (light is { Kind: CosmeticKind.WhiteLight })
        {
            return new LightTurn(0f, White: true);
        }

        if (light is not { Kind: CosmeticKind.Hue })
        {
            return null;
        }

        float from = side == CosmeticSide.Spy ? SpyRetailHue : MercRetailHue;
        return new LightTurn(Mathf.DegToRad(light.Hue - from));
    }

    /// <summary>How the balaclava is cut (<see cref="BalaclavaPaint"/>), or null for the retail one.</summary>
    public static string? Cut(CosmeticItem? headwear) => headwear is { Kind: CosmeticKind.Headwear } ? headwear.Pattern : null;

    /// <summary>The face with another balaclava on it.</summary>
    public static Image Paint(Image face, string cut)
    {
        ArgumentNullException.ThrowIfNull(face);
        using var own = (Image)face.Duplicate();
        own.ClearMipmaps();
        own.Convert(Image.Format.Rgba8);
        (byte[] rgba, int size) = BalaclavaPaint.Paint(own.GetData(), own.GetWidth(), cut);
        return Image.CreateFromData(size, size, false, Image.Format.Rgba8, rgba);
    }

    /// <summary>Draws a body or gun item (camo or tint) on a model; null puts the retail look back.</summary>
    public static void ApplyItem(SkeletalModel model, CosmeticItem? item)
    {
        ArgumentNullException.ThrowIfNull(model);
        (string? pattern, Vector3 rgb, float strength) = Dress(item);
        model.SetCosmetic(pattern);
        model.SetTint(rgb, strength);
    }

    /// <summary>Draws a body or gun item on one mesh of a model only (a part made by SkeletalModel.SplitPart, or the rest).</summary>
    public static void ApplyItem(SkeletalModel model, MeshInstance3D mesh, CosmeticItem? item)
    {
        ArgumentNullException.ThrowIfNull(model);
        (string? pattern, Vector3 rgb, float strength) = Dress(item);
        model.SetCosmetic(mesh, pattern);
        SkeletalModel.SetTint(mesh, rgb, strength);
    }

    /// <summary>An item's camo pattern and tint (null and no tint for retail).</summary>
    private static (string? Pattern, Vector3 Rgb, float Strength) Dress(CosmeticItem? item)
    {
        switch (item?.Kind)
        {
            case CosmeticKind.Texture:
                return (item.Pattern, Vector3.One, 0f);
            case CosmeticKind.Tint:
                // Same saved item/bit, now a fitted panel finish. A global tint
                // also recoloured lenses, gloves and equipment on the body atlas.
                return ("tint_" + item.Rgb.ToString("x6"), Vector3.One, 0f);
            default:
                return (null, Vector3.One, 0f);
        }
    }
}
