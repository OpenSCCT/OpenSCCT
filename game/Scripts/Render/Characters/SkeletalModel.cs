using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using OpenScct.Core;
using OpenScctGame.Render.Data;
using OpenScctGame.Render.Gltf;
using OpenScctGame.Render.Materials;

namespace OpenScctGame.Render.Characters;

/// <summary>
/// A skeletal mesh of the shared packs with its sequences, actor-lit and posed by <see cref="Ue2PoseApplier"/>. Placed
/// as in UE2: Location + PrePivot, Rotation, then the mesh's RotOrigin and scale. docs/RENDERING.md#characters.
/// </summary>
public sealed class SkeletalModel : OpenScctGame.Views.IFirstPersonRigModel
{
    private readonly List<MeshInstance3D> _meshes = [];
    private readonly List<(MeshInstance3D Mesh, int Surface, string Name, Material? Own)> _surfaces = [];

    private SkeletalModel(Node3D root, Node3D pivot, Skeleton3D skeleton, AnimSampler sampler, FRotator rotOrigin, Vector3 meshScale)
    {
        Root = root;
        Pivot = pivot;
        Skeleton = skeleton;
        Sampler = sampler;
        RotOrigin = rotOrigin;
        MeshScale = meshScale;
    }

    /// <summary>Extra culling margin of skinned meshes, in metres.</summary>
    public const float CullMargin = 64f;

    /// <summary>The actor node: placed at Location + PrePivot with the actor's rotation.</summary>
    public Node3D Root { get; }

    /// <summary>The mesh node under <see cref="Root"/>: RotOrigin and scale.</summary>
    public Node3D Pivot { get; }

    public Skeleton3D Skeleton { get; }
    public bool SampleClip(string name, float frame)
    {
        if (!Sampler.Play(name, loop: false, frame: frame)) return false;
        Pose(); return true;
    }
    public Transform3D BonePose(int bone) => CurrentBonePose(bone);

    /// <summary>Original package bone order, retained through glTF import for pawn BoneMirrors indices.</summary>
    public IReadOnlyList<string> PackageBones => _template?.PackageBones ?? Array.Empty<string>();

    /// <summary>Current bone pose before Skeleton3D's deferred per-frame update.</summary>
    public Transform3D CurrentBonePose(int bone)
    {
        Transform3D pose = Skeleton.GetBonePose(bone);
        for (int parent = Skeleton.GetBoneParent(bone); parent >= 0; parent = Skeleton.GetBoneParent(parent))
            pose = Skeleton.GetBonePose(parent) * pose;
        return pose;
    }

    public AnimSampler Sampler { get; private set; }

    public void ApplyAnimations(OpenScct.Animation.AnimationProject? project, string? target = null)
    {
        if (project is null || _template is null || ReferenceEquals(_studioProject, project)) return;
        _studioProject = project;
        string glb = _template.Glb;
        target ??= Path.GetFileName(Path.GetDirectoryName(glb)) + "." + Path.GetFileNameWithoutExtension(glb);
        Sampler = Sampler.WithBindings(project, target);
    }
    private OpenScct.Animation.AnimationProject? _studioProject;

    public IReadOnlyList<MeshInstance3D> Meshes => _meshes;

    public FRotator RotOrigin { get; }

    public Vector3 MeshScale { get; }

    /// <summary>The shared folder of a skeletal mesh asset path such as <c>SPerso.ATT_01</c>.</summary>
    public static string? FindGlb(string asset, string? sharedRoot = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(asset);
        sharedRoot ??= DefaultSharedRoot();
        int dot = asset.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0)
        {
            return null;
        }

        string path = Path.Combine(sharedRoot, "chars", asset[..dot], asset[(dot + 1)..] + ".glb");
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Finds a mesh the map places: its own copy (<c>render/chars/&lt;Package&gt;/&lt;Mesh&gt;.glb</c>), else the
    /// shared one.
    /// </summary>
    public static string? FindMapGlb(string asset, string? mapFolder, string? sharedRoot = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(asset);
        if (!string.IsNullOrEmpty(mapFolder) && FindGlb(asset, Path.Combine(mapFolder, "render")) is { } own)
        {
            return own;
        }

        return FindGlb(asset, sharedRoot);
    }

    /// <summary>The shared folder next to the executable for an export, else the project's .content/shared.</summary>
    public static string DefaultSharedRoot()
    {
        // An installed build: the content the launcher built (--svm-content).
        if (OpenScct.Server.ContentPaths.Shared is { } content)
        {
            return content;
        }

        string executableDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".";
        string beside = Path.Combine(executableDir, "shared");
        if (OS.HasFeature("template") && Directory.Exists(beside))
        {
            return Path.GetFullPath(beside);
        }

        string projectDir = ProjectSettings.GlobalizePath("res://");
        return Path.GetFullPath(Path.Combine(projectDir, "..", ".content", "shared"));
    }

    /// <summary>
    /// Loads a model. Each file is read once. Later loads copy its scene and share its meshes, materials and clips.
    /// <paramref name="animationsFrom"/> gives an outfit's model another mesh's clips, matched by bone name.
    /// </summary>
    public static SkeletalModel Load(string glbPath, string? animationsFrom = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(glbPath);
        Template template = TemplateOf(glbPath, animationsFrom);
        var scene = (Node3D)template.Scene.Duplicate();
        Skeleton3D skeleton = FindFirst<Skeleton3D>(scene) ?? throw new InvalidDataException($"{glbPath}: no skeleton");
        string name = Path.GetFileNameWithoutExtension(glbPath);
        var root = new Node3D { Name = name };
        var pivot = new Node3D { Name = "Mesh", Transform = new Transform3D(UeSpace.RotationToGodot(template.RotOrigin), Vector3.Zero) };
        root.AddChild(pivot);
        pivot.AddChild(scene);
        pivot.Scale = UeSpace.DirectionToGodot(new FVector(template.MeshScale.X, template.MeshScale.Y, template.MeshScale.Z));
        var model = new SkeletalModel(root, pivot, skeleton, template.Sampler.For(skeleton), template.RotOrigin, template.MeshScale)
        {
            _template = template,
        };
        foreach (MeshInstance3D mesh in FindAll<MeshInstance3D>(scene))
        {
            mesh.ExtraCullMargin = CullMargin;
            if (!template.Warm && (template.CullBounds ??= new AnimatedCullBounds(template.Sampler)).TryGet(mesh, skeleton, out Aabb bounds))
            {
                mesh.CustomAabb = bounds;
                mesh.ExtraCullMargin = 0f;
            }
            model._meshes.Add(mesh);
            if (mesh.Mesh is null)
            {
                continue;
            }

            for (int s = 0; s < mesh.Mesh.GetSurfaceCount(); s++)
            {
                string? matName = mesh.Mesh.SurfaceGetMaterial(s)?.ResourceName;
                model._surfaces.Add((mesh, s, matName ?? "", mesh.GetSurfaceOverrideMaterial(s)));
            }
        }

        // Characters are warm (HeatIntensity 1). Views set the EMF values from the pawn's state.
        if (template.Warm)
        {
            model.SetVision(new Vector4(RenderK.PawnHeatIntensity, RenderK.DefaultHeatOpacity, 0f, 1f));
        }

        return model;
    }

