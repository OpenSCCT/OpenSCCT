using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using OpenScct.Provenance;
using OpenScctGame.Render.Data;
using OpenScctGame.Render.Gltf;
using OpenScctGame.Render.Materials;

namespace OpenScctGame.Render.Characters;

/// <summary>
/// The wet skins of a pawn in the rain (SBasePawn.BeginWetSkin, spec/equipment/rain.md rule 3). The spy's head-to-toe
/// skin depends on the local player's side. Each skin has heat and EMF textures, and a base material that adds a wet
/// env map to the dry diffuse. Older packs without those base textures get only the vision textures.
/// </summary>
/// <remarks>
/// A map outfit's texture (spec/additions/map-outfits.md) is the dry skin under its wet one. An outfit's own model gets
/// masks made from the stock mesh (<see cref="OutfitSkins"/>). It has no wet specular layer, because pawns draw wet
/// skins only in thermal and EMF (SimPawnView).
/// </remarks>
public sealed class WetSkins
{
    private static readonly Dictionary<(string Glb, bool LocalSpy, string? Body, string? Head, string? Stock), WetSkins> s_cache = new();

    // Outfit slot and surface material to the wet skin's base material, by the local player's side. A team may wear the
    // other team's stock mesh.
    [Provenance(ProvenanceKind.Decoded, "SBasePawn.BeginWetSkin: the skins per slot and the local player's side for the spy's body")]
    private static readonly (bool Body, string Surface, string SpyMachine, string MercMachine)[] s_table =
    [
        (true, "SPersoTextures.Shadw_agent", "SPersoTextures.alpha_ATT02.wet_lit_ATT_SI", "SPersoTextures.alpha_ATT02.wet_lit_ATT"),
        (false, "SPersoTextures.Shadw_agent_2", "SPersoTextures.alpha_ATT02.wet_lit_ATT_2", "SPersoTextures.alpha_ATT02.wet_lit_ATT_2"),
        (true, "SPersoTextures.DEF_01_A_Body", "SPersoTextures.alpha_DEF01.lit_def_fx", "SPersoTextures.alpha_DEF01.lit_def_fx"),
    ];

    private readonly Dictionary<string, Material> _bySurface = new(StringComparer.OrdinalIgnoreCase);

    private WetSkins()
    {
    }

    public int Count => _bySurface.Count;

    /// <summary>
    /// The wet skins of a mesh, or null when it cannot be read. <paramref name="dryBody"/> and
    /// <paramref name="dryHead"/> are a map outfit's textures (full paths). <paramref name="stockGlb"/> is the team's
    /// stock mesh when the mesh is an outfit's model.
    /// </summary>
    public static WetSkins? For(string? glbPath, bool localSpy, string? dryBody = null, string? dryHead = null, string? stockGlb = null)
    {
        if (glbPath is null || !File.Exists(glbPath))
        {
            return null;
        }

        var key = (Path.GetFullPath(glbPath), localSpy, dryBody, dryHead, stockGlb is null ? null : Path.GetFullPath(stockGlb));
        if (s_cache.TryGetValue(key, out WetSkins? cached))
        {
            return cached;
        }

        WetSkins skins = Load(key.Item1, localSpy, dryBody, dryHead, key.Item5);
        s_cache[key] = skins;
        return skins;
    }

    /// <summary>The wet skin drawn over a surface of this material, or null.</summary>
    public Material? Over(string surfaceMaterial) => _bySurface.GetValueOrDefault(surfaceMaterial);

    /// <summary>The wet skin of a stock surface on the local player's side. Null when it stays dry.</summary>
    internal static string? WetSkinOf(string surface, bool localSpy)
    {
        foreach ((_, string s, string spyMachine, string mercMachine) in s_table)
        {
            if (string.Equals(s, surface, StringComparison.OrdinalIgnoreCase))
            {
                return localSpy ? spyMachine : mercMachine;
            }
        }

        return null;
    }

    private static WetSkins Load(string glbPath, bool localSpy, string? dryBody, string? dryHead, string? stockGlb)
    {
        var skins = new WetSkins();
        string folder = Path.GetDirectoryName(glbPath) ?? ".";
        var textures = new TextureCache(folder);

        // The vision modifiers are in shared/render. A map's own model takes its stock mesh's.
        string? shared = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(stockGlb) ?? folder));
        var compiler = new MaterialCompiler(new MaterialsDoc(), textures)
        {
            Pack = shared is null ? null : RenderPack.Load(shared),
            VisionLookup = VisionLookup.SkinBase,
            // Drawn over character models, which carry OpenSCCT's cosmetics.
            Cosmetics = true,
        };

        using GlbDocument glb = GlbDocument.Load(glbPath);
        Dictionary<string, MaterialEntry> own = OwnMaterials(glb.Root);
        Dictionary<string, WetInputs> wet = WetMaterials(glb.Root);
        bool stock = false;
        foreach ((bool body, string surface, string spyMachine, string mercMachine) in s_table)
        {
            if (!own.TryGetValue(surface, out MaterialEntry? e))
            {
                continue;
            }

            stock = true;

            // The texture cache resolves URIs under the mesh's folder. An outfit's full path stays as it is.
            string? dry = (body ? dryBody : dryHead) is { } outfit && File.Exists(outfit) ? outfit : e.Texture;

            // Use the wet skin's name, so the vision lookup finds the wet modifier's textures.
            string name = localSpy ? spyMachine : mercMachine;
            skins._bySurface[surface] = compiler.Build(wet.TryGetValue(name, out WetInputs? w)
                ? new MaterialEntry
                {
                    Name = name,
                    Texture = dry,
                    // The merc-view wet body has no glow layer. Keep the dry suit's lamp and its mask.
                    SelfIllum = w.SelfIllum ?? e.SelfIllum,
                    SelfIllumMask = w.SelfIllum is null ? e.SelfIllumMask : w.SelfIllumMask,
                    SpecMask = w.SpecMask,
                    EnvTexture = w.Env,
                    EnvColor = w.EnvColor,
                    Masked = e.Masked,
                    Translucent = e.Translucent,
                    TwoSided = e.TwoSided,
                }
                : new MaterialEntry
                {
                    Name = name,
                    Texture = dry,
                    SelfIllum = e.SelfIllum,
                    SelfIllumMask = e.SelfIllumMask,
                    Masked = e.Masked,
                    Translucent = e.Translucent,
                    TwoSided = e.TwoSided,
                }, LightSource.Actor);
        }

        if (!stock && stockGlb is not null && OutfitSkins.For(glbPath, stockGlb) is { } outfitSkins)
        {
            LoadOutfit(skins, compiler, own, outfitSkins, localSpy);
        }

        return skins;
    }

    /// <summary>
    /// An outfit model's wet skins: materials over a wet stock surface keep their diffuse and glow, and take the masks
    /// made for their UVs (<see cref="OutfitSkins.WetName"/>).
    /// </summary>
    private static void LoadOutfit(WetSkins skins, MaterialCompiler compiler, Dictionary<string, MaterialEntry> own, OutfitSkins outfit,
        bool localSpy)
    {
        compiler.OwnVision = outfit.Vision;
        foreach ((string material, MaterialEntry e) in own)
        {
            if (!outfit.GetsWet(material, localSpy))
            {
                continue;
            }

            skins._bySurface[material] = compiler.Build(new MaterialEntry
            {
                Name = OutfitSkins.WetName(material, localSpy),
                Texture = e.Texture,
                SelfIllum = e.SelfIllum,
                SelfIllumMask = e.SelfIllumMask,
                Masked = e.Masked,
                Translucent = e.Translucent,
                TwoSided = e.TwoSided,
            }, LightSource.Actor);
        }
    }

    /// <summary>The inputs of one wet LitSpecularMaterial as the chars step wrote them (texture paths beside the mesh).</summary>
    private sealed record WetInputs(string? Env, Vector3? EnvColor, string? SpecMask, string? SelfIllum, string? SelfIllumMask);

    /// <summary>The glb's svmap.wetSkins: wet material path to its env map, env colour, specularity mask and glow.</summary>
    [Provenance(ProvenanceKind.Decoded, "SPersoTextures wet_lit_ATT_SI, wet_lit_ATT, wet_lit_ATT_2, lit_def_fx: LitSpecularMaterial Specular (TexEnvMap envmap_wet), SpecularityMask, SelfIllumination(Mask)")]
    [Provenance(ProvenanceKind.Estimated, "The specular term is drawn as the map Shaders' env maps are (env texture by the camera-space reflection, added through the mask's alpha)")]
    private static Dictionary<string, WetInputs> WetMaterials(JsonElement root)
    {
        var result = new Dictionary<string, WetInputs>(StringComparer.OrdinalIgnoreCase);
        if (!root.TryGetProperty("extras", out JsonElement ex) || !ex.TryGetProperty("svmap", out JsonElement svmap) ||
            !svmap.TryGetProperty("wetSkins", out JsonElement wet) || wet.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (JsonProperty m in wet.EnumerateObject())
        {
            Vector3? colour = null;
            if (m.Value.TryGetProperty("envColor", out JsonElement c) && c.ValueKind == JsonValueKind.Array && c.GetArrayLength() == 3)
            {
                colour = new Vector3(c[0].GetSingle(), c[1].GetSingle(), c[2].GetSingle());
            }

            string? env = MaterialsDoc.Str(m.Value, "env");
            string? mask = MaterialsDoc.Str(m.Value, "specMask");
            result[m.Name] = new WetInputs(
                env is not null && mask is not null ? env : null,
                env is not null && mask is not null ? colour ?? Vector3.Zero : null,
                env is not null ? mask : null,
                MaterialsDoc.Str(m.Value, "selfIllum"),
                MaterialsDoc.Str(m.Value, "selfIllumMask"));
        }

        return result;
    }

    /// <summary>The mesh's own materials as the character loader reads them (diffuse, self-illumination, blending).</summary>
    private static Dictionary<string, MaterialEntry> OwnMaterials(JsonElement root)
    {
        var result = new Dictionary<string, MaterialEntry>(StringComparer.OrdinalIgnoreCase);
        var images = new List<string?>();
        if (root.TryGetProperty("images", out JsonElement imgs))
        {
            foreach (JsonElement i in imgs.EnumerateArray())
            {
                images.Add(i.TryGetProperty("uri", out JsonElement u) ? u.GetString() : null);
            }
        }

        var textures = new List<int>();
        if (root.TryGetProperty("textures", out JsonElement texs))
        {
            foreach (JsonElement t in texs.EnumerateArray())
            {
                textures.Add(t.TryGetProperty("source", out JsonElement src) ? src.GetInt32() : -1);
            }
        }

        if (!root.TryGetProperty("materials", out JsonElement mats))
        {
            return result;
        }

        foreach (JsonElement m in mats.EnumerateArray())
        {
            string name = m.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "";
            string? texture = null;
            if (m.TryGetProperty("pbrMetallicRoughness", out JsonElement pbr) && pbr.TryGetProperty("baseColorTexture", out JsonElement bct))
            {
                int ti = bct.GetProperty("index").GetInt32();
                int ii = ti >= 0 && ti < textures.Count ? textures[ti] : -1;
                texture = ii >= 0 && ii < images.Count ? images[ii] : null;
            }

            JsonElement ex = m.TryGetProperty("extras", out JsonElement x) ? x : default;
            bool hasEx = ex.ValueKind == JsonValueKind.Object;
            string mode = m.TryGetProperty("alphaMode", out JsonElement am) ? am.GetString() ?? "" : "";
            result[name] = new MaterialEntry
            {
                Name = name,
                Texture = texture,
                SelfIllum = hasEx ? MaterialsDoc.Str(ex, "scct_self_illum") : null,
                SelfIllumMask = hasEx ? MaterialsDoc.Str(ex, "scct_self_illum_mask") : null,
                Masked = mode == "MASK",
                Translucent = mode == "BLEND",
                TwoSided = m.TryGetProperty("doubleSided", out JsonElement ds) && ds.GetBoolean(),
            };
        }

        return result;
    }
}