    private static Template TemplateOf(string glbPath, string? animationsFrom)
    {
        string key = Path.GetFullPath(glbPath) + (animationsFrom is null ? "" : "|" + Path.GetFullPath(animationsFrom));
        if (s_templates.TryGetValue(key, out Template? template) && GodotObject.IsInstanceValid(template.Scene))
        {
            Reused++;
            return template;
        }

        template = BuildTemplate(glbPath, animationsFrom is null ? null : TemplateOf(animationsFrom, null));
        s_templates[key] = template;
        FilesRead++;
        return template;
    }

    /// <summary>Model files read, for the frame-time smoke. Main thread.</summary>
    public static int FilesRead { get; private set; }

    public static int Reused { get; private set; }

    /// <summary>The bone names of <paramref name="glbPath"/>'s package, in its order (read once, as <see cref="Load"/> does).</summary>
    public static IReadOnlyList<string> PackageBonesOf(string glbPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(glbPath);
        return TemplateOf(glbPath, null).PackageBones;
    }

    /// <summary>Models read so far, by full path and the path of the mesh whose clips they play.</summary>
    private static readonly Dictionary<string, Template> s_templates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Frees the kept scenes at exit.</summary>
    public static void ReleaseTemplates()
    {
        foreach (Template t in s_templates.Values)
        {
            if (GodotObject.IsInstanceValid(t.Scene))
            {
                t.Scene.Free();
            }
        }

        s_templates.Clear();
        TextureCache.ReleaseShared();
    }

    private sealed record Template(Node3D Scene, AnimSampler Sampler, FRotator RotOrigin, Vector3 MeshScale, bool Warm,
        string Folder, MaterialCompiler Compiler, Dictionary<string, MaterialEntry> Materials)
    {
        public string[] PackageBones { get; init; } = [];
        public string Glb { get; init; } = "";
        /// <summary>The materials' textures, by URI under <see cref="Folder"/> or full path.</summary>
        public TextureCache? Textures { get; init; }
        /// <summary>Materials made for skins (UE2 Skins[]) over a slot, by the slot's own material and the skin.</summary>
        public Dictionary<(string Own, string Skin), Material?> Swaps { get; } = new();
        public AnimatedCullBounds? CullBounds { get; set; }

        /// <summary>
        /// <paramref name="own"/>'s material with the texture of material <paramref name="skin"/>
        /// (textures/Package_Name.png). Null when that was not exported.
        /// </summary>
        public Material? Swap(string own, string skin)
        {
            if (Swaps.TryGetValue((own, skin), out Material? made))
            {
                return made;
            }

            // Map-authored skins can carry a complete shader, such as the PS2 terminal's moving liquid.
            Materials.TryGetValue(skin, out MaterialEntry? authoredSkin);
            if (authoredSkin is null)
                foreach (MaterialEntry candidate in Materials.Values)
                    if (string.Equals(candidate.Source, skin, StringComparison.OrdinalIgnoreCase))
                    {
                        authoredSkin = candidate;
                        break;
                    }
            if (authoredSkin is not null)
            {
                made = Compiler.Build(authoredSkin, LightSource.Actor);
                Swaps[(own, skin)] = made;
                return made;
            }

            string uri = "textures/" + skin.Replace('.', '_') + ".png";
            made = Materials.TryGetValue(own, out MaterialEntry? entry) && File.Exists(Path.Combine(Folder, uri))
                ? Compiler.Build(new MaterialEntry
                {
                    Name = skin,
                    Texture = uri,
                    // The ROF screen changes its emissive image along with its diffuse image.
                    SelfIllum = IsFireModeScreen(skin) ? uri : entry.SelfIllum,
                    SelfIllumMask = IsFireModeScreen(skin) ? uri : entry.SelfIllumMask,
                    SpecMask = entry.SpecMask,
                    EnvColor = entry.EnvColor,
                    EnvTexture = entry.EnvTexture,
                    EnvWorld = entry.EnvWorld,
                    Unlit = entry.Unlit,
                    NormalTexture = entry.NormalTexture,
                    Masked = entry.Masked,
                    Translucent = entry.Translucent,
                    TwoSided = entry.TwoSided,
                }, LightSource.Actor)
                : null;
            Swaps[(own, skin)] = made;
            return made;
        }

        /// <summary>
        /// <paramref name="own"/>'s material with a map outfit's texture (full path) as its diffuse. Keeps the name, so
        /// the vision lookup still finds its heat and EMF skins. Null when the slot or file is missing.
        /// </summary>
        public Material? Outfit(string own, string texturePath)
        {
            string key = "outfit:" + texturePath;
            if (Swaps.TryGetValue((own, key), out Material? made))
            {
                return made;
            }

            // The texture cache resolves URIs under the model's folder. A full path stays as it is.
            made = Materials.TryGetValue(own, out MaterialEntry? e) && (File.Exists(texturePath) || Textures?.Holds(texturePath) == true)
                ? Compiler.Build(new MaterialEntry
                {
                    Name = e.Name, Source = e.Source, Texture = texturePath, NormalTexture = e.NormalTexture, Masked = e.Masked,
                    Translucent = e.Translucent, TwoSided = e.TwoSided, Unlit = e.Unlit, SelfIllum = e.SelfIllum,
                    SelfIllumMask = e.SelfIllumMask, SpecMask = e.SpecMask, EnvColor = e.EnvColor, EnvTexture = e.EnvTexture,
                    EnvWorld = e.EnvWorld, UvAnim = e.UvAnim, ListBlend = e.ListBlend,
                }, LightSource.Actor)
                : null;
            Swaps[(own, key)] = made;
            return made;
        }

        /// <summary>
        /// <paramref name="own"/>'s material with its camo diffuse (textures/cosmetic_&lt;pattern&gt;_&lt;own texture
        /// file&gt;). Null when that was not built.
        /// </summary>
        public Material? Cosmetic(string own, string pattern)
        {
            string key = "cosmetic:" + pattern;
            if (Swaps.TryGetValue((own, key), out Material? made))
            {
                return made;
            }

            made = null;
            if (Materials.TryGetValue(own, out MaterialEntry? e) && e.Texture is { } texture)
            {
                bool ownColour = pattern == PawnCosmetics.OwnSuit;
                string uri = "textures/cosmetic_" + (ownColour ? PawnCosmetics.OwnSuitFinish : pattern) + "_" + Path.GetFileName(texture);
                if (File.Exists(Path.Combine(Folder, uri)))
                {
                    made = Compiler.Build(new MaterialEntry
                    {
                        Name = e.Name + "+" + pattern, Source = e.Source, Texture = uri, NormalTexture = e.NormalTexture, Masked = e.Masked, Translucent = e.Translucent,
                        TwoSided = e.TwoSided, Unlit = e.Unlit, SelfIllum = e.SelfIllum, SelfIllumMask = e.SelfIllumMask, SpecMask = e.SpecMask,
                        EnvColor = e.EnvColor, EnvTexture = e.EnvTexture, EnvWorld = e.EnvWorld,
                        UvAnim = e.UvAnim, ListBlend = e.ListBlend,
                    }, LightSource.Actor);
                    if (made is ShaderMaterial shiny)
                    {
                        // Camos are painted in screen colours. svm_cosmetic_level brings them into the retail range, so
                        // pale ones do not clip.
                        shiny.SetShaderParameter(CamoParameter, true);
                        string maskPath = Path.ChangeExtension(Path.Combine(Folder, uri), ".mask.png");
                        if (File.Exists(maskPath))
                        {
                            using Image mask = Image.LoadFromFile(maskPath);
                            if (ownColour)
                            {
                                string other = "textures/cosmetic_" + PawnCosmetics.OwnSuitOther + "_" + Path.GetFileName(texture);
                                PawnCosmetics.MarkPainted(mask, Path.Combine(Folder, uri), Path.Combine(Folder, other));
                            }

                            mask.GenerateMipmaps();
                            shiny.SetShaderParameter("svm_finish_mask", ImageTexture.CreateFromImage(mask));
                        }

                        // svm_sheen: a gold mirror that stays bright in any light for golden and mastercraft, and
                        // glossy black lacquer that darkens in shadow for pyre.
                        if (pattern is "golden" or "mastercraft")
                        {
                            shiny.SetShaderParameter(SheenParameter, 1f);
                            shiny.SetShaderParameter(SheenTintParameter, new Vector3(1f, 0.8f, 0.36f));
                            shiny.SetShaderParameter(SheenMirrorParameter, 1f);
                        }
                        else if (pattern == "pyre")
                        {
                            shiny.SetShaderParameter(SheenParameter, 0.7f);
                            shiny.SetShaderParameter(SheenTintParameter, new Vector3(1f, 0.93f, 0.85f));
                        }
                    }
                }
            }

            Swaps[(own, key)] = made;
            return made;
        }

        /// <summary>The merc's face with another balaclava painted on. Null when this model has no such face.</summary>
        public Material? Headwear(string own, string cut)
        {
            string key = "balaclava:" + cut;
            if (Swaps.TryGetValue((own, key), out Material? made)) return made;
            if (own == PawnCosmetics.MercFace && Textures is { } textures && Materials.TryGetValue(own, out MaterialEntry? e) && e.Texture is { } uri &&
                textures.GetImage(uri) is { } face && face.GetWidth() == face.GetHeight() && face.GetWidth() >= 32)
            {
                using Image painted = PawnCosmetics.Paint(face, cut);
                painted.GenerateMipmaps();
                textures.Add(key, ImageTexture.CreateFromImage(painted));
                made = Compiler.Build(new MaterialEntry
                {
                    // The name keeps the face's heat and EMF skins. The EMF one shows no holes.
                    Name = e.Name + "+" + cut, Source = e.Source, Texture = key, NormalTexture = e.NormalTexture, Masked = e.Masked, Translucent = e.Translucent,
                    TwoSided = e.TwoSided, Unlit = e.Unlit, SelfIllum = e.SelfIllum, SelfIllumMask = e.SelfIllumMask, SpecMask = e.SpecMask,
                    EnvColor = e.EnvColor, EnvTexture = e.EnvTexture, EnvWorld = e.EnvWorld, UvAnim = e.UvAnim, ListBlend = e.ListBlend,
                }, LightSource.Actor);
                // The heat skin has the three retail holes in it: painted over with the same cut. Its mode stays.
                if (made is ShaderMaterial seen && Compiler.VisionOf(e)?.HeatTexture is { } heat && Compiler.Pack?.Textures.GetImage(heat) is { } warm &&
                    warm.GetWidth() == warm.GetHeight() && warm.GetWidth() >= 32)
                {
                    using Image cool = PawnCosmetics.PaintHeat(warm, cut);
                    cool.GenerateMipmaps();
                    seen.SetShaderParameter("tex_heat", ImageTexture.CreateFromImage(cool));
                }
            }

            Swaps[(own, key)] = made;
            return made;
        }

        /// <summary>The meshes made by <see cref="Split"/>, by source mesh and material.</summary>
        private Dictionary<(Mesh, string), MeshSplit?> Splits { get; } = new();

        /// <summary>
        /// Cuts a mesh in two: the surfaces drawing <paramref name="material"/>, and the rest. Made once per file. Null
        /// when either half would be empty.
        /// </summary>
        public MeshSplit? Split(Mesh? mesh, string material)
        {
            if (mesh is not ArrayMesh source)
            {
                return null;
            }

            if (Splits.TryGetValue((source, material), out MeshSplit? made))
            {
                return made;
            }

            var rest = new List<int>();
            var part = new List<int>();
            for (int s = 0; s < source.GetSurfaceCount(); s++)
            {
                (source.SurfaceGetMaterial(s)?.ResourceName == material ? part : rest).Add(s);
            }

            made = part.Count == 0 || rest.Count == 0 ? null : new MeshSplit(Pick(source, rest), [.. rest], Pick(source, part), [.. part]);
            Splits[(source, material)] = made;
            return made;
        }

        // The flags a surface keeps when copied: 8 bone weights and the custom channel formats.
        private static readonly Mesh.ArrayFormat KeptFlags = Mesh.ArrayFormat.FlagUse8BoneWeights | (Mesh.ArrayFormat)(((1L << 12) - 1) << 13);

        private static ArrayMesh Pick(ArrayMesh source, List<int> surfaces)
        {
            var made = new ArrayMesh { ResourceName = source.ResourceName, BlendShapeMode = source.BlendShapeMode };
            for (int b = 0; b < source.GetBlendShapeCount(); b++)
            {
                made.AddBlendShape(source.GetBlendShapeName(b));
            }

            foreach (int s in surfaces)
            {
                made.AddSurfaceFromArrays(source.SurfaceGetPrimitiveType(s), source.SurfaceGetArrays(s), source.SurfaceGetBlendShapeArrays(s), null, source.SurfaceGetFormat(s) & KeptFlags);
                int i = made.GetSurfaceCount() - 1;
                made.SurfaceSetMaterial(i, source.SurfaceGetMaterial(s));
                made.SurfaceSetName(i, source.SurfaceGetName(s));
            }

            return made;
        }
    }

    /// <summary>A mesh cut in two by material: each half with the source surface index of each of its surfaces.</summary>
    private sealed record MeshSplit(ArrayMesh Rest, int[] RestSurfaces, ArrayMesh Part, int[] PartSurfaces);

    // The per-mesh shader values a split-off part takes from its source. A property, because the static names below are
    // not set yet when a field here would be.
    private static StringName[] InstanceParameters => [TintParameter, GlowHueParameter, GameplayObjects.VisionActorParameter];

    /// <summary>
    /// Moves the surfaces drawing <paramref name="material"/> (such as SWeaponTex.1DEF_01) into their own mesh
    /// instances, so they can take a camo or tint apart from the rest. Returns those. Material slots keep their order.
    /// Call it right after <see cref="Load"/>, before any skin.
    /// </summary>
    public IReadOnlyList<MeshInstance3D> SplitPart(string material)
    {
        var parts = new List<MeshInstance3D>();
        if (_template is null)
        {
            return parts;
        }

        foreach (MeshInstance3D mesh in _meshes.ToArray())
        {
            if (mesh.Mesh is null)
            {
                continue;
            }

            if (_template.Split(mesh.Mesh, material) is not { } split)
            {
                bool all = mesh.Mesh.GetSurfaceCount() > 0;
                for (int s = 0; s < mesh.Mesh.GetSurfaceCount(); s++)
                {
                    all &= mesh.Mesh.SurfaceGetMaterial(s)?.ResourceName == material;
                }

                if (all)
                {
                    parts.Add(mesh);
                }

                continue;
            }

            var part = new MeshInstance3D
            {
                Name = mesh.Name + "_" + material.Replace('.', '_'),
                Mesh = split.Part,
                Skin = mesh.Skin,
                Skeleton = mesh.Skeleton,
                Transform = mesh.Transform,
                ExtraCullMargin = mesh.ExtraCullMargin,
                CastShadow = mesh.CastShadow,
                Layers = mesh.Layers,
                Transparency = mesh.Transparency,
                MaterialOverlay = mesh.MaterialOverlay,
            };
            mesh.GetParent().AddChild(part);
            foreach (StringName p in InstanceParameters)
            {
                Variant value = OpenScctGame.Render.InstanceParams.Get(mesh, p);
                if (value.VariantType != Variant.Type.Nil)
                {
                    OpenScctGame.Render.InstanceParams.Set(part, p, value);
                }
            }

            // Overrides by surface index in the source mesh, to lay on the two halves.
            var overrides = new Material?[mesh.Mesh.GetSurfaceCount()];
            for (int s = 0; s < overrides.Length; s++)
            {
                overrides[s] = mesh.GetSurfaceOverrideMaterial(s);
            }

            mesh.Mesh = split.Rest;
            var moved = new Dictionary<int, (MeshInstance3D, int)>();
            for (int i = 0; i < split.RestSurfaces.Length; i++)
            {
                mesh.SetSurfaceOverrideMaterial(i, overrides[split.RestSurfaces[i]]);
                moved[split.RestSurfaces[i]] = (mesh, i);
            }

            for (int i = 0; i < split.PartSurfaces.Length; i++)
            {
                part.SetSurfaceOverrideMaterial(i, overrides[split.PartSurfaces[i]]);
                moved[split.PartSurfaces[i]] = (part, i);
            }

            // Update the list in place, so material slots keep their order (UE2 Skins indices).
            for (int e = 0; e < _surfaces.Count; e++)
            {
                (MeshInstance3D m, int s, string name, Material? own) = _surfaces[e];
                if (ReferenceEquals(m, mesh))
                {
                    (MeshInstance3D to, int index) = moved[s];
                    _surfaces[e] = (to, index, name, own);
                }
            }

            _meshes.Add(part);
            parts.Add(part);
        }

        return parts;
    }

    /// <summary>A model file read and turned into a scene ahead of <see cref="BuildTemplate"/>.</summary>
    private sealed record Prefetched(GlbDocument Glb, bool Authored, Dictionary<string, MaterialEntry> Materials, Node3D Scene);

    private static readonly Dictionary<string, System.Threading.Tasks.Task<Prefetched>> s_prefetched = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>SVM_MODEL_THREADS=0 reads every model on the main thread, one after another (measurement).</summary>
    private static readonly bool s_prefetchThreads = System.Environment.GetEnvironmentVariable("SVM_MODEL_THREADS") != "0";

    /// <summary>
    /// Starts reading model files on worker threads, which is most of a load. <see cref="Load"/> takes each and builds
    /// its materials on the main thread. Known and missing paths are skipped.
    /// </summary>
    public static void Prefetch(IEnumerable<string?> glbPaths)
    {
        if (!s_prefetchThreads) return;
        foreach (string? path in glbPaths)
        {
            if (path is null || !File.Exists(path)) continue;
            string key = Path.GetFullPath(path);
            if (s_prefetched.ContainsKey(key)) continue;
            if (s_templates.TryGetValue(key, out Template? template) && GodotObject.IsInstanceValid(template.Scene)) continue;
            s_prefetched[key] = System.Threading.Tasks.Task.Run(() => Read(key));
        }
    }

    private static Prefetched Read(string glbPath)
    {
        GlbDocument glb = GlbDocument.Load(glbPath);
        try
        {
            bool authored = AuthoredAnimationTracks.IsConverted(glb);
            Dictionary<string, MaterialEntry> materials = ReadMaterials(glb.Root);
            return new Prefetched(glb, authored, materials, ImportScene(glbPath, glb.Root, materials, authored));
        }
        catch
        {
            glb.Dispose();
            throw;
        }
    }

    private static Template BuildTemplate(string glbPath, Template? clipsFrom)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        Prefetched? ahead = null;
        if (clipsFrom is null && s_prefetched.Remove(Path.GetFullPath(glbPath), out System.Threading.Tasks.Task<Prefetched>? reading))
        {
            try
            {
                ahead = reading.GetAwaiter().GetResult();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                // Read again below, where the failure is reported as for any model.
            }
        }

        using GlbDocument glb = ahead?.Glb ?? GlbDocument.Load(glbPath);
        long parsed = System.Diagnostics.Stopwatch.GetTimestamp();
        bool authored = ahead?.Authored ?? (clipsFrom is null && AuthoredAnimationTracks.IsConverted(glb));
        Dictionary<string, MaterialEntry> materials = ahead?.Materials ?? ReadMaterials(glb.Root);
        Node3D scene = ahead?.Scene ?? ImportScene(glbPath, glb.Root, materials, authored);
        long generated = System.Diagnostics.Stopwatch.GetTimestamp();
        Skeleton3D skeleton = FindFirst<Skeleton3D>(scene) ?? throw new InvalidDataException($"{glbPath}: no skeleton");
        var animations = authored ? AuthoredAnimationTracks.Read(glb, skeleton) : new List<(string, Animation)>();
        if (FindFirst<AnimationPlayer>(scene) is { } player)
        {
            foreach (StringName animName in player.GetAnimationList())
            {
                animations.Add((animName.ToString(), player.GetAnimation(animName)));
            }

            // The player never drives the pose: the sampler and the pose applier do.
            player.GetParent()?.RemoveChild(player);
            player.Free();
        }

        if (clipsFrom is not null)
        {
            // The team's clips drive an outfit's model. Its own are not the team's moves.
            animations.Clear();
            foreach (string clip in clipsFrom.Sampler.ClipNames)
            {
                animations.Add((clip, clipsFrom.Sampler.Find(clip)!.Animation));
            }
        }

        FRotator rotOrigin = default;
        Vector3 meshScale = Vector3.One;
        var packageBones = new List<string>();
        {
            ReadExtras(glb.Root, ref rotOrigin, ref meshScale);
            if (glb.Root.TryGetProperty("skins", out JsonElement skins) && skins.GetArrayLength() > 0)
            {
                JsonElement nodes = glb.Root.GetProperty("nodes");
                foreach (JsonElement joint in skins[0].GetProperty("joints").EnumerateArray())
                    packageBones.Add(nodes[joint.GetInt32()].GetProperty("name").GetString() ?? "");
            }
        }

        long compiling = System.Diagnostics.Stopwatch.GetTimestamp();
        // Shared: the gun, arms and outfit models of a package name the same PNGs, made once for all of them.
        var textures = new TextureCache(Path.GetDirectoryName(glbPath) ?? ".") { Shared = true };
        // shared/chars/<Package>/<Mesh>.glb: the render pack (heat and EMF skins) is shared/render.
        string? shared = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(glbPath))));
        var compiler = new MaterialCompiler(new MaterialsDoc(), textures)
        {
            // A map's own mesh (render/chars) has no render pack beside it: an outfit model takes its team's.
            Pack = clipsFrom?.Compiler.Pack ?? (shared is null ? null : RenderPack.Load(shared)),
            VisionLookup = VisionLookup.SkinBase,
            // Character models carry OpenSCCT's cosmetics (tints, light hues, camos).
            Cosmetics = true,
            // An outfit's materials have no heat or EMF skins, so make masks from the stock mesh it stands in for.
            OwnVision = clipsFrom is null ? null : name => OutfitSkins.For(glbPath, clipsFrom.Glb)?.Vision(name),
            // Stock first-person sleeves share the weapon's all-black EMF modifier. Without this, cloth would show as a
            // white weapon silhouette.
            EmfOverride = glbPath.Replace('\\', '/').Contains("/SWeaponFirst/", StringComparison.OrdinalIgnoreCase)
                ? name => name.StartsWith("SWeaponTex.1DEF_", StringComparison.OrdinalIgnoreCase)
                    ? (s_fabricVision ??= new VisionMasks(Flat(.25f), Flat(1f))).Emf : null
                : null,
        };

        // The PNGs of the materials built below, decoded on worker threads first (textures are made here).
        var wanted = new List<(string Uri, bool Mipmaps)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (MeshInstance3D mesh in FindAll<MeshInstance3D>(scene))
        {
            for (int s = 0; s < (mesh.Mesh?.GetSurfaceCount() ?? 0); s++)
            {
                if (mesh.Mesh!.SurfaceGetMaterial(s)?.ResourceName is { } name && seen.Add(name) &&
                    materials.TryGetValue(name, out MaterialEntry? entry))
                {
                    wanted.AddRange(compiler.TexturesOf(entry));
                    if (entry.NormalTexture is { } normal) wanted.Add((normal, true));
                }
            }
        }

        textures.Prefetch(wanted);
        foreach (MeshInstance3D mesh in FindAll<MeshInstance3D>(scene))
        {
            // The pose moves vertices far from the rest pose the box is made of. Without a margin SteeE's crane is
            // culled while in view.
            mesh.ExtraCullMargin = CullMargin;
            if (mesh.Mesh is null)
            {
                continue;
            }

            for (int s = 0; s < mesh.Mesh.GetSurfaceCount(); s++)
            {
                string? matName = mesh.Mesh.SurfaceGetMaterial(s)?.ResourceName;
                if (matName is not null && materials.TryGetValue(matName, out MaterialEntry? entry))
                {
                    mesh.SetSurfaceOverrideMaterial(s, compiler.Build(entry, LightSource.Actor));
                }
            }
        }

        // A texture the materials did not ask for after all (a self-illum image of an unlit pass) is not kept.
        textures.DropPrefetched();

        OpenScctGame.Diagnostics.LoadTimer.Glb(glbPath,
            System.Diagnostics.Stopwatch.GetElapsedTime(started, parsed).TotalMilliseconds,
            System.Diagnostics.Stopwatch.GetElapsedTime(parsed, generated).TotalMilliseconds,
            System.Diagnostics.Stopwatch.GetElapsedTime(compiling).TotalMilliseconds, textures.Count);
        bool warm = clipsFrom is not null ||
            string.Equals(Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(glbPath))), "SPerso", StringComparison.OrdinalIgnoreCase);
        return new Template(scene, new AnimSampler(skeleton, animations), rotOrigin, meshScale, warm,
            Path.GetDirectoryName(Path.GetFullPath(glbPath)) ?? ".", compiler, materials)
        {
            PackageBones = packageBones.ToArray(),
            Glb = Path.GetFullPath(glbPath),
            Textures = textures,
        };
    }

    /// <summary>
    /// Imports the glTF scene with a 1x1 stand-in for each image, since our materials load the same PNGs themselves.
    /// Imports it again unchanged if a surface would keep the importer's own material.
    /// </summary>
    private static Node3D ImportScene(string glbPath, JsonElement root, Dictionary<string, MaterialEntry> materials, bool authored)
    {
        if (ForImport(glbPath, root, authored) is { } stripped)
        {
            if (Import(glbPath, stripped, authored, out _) is { } scene)
            {
                if (AllReplaced(scene, materials))
                {
                    return scene;
                }

                scene.Free();
            }
        }

        return Import(glbPath, null, authored, out Error error) ?? throw new InvalidDataException($"{glbPath}: glTF load failed ({error})");
    }

    private static Node3D? Import(string glbPath, byte[]? bytes, bool authored, out Error error)
    {
        using var document = new GltfDocument();
        // Clips already have the original key times. Godot's 30 Hz bake would miss their sharp changes (8 Hz death
        // clips).
        using var state = new GltfState { CreateAnimations = !authored };
        if (bytes is null)
        {
            error = document.AppendFromFile(glbPath, state);
        }
        else
        {
            // AppendFromFile also sets this name, from which the scene and meshes are named.
            state.FileName = Path.GetFileNameWithoutExtension(glbPath);
            error = document.AppendFromBuffer(bytes, Path.GetDirectoryName(glbPath) ?? "", state);
        }

        if (error != Error.Ok)
        {
            return null;
        }

        Node? generated = document.GenerateScene(state);
        if (generated is Node3D scene)
        {
            return scene;
        }

        generated?.Free();
        return null;
    }

    /// <summary>True when every surface with a material gets a Faithful one (BuildTemplate's rule).</summary>
    private static bool AllReplaced(Node3D scene, Dictionary<string, MaterialEntry> materials)
    {
        foreach (MeshInstance3D mesh in FindAll<MeshInstance3D>(scene))
        {
            for (int s = 0; s < (mesh.Mesh?.GetSurfaceCount() ?? 0); s++)
            {
                if (mesh.Mesh!.SurfaceGetMaterial(s) is { } material && !materials.ContainsKey(material.ResourceName))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static string? s_pixelUri;

    /// <summary>
    /// The .glb stripped for Godot's importer: 1x1 images (left alone when the file names an image format extension)
    /// and, with <paramref name="authored"/>, no animations or data behind the last mesh or skin accessor. The importer
    /// would decode every clip (339 for the stock spy). Null when nothing changes.
    /// </summary>
    private static byte[]? ForImport(string glbPath, JsonElement root, bool authored)
    {
        bool extensions = root.TryGetProperty("extensionsUsed", out JsonElement used) && used.ValueKind == JsonValueKind.Array &&
            used.GetArrayLength() > 0;
        bool images = root.TryGetProperty("images", out JsonElement imageList) && imageList.ValueKind == JsonValueKind.Array &&
            imageList.GetArrayLength() > 0;
        if (images && extensions)
        {
            foreach (JsonElement e in used.EnumerateArray())
            {
                if (e.GetString() is "KHR_texture_basisu" or "EXT_texture_webp" or "EXT_texture_avif" or "MSFT_texture_dds"
                    or "KHR_materials_pbrSpecularGlossiness")
                {
                    images = false;
                }
            }
        }

        bool clips = authored && root.TryGetProperty("animations", out JsonElement clipList) && clipList.ValueKind == JsonValueKind.Array &&
            clipList.GetArrayLength() > 0;
        if (!images && !clips)
        {
            return null;
        }

        // The converter writes mesh and skin data first and clips last. Cut nothing when a kept image or an extension
        // could use the rest.
        int keepAccessors = -1, keepViews = -1;
        if (clips && !extensions && (images || !root.TryGetProperty("images", out _)))
        {
            UsedByGeometry(root, out keepAccessors, out keepViews);
        }

        byte[] file = File.ReadAllBytes(glbPath);
        ReadOnlySpan<byte> span = file;
        if (span.Length < 20 || System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(span) != 0x46546C67 ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(span[16..]) != 0x4E4F534A)
        {
            return null;
        }

        int jsonLength = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(span[12..]);
        if (jsonLength <= 0 || 20 + jsonLength > span.Length)
        {
            return null;
        }

        // The byte ranges of the root values to replace, in file order.
        ReadOnlySpan<byte> json = span.Slice(20, jsonLength);
        var edits = new List<(int Start, int End, byte[] Put)>();
        var reader = new Utf8JsonReader(json);
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1)
            {
                continue;
            }

            bool isImages = images && reader.ValueTextEquals("images"u8);
            bool isClips = clips && reader.ValueTextEquals("animations"u8);
            int keep = reader.ValueTextEquals("accessors"u8) ? keepAccessors : reader.ValueTextEquals("bufferViews"u8) ? keepViews : -1;
            reader.Read();
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                reader.Skip();
                continue;
            }

            int start = (int)reader.TokenStartIndex;
            if (isImages || isClips)
            {
                reader.Skip();
                edits.Add((start, (int)reader.BytesConsumed, isImages ? ImageStubs(imageList) : "[]"u8.ToArray()));
            }
            else if (keep > 0)
            {
                // Everything after the last element kept, up to the closing bracket.
                int count = 0, cut = -1;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    reader.Skip();
                    if (++count == keep) cut = (int)reader.BytesConsumed;
                }

                if (cut >= 0 && count > keep) edits.Add((cut, (int)reader.TokenStartIndex, []));
            }
            else
            {
                reader.Skip();
            }
        }

        if (edits.Count == 0)
        {
            return null;
        }

        using var body = new MemoryStream(jsonLength);
        int at = 0;
        foreach ((int start, int end, byte[] put) in edits)
        {
            body.Write(json[at..start]);
            body.Write(put);
            at = end;
        }

        body.Write(json[at..]);
        int newLength = (int)body.Length;
        int padded = (newLength + 3) & ~3;
        int rest = span.Length - (20 + jsonLength);
        byte[] result = new byte[20 + padded + rest];
        Span<byte> output = result;
        span[..12].CopyTo(output);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(output[8..], (uint)result.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(output[12..], padded);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(output[16..], 0x4E4F534A);
        Span<byte> target = output.Slice(20, padded);
        body.GetBuffer().AsSpan(0, newLength).CopyTo(target);
        target[newLength..].Fill((byte)' ');
        span[(20 + jsonLength)..].CopyTo(output[(20 + padded)..]);
        return result;
    }

    /// <summary>How many accessors and buffer views the meshes and skins use, or -1 for an unexpected layout.</summary>
    private static void UsedByGeometry(JsonElement root, out int accessors, out int views)
    {
        accessors = views = -1;
        try
        {
            int last = -1;
            if (root.TryGetProperty("meshes", out JsonElement meshes))
            {
                foreach (JsonElement mesh in meshes.EnumerateArray())
                {
                    foreach (JsonElement prim in mesh.GetProperty("primitives").EnumerateArray())
                    {
                        foreach (JsonProperty attribute in prim.GetProperty("attributes").EnumerateObject()) last = Math.Max(last, attribute.Value.GetInt32());
                        if (prim.TryGetProperty("indices", out JsonElement indices)) last = Math.Max(last, indices.GetInt32());
                        if (prim.TryGetProperty("targets", out JsonElement targets))
                        {
                            foreach (JsonElement target in targets.EnumerateArray())
                            {
                                foreach (JsonProperty attribute in target.EnumerateObject()) last = Math.Max(last, attribute.Value.GetInt32());
                            }
                        }
                    }
                }
            }

            if (root.TryGetProperty("skins", out JsonElement skins))
            {
                foreach (JsonElement skin in skins.EnumerateArray())
                {
                    if (skin.TryGetProperty("inverseBindMatrices", out JsonElement bind)) last = Math.Max(last, bind.GetInt32());
                }
            }

            if (last < 0 || !root.TryGetProperty("accessors", out JsonElement list))
            {
                return;
            }

            int lastView = -1, index = 0;
            foreach (JsonElement accessor in list.EnumerateArray())
            {
                if (index++ > last) break;
                if (accessor.TryGetProperty("sparse", out _)) return;
                if (accessor.TryGetProperty("bufferView", out JsonElement view)) lastView = Math.Max(lastView, view.GetInt32());
            }

            accessors = last + 1;
            views = lastView + 1;
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            accessors = views = -1;
        }
    }

    /// <summary>An "images" array of 1x1 PNGs with the names of <paramref name="images"/>.</summary>
    private static byte[] ImageStubs(JsonElement images)
    {
        if (s_pixelUri is null)
        {
            using Image pixel = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
            s_pixelUri = "data:image/png;base64," + Convert.ToBase64String(pixel.SavePngToBuffer());
        }

        using var stub = new MemoryStream();
        var options = new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using (var writer = new Utf8JsonWriter(stub, options))
        {
            writer.WriteStartArray();
            foreach (JsonElement image in images.EnumerateArray())
            {
                writer.WriteStartObject();
                if (image.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String)
                {
                    writer.WriteString("name", name.GetString());
                }

                writer.WriteString("mimeType", "image/png");
                writer.WriteString("uri", s_pixelUri);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return stub.ToArray();
    }

    /// <summary>
    /// Puts skins over the mesh's own materials (UE2 Skins[]). <paramref name="skin"/> maps a surface's material name
    /// to its replacement, or null to keep it. A null <paramref name="skin"/> restores every surface.
    /// </summary>
    public int SetSkins(Func<string, Material?>? skin)
    {
        int replaced = 0;
        foreach ((MeshInstance3D mesh, int surface, string name, Material? own) in _surfaces)
        {
            Material? over = skin?.Invoke(name);
            SetSurfaceMaterial(mesh, surface, over ?? Base(mesh, surface, own));
            if (over is null)
            {
                _skinned.Remove((mesh, surface));
            }
            else
            {
                _skinned.Add((mesh, surface));
            }

            replaced += over is null ? 0 : 1;
        }

        return replaced;
    }

    // ---- OpenSCCT's own cosmetics (camo textures, tints, light hues) ----------------------------------------------

    /// <summary>Surfaces drawing a cosmetic camo under any skin: what a skin's end puts back instead of the mesh's own.</summary>
    private readonly Dictionary<(MeshInstance3D, int), Material> _cosmetic = [];
    private readonly HashSet<(MeshInstance3D, int)> _skinned = [];
    private readonly Dictionary<MeshInstance3D, string?> _cosmeticPatterns = [];
    private string? _headwear;

    private Material? Base(MeshInstance3D mesh, int surface, Material? own) =>
        _cosmetic.TryGetValue((mesh, surface), out Material? camo) ? camo : own;

    /// <summary>Draws a camo on every surface that has a texture for it. Skins still draw over it.</summary>
    public void SetCosmetic(string? pattern)
    {
        foreach (MeshInstance3D mesh in _meshes)
        {
            SetCosmetic(mesh, pattern);
        }
    }

    /// <summary>Paints another balaclava (<see cref="BalaclavaPaint"/>) on the merc's face. Null restores it.</summary>
    public void SetHeadwear(string? cut)
    {
        if (_template is null || _headwear == cut) return;
        _headwear = cut;
        foreach (MeshInstance3D mesh in _meshes) Redress(mesh);
    }

    /// <summary><see cref="SetCosmetic(string?)"/> on one mesh of the model.</summary>
    public void SetCosmetic(MeshInstance3D only, string? pattern)
    {
        if (_template is null || _cosmeticPatterns.GetValueOrDefault(only) == pattern)
        {
            return;
        }

        _cosmeticPatterns[only] = pattern;
        Redress(only);
    }

    private void Redress(MeshInstance3D only)
    {
        string? pattern = _cosmeticPatterns.GetValueOrDefault(only);
        IReadOnlyList<string> slots = Slots;
        var slotted = new HashSet<string>();
        foreach (int slot in _slotSkins.Keys)
        {
            if (slot < slots.Count)
            {
                slotted.Add(slots[slot]);
            }
        }

        foreach ((MeshInstance3D mesh, int surface, string name, Material? own) in _surfaces)
        {
            if (!ReferenceEquals(mesh, only))
            {
                continue;
            }

            _cosmetic.Remove((mesh, surface));
            if (((_headwear is null ? null : _template!.Headwear(name, _headwear)) ?? (pattern is null ? null : _template!.Cosmetic(name, pattern))) is { } camo)
            {
                _cosmetic[(mesh, surface)] = camo;
            }

            if (!_skinned.Contains((mesh, surface)) && !slotted.Contains(name))
            {
                SetSurfaceMaterial(mesh, surface, Base(mesh, surface, own));
            }
        }
    }

    /// <summary>Multiplies a colour over the painted parts of every mesh (svm_finish_mask). 0 is none.</summary>
    public void SetTint(Vector3 rgb, float strength)
    {
        foreach (MeshInstance3D mesh in _meshes)
        {
            SetTint(mesh, rgb, strength);
        }
    }

    /// <summary><see cref="SetTint(Vector3, float)"/> on one mesh of the model only.</summary>
    public static void SetTint(MeshInstance3D mesh, Vector3 rgb, float strength)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        OpenScctGame.Render.InstanceParams.Set(mesh, TintParameter, new Vector4(rgb.X, rgb.Y, rgb.Z, strength));
    }

    /// <summary>
    /// Recolours the self-illumination, keeping its brightness. <paramref name="diffuse"/> includes the textures (the
    /// goggle beams). Null restores the retail colour.
    /// </summary>
    public void SetGlowHue(LightTurn? turn, bool diffuse = false)
    {
        float mode = turn is { White: true } ? 2f : turn?.Pale is { } pale ? 3f + pale : 1f; // svm_glow_colour
        Vector4 value = turn is { } t ? new Vector4(t.Radians, mode, diffuse ? mode : 0f, 0f) : Vector4.Zero;
        foreach (MeshInstance3D mesh in _meshes)
        {
            Variant previous = OpenScctGame.Render.InstanceParams.Get(mesh, GlowHueParameter);
            value.W = previous.VariantType == Variant.Type.Vector4 ? previous.AsVector4().W : 0f;
            // Called every frame for every character (GoggleGlowView): written only when it changes.
            if (previous.VariantType == Variant.Type.Vector4 && previous.AsVector4() == value) continue;
            OpenScctGame.Render.InstanceParams.Set(mesh, GlowHueParameter, value);
        }
    }

    /// <summary>Keep the local weapon in foreground depth while retaining its material and surface ordering.</summary>
    public void SetFirstPersonDepth()
    {
        foreach (MeshInstance3D mesh in _meshes)
        {
            Variant previous = OpenScctGame.Render.InstanceParams.Get(mesh, GlowHueParameter);
            Vector4 value = previous.VariantType == Variant.Type.Vector4 ? previous.AsVector4() : Vector4.Zero;
            value.W = 1f;
            OpenScctGame.Render.InstanceParams.Set(mesh, GlowHueParameter, value);
        }
    }

    public static readonly StringName TintParameter = "svm_tint";
    public static readonly StringName CamoParameter = "svm_camo";
    public static readonly StringName SheenParameter = "svm_sheen";
    public static readonly StringName SheenTintParameter = "svm_sheen_tint";
    public static readonly StringName SheenMirrorParameter = "svm_sheen_mirror";
    public static readonly StringName GlowHueParameter = "svm_glow_hue";

    private Template? _template;
    private readonly Dictionary<int, string> _slotSkins = [];

    /// <summary>The mesh's material names by material slot (the UE2 Skins index): the surfaces' materials in order.</summary>
    public IReadOnlyList<string> Slots
    {
        get
        {
            var names = new List<string>();
            foreach ((_, _, string name, _) in _surfaces)
            {
                if (!names.Contains(name))
                {
                    names.Add(name);
                }
            }

            return names;
        }
    }

    /// <summary>
    /// Puts a skin (such as SWeaponTex.Armes.SI_rof_auto) over a material slot, as UE2 Skins[slot]. Null restores the
    /// slot. False when its texture was not exported.
    /// </summary>
    public bool SetSlotSkin(int slot, string? skin)
    {
        IReadOnlyList<string> slots = Slots;
        if (slot < 0 || slot >= slots.Count || _template is null)
        {
            return false;
        }

        // The mesh export names materials by package and name, without the groups.
        string? key = null;
        if (!string.IsNullOrEmpty(skin))
        {
            int first = skin.IndexOf('.', StringComparison.Ordinal), last = skin.LastIndexOf('.');
            key = first > 0 ? skin[..first] + skin[last..] : skin;
        }

        string own = slots[slot];
        if (key is not null && string.Equals(key, own, StringComparison.OrdinalIgnoreCase))
        {
            key = null;
        }

        if (_slotSkins.TryGetValue(slot, out string? current) ? current == key : key is null)
        {
            return true;
        }

        Material? over = key is null ? null : _template.Swap(own, key);
        foreach ((MeshInstance3D mesh, int surface, string name, Material? material) in _surfaces)
        {
            if (name == own)
            {
                SetSurfaceMaterial(mesh, surface, over ?? Base(mesh, surface, material));
            }
        }

        if (key is null)
        {
            _slotSkins.Remove(slot);
        }
        else
        {
            _slotSkins[slot] = key;
        }

        return over is not null || key is null;
    }

    /// <summary>The skin over a material slot (package and name), or null for the mesh's own.</summary>
    public string? SlotSkin(int slot) => _slotSkins.TryGetValue(slot, out string? key) ? key : null;

    /// <summary>
    /// Makes a map outfit's texture (full path) the surfaces' own diffuse. Skins and camo still draw over it. False
    /// when the surface or file is missing.
    /// </summary>
    public bool SetOutfitTexture(string surfaceMaterial, string texturePath)
    {
        if (_template?.Outfit(surfaceMaterial, texturePath) is not { } material)
        {
            return false;
        }

        for (int e = 0; e < _surfaces.Count; e++)
        {
            (MeshInstance3D mesh, int surface, string name, _) = _surfaces[e];
            if (name != surfaceMaterial)
            {
                continue;
            }

            _surfaces[e] = (mesh, surface, name, material);
            if (!_skinned.Contains((mesh, surface)))
            {
                SetSurfaceMaterial(mesh, surface, Base(mesh, surface, material));
            }
        }

        return true;
    }

    /// <summary>
    /// <see cref="SetOutfitTexture(string, string)"/> with a texture made in memory. No file may be named
    /// <paramref name="key"/>.
    /// </summary>
    public bool SetOutfitTexture(string surfaceMaterial, string key, Texture2D texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if (_template?.Textures is not { } textures)
        {
            return false;
        }

        textures.Add(key, texture);
        return SetOutfitTexture(surfaceMaterial, key);
    }

    public void Place(FVector location, FRotator rotation, FVector prePivot, float drawScale = 1f) =>
        Place(location, rotation, prePivot, new FVector(drawScale, drawScale, drawScale));

    /// <summary>
    /// Places the model. <paramref name="actorScale"/> = DrawScale x DrawScale3D, in the actor's own axes after the
    /// mesh's RotOrigin (Polar's wind sock has DrawScale3D 1, 1.5, 1).
    /// </summary>
    public void Place(FVector location, FRotator rotation, FVector prePivot, FVector actorScale)
    {
        Transform3D root = UeSpace.TransformToGodot(location + prePivot, rotation);
        if (Root.Transform != root) Root.Transform = root;
        // Scaled multiplies in the actor's axes, so DrawScale3D maps to Godot X, Z, Y as any direction does.
        Transform3D pivot = new Transform3D(UeSpace.RotationToGodot(RotOrigin), Vector3.Zero)
            .Scaled(UeSpace.DirectionToGodot(new FVector(MeshScale.X, MeshScale.Y, MeshScale.Z)))
            .Scaled(UeSpace.DirectionToGodot(actorScale));
        if (Pivot.Transform != pivot) Pivot.Transform = pivot;
    }

    /// <summary>Samples the current sequence and poses the skeleton.</summary>
    public void Pose() => Ue2PoseApplier.Apply(Sampler);

    private Vector4? _visionDrawn;
    private int _visionMeshCount;

    /// <summary>
    /// Sets HeatIntensity, HeatOpacity, EMF glow and EMFOpacity on every mesh. docs/RENDERING.md#vision-modes.
    /// </summary>
    public void SetVision(Vector4 vision)
    {
        // SplitPart can add a mesh after the first update, so a changed count resubmits to all.
        if (_visionDrawn == vision && _visionMeshCount == _meshes.Count)
        {
            return;
        }

        foreach (MeshInstance3D mesh in _meshes)
        {
            OpenScctGame.Render.InstanceParams.Set(mesh, GameplayObjects.VisionActorParameter, vision);
        }

        _visionDrawn = vision;
        _visionMeshCount = _meshes.Count;
    }

    private readonly CloakMaterials _cloakMaterials = new();
    private float _glass;
    private int _glassMeshCount;

    private void SetSurfaceMaterial(MeshInstance3D mesh, int surface, Material? material)
    {
        material ??= mesh.Mesh?.SurfaceGetMaterial(surface);
        mesh.SetSurfaceOverrideMaterial(surface, _glass > 0f && material is not null ? _cloakMaterials.Get(material) : material);
    }

    /// <summary>Draws the camo suit (docs/RENDERING.md#cloak). The amount is GlassEffect / 255. 0 is off.</summary>
    public void SetGlass(float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        if (amount == _glass && _glassMeshCount == _meshes.Count)
        {
            return;
        }

        bool on = amount > 0f;
        if (on != (_glass > 0f) || _glassMeshCount != _meshes.Count)
        {
            foreach (MeshInstance3D mesh in _meshes)
            {
                if (mesh.Mesh is null) continue;
                for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
                {
                    Material? material = mesh.GetSurfaceOverrideMaterial(surface) ?? mesh.Mesh.SurfaceGetMaterial(surface);
                    if (material is not null)
                        mesh.SetSurfaceOverrideMaterial(surface, on ? _cloakMaterials.Get(material) : _cloakMaterials.Original(material));
                }
            }
        }

        _glass = amount;
        _glassMeshCount = _meshes.Count;
        // Actor lighting occupies all 16 instance-uniform slots. Keep the fade on this model's own materials.
        _cloakMaterials.SetAmount(amount);
    }

    public void Light(ActorLightSet set)
    {
        foreach (MeshInstance3D mesh in _meshes)
        {
            ActorLighting.Apply(mesh, set);
        }
    }

    private static void ReadExtras(JsonElement root, ref FRotator rotOrigin, ref Vector3 meshScale)
    {
        if (!root.TryGetProperty("extras", out JsonElement extras) || !extras.TryGetProperty("svmap", out JsonElement sv))
        {
            return;
        }

        if (sv.TryGetProperty("rotOrigin", out JsonElement r) && r.GetArrayLength() >= 3)
        {
            rotOrigin = new FRotator(r[0].GetInt32(), r[1].GetInt32(), r[2].GetInt32());
        }

        if (sv.TryGetProperty("meshScale", out JsonElement s) && s.GetArrayLength() >= 3)
        {
            meshScale = new Vector3(s[0].GetSingle(), s[1].GetSingle(), s[2].GetSingle());
        }
    }

    private static Dictionary<string, MaterialEntry> ReadMaterials(JsonElement root)
    {
        var result = new Dictionary<string, MaterialEntry>(StringComparer.Ordinal);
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

            JsonElement ex = m.TryGetProperty("extras", out JsonElement e) ? e : default;
            string? normalTexture = null;
            if (m.TryGetProperty("normalTexture", out JsonElement nt))
            {
                int ti = nt.GetProperty("index").GetInt32();
                int ii = ti >= 0 && ti < textures.Count ? textures[ti] : -1;
                normalTexture = ii >= 0 && ii < images.Count ? images[ii] : null;
            }
            bool hasEx = ex.ValueKind == JsonValueKind.Object;
            if (hasEx && ex.TryGetProperty("scct_material_flags", out JsonElement nativeFlags))
            {
                MaterialEntry authored = MaterialsDoc.FromFlags(name, nativeFlags, MaterialsDoc.Str(ex, "scct_vision_source"));
                result[name] = authored;
                continue;
            }
            result[name] = new MaterialEntry
            {
                Name = name,
                Source = hasEx ? MaterialsDoc.Str(ex, "scct_vision_source") : null,
                Texture = texture,
                NormalTexture = normalTexture,
                // Older packs have only the diffuse of the three fire mode screens, which must glow without any light.
                SelfIllum = (hasEx ? MaterialsDoc.Str(ex, "scct_self_illum") : null)
                    ?? (IsFireModeScreen(name) ? texture : null),
                SelfIllumMask = hasEx ? MaterialsDoc.Str(ex, "scct_self_illum_mask") : null,
                SpecMask = hasEx ? MaterialsDoc.Str(ex, "scct_spec_mask") : null,
                EnvTexture = hasEx ? MaterialsDoc.Str(ex, "scct_env_texture") : null,
                EnvColor = hasEx && ex.TryGetProperty("scct_env_color", out JsonElement env)
                    && env.ValueKind == JsonValueKind.Array && env.GetArrayLength() >= 3
                    ? new Vector3(env[0].GetSingle(), env[1].GetSingle(), env[2].GetSingle()) : null,
                EnvWorld = hasEx && MaterialsDoc.Bool(ex, "scct_env_world"),
                Masked = m.TryGetProperty("alphaMode", out JsonElement am) && am.GetString() == "MASK",
                Translucent = m.TryGetProperty("alphaMode", out JsonElement ab) && ab.GetString() == "BLEND",
                TwoSided = m.TryGetProperty("doubleSided", out JsonElement ds) && ds.GetBoolean(),
            };
        }

        return result;
    }

    private static VisionMasks? s_fabricVision;

    private static ImageTexture Flat(float value)
    {
        using Image image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        image.Fill(new Color(value, value, value));
        return ImageTexture.CreateFromImage(image);
    }

    private static bool IsFireModeScreen(string name) => name is
        "SWeaponTex.SI_rof_single" or "SWeaponTex.SI_rof_burst" or "SWeaponTex.SI_rof_auto";

    private static T? FindFirst<T>(Node node)
        where T : Node
    {
        if (node is T t)
        {
            return t;
        }

        foreach (Node child in node.GetChildren())
        {
            if (FindFirst<T>(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static List<T> FindAll<T>(Node node)
        where T : Node
    {
        var list = new List<T>();
        void Walk(Node n)
        {
            if (n is T t)
            {
                list.Add(t);
            }

            foreach (Node child in n.GetChildren())
            {
                Walk(child);
            }
        }

        Walk(node);
        return list;
    }
}
