using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenScct.Net.Cosmetics;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Provenance;
using OpenScctGame.Render;
using OpenScctGame.Render.Characters;

namespace OpenScctGame.Views;

/// <summary>
/// The merc's first-person arms and weapon, placed at the camera and posed from the weapon's view model channels
/// (<see cref="ViewModelAnim"/>, <see cref="ViewModelPose"/>). Drawn only in first person with bDrawWeapon. Only reads
/// the simulation.
/// </summary>
public partial class FirstPersonView : Node3D
{
    private ViewModelPose _pose = new();
    private SkeletalModel? _model;
    private ChannelPoseApplier? _applier;
    private string? _asset;
    private float _relightClock;
    private readonly Dictionary<string, (SkeletalModel Model, ChannelPoseApplier Applier, IReadOnlyList<MeshInstance3D> Arms)> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private int _lastShot;
    private SWeaponDefense? _lastWeapon;
    private readonly ObservedWeaponViewModel _observed = new();

    /// <summary>What <see cref="Preload"/> read for this match.</summary>
    public FirstPersonNeeds Needs { get; private set; } = FirstPersonNeeds.All;

    /// <summary>Loads the view models this match can draw, so the first draw of a gun never reads a file.</summary>
    public void Preload(FirstPersonNeeds needs)
    {
        Needs = needs;
        // Every file read below, started on worker threads first.
        string? shared = SharedRoot ?? Map?.SharedRoot;
        var ahead = new List<string?>();
        if (needs.Merc)
        {
            foreach (string primary in new[] { "SWeaponFirst.1DEF_01", "SWeaponFirst.1DEF_Uzi", "SWeaponFirst.1DEF_shotgun" })
                ahead.Add(SkeletalModel.FindGlb(primary, shared));
        }

        SkeletalModel.Prefetch(ahead);
        if (needs.Merc)
        {
            foreach (string primary in new[] { "SWeaponFirst.1DEF_01", "SWeaponFirst.1DEF_Uzi", "SWeaponFirst.1DEF_shotgun" })
                Load(primary);
        }
        if (_model is not null) _model.Root.Visible = false;
        _asset = null;
        _model = null;
    }

    public FirstPersonView()
    {
        Name = "FirstPerson";
    }

    /// <summary>Draw the loaded arms/guns with their real skinning, mask and foreground-depth materials.</summary>
    public void Warmup(Node3D samples)
    {
        if (DisplayServer.GetName() == "headless") return;
        foreach (var (model, _, _) in _loaded.Values)
        {
            var copy = (Node3D)model.Root.Duplicate();
            copy.Visible = true;
            foreach (MeshInstance3D mesh in copy.FindChildren("*", nameof(MeshInstance3D), true, false))
            {
                mesh.ExtraCullMargin = 100000;
                mesh.IgnoreOcclusionCulling = true;
            }
            samples.AddChild(copy);
        }
    }

    public RenderMap? Map { get; set; }

    public string? SharedRoot { get; set; }

    /// <summary>The view model drawn last frame, or null.</summary>
    public SkeletalModel? Model => _model;

    /// <summary>True when the view model was drawn last frame.</summary>
    public bool Shown { get; private set; }

    /// <summary>The sampled position (0 to 1) of a view model channel in the last draw, or -1 when it drew nothing.</summary>
    public float ChannelFrame(int channel) => Shown ? _pose.ClipFrameOf(channel) : -1f;

    /// <summary>After each client tick: samples the view model channels of <paramref name="pc"/>'s weapon.</summary>
    public void OnTick(PlayerController? pc) => _pose.OnTick(((pc?.Pawn as SBasePawn)?.MyWeapon as SWeaponDefense)?.ViewAnim);

    /// <summary>Samples an observed merc using the attachment and actions present in spectator recordings.</summary>
    public void OnObservedTick(SBasePawn? pawn) => _pose.OnTick(_observed.Update(pawn, Sim.DeltaTime)?.ViewAnim);

    public void DrawObserved(SBasePawn? pawn, FVector cameraLocation, FRotator cameraRotation, float dt, float alpha = 1f)
    {
        SWeaponDefense? weapon = _observed.Update(pawn, 0f);
        if (!ReferenceEquals(_lastWeapon, weapon)) _pose.OnTick(weapon?.ViewAnim);
        DrawWeapon(weapon, pawn, weapon is not null, cameraLocation, cameraRotation, dt, alpha, _observed.ShotCount);
    }

    /// <summary>
    /// Draws the view model of <paramref name="pc"/>'s weapon at the camera, or hides it. <paramref name="alpha"/> is
    /// how far the clock is into the next tick.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "View model placed at the camera location and rotation (the weapon's draw offset is not in the specs)")]
    public void Draw(PlayerController? pc, FVector cameraLocation, FRotator cameraRotation, float dt, float alpha = 1f)
    {
        var weapon = (pc?.Pawn as SBasePawn)?.MyWeapon as SWeaponDefense;
        bool show = pc is { bBehindView: false } && weapon is { bDrawWeapon: true, bDeleteMe: false } && !weapon.Mesh.IsNone
            && ReferenceEquals(pc.ViewTarget ?? pc.Pawn, pc.Pawn);
        DrawWeapon(weapon, pc?.Pawn, show, cameraLocation, cameraRotation, dt, alpha, weapon?.ShotCounter ?? 0);
    }

    private void DrawWeapon(SWeaponDefense? weapon, Pawn? pawn, bool show, FVector cameraLocation,
        FRotator cameraRotation, float dt, float alpha, int shotCount)
    {
        if (show && (_model is null || !string.Equals(_asset, weapon!.Mesh.Path, StringComparison.OrdinalIgnoreCase)))
        {
            Load(weapon!.Mesh.Path!);
        }

        Shown = show && _model is not null;
        Visible = Shown;
        if (!Shown)
        {
            return;
        }

        // The weapon of a watched replay player is a stand-in outside the level.
        _model!.ApplyAnimations((weapon!.XLevel ?? pawn?.XLevel)?.GetService<OpenScct.Server.AnimationWorld>()?.Project, weapon.Mesh.Path);
        _model.Place(cameraLocation, cameraRotation, default);
        Vector4 ownVision = GameplayObjects.VisionOf(weapon!);
        // The foreground weapon is a solid overlay. Dithering it by the world actor's EMF opacity
        // reveals its back faces and the laser under it, which looks like a second gun.
        ownVision.W = 1f;
        _model.SetVision(ownVision);
        if (!ReferenceEquals(_lastWeapon, weapon))
        {
            _lastWeapon = weapon;
            _lastShot = shotCount;
        }
        _lastShot = shotCount;
        DrawCosmetic(pawn, weapon);
        DrawSkins(weapon!);
        Pose(weapon!.ViewAnim, dt, alpha);
        _relightClock -= dt;
        if (_relightClock <= 0f && Map is not null)
        {
            _relightClock = 0.1f;
            _model.Light(LightAtEye(Map, cameraLocation));
        }
    }

    /// <summary>
    /// Ordinary lights near the eye. Approximate: the original uses the weapon's bounds and BSP leaves.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "Eye-centred light selection; original FActorSceneNode::Render 0x10a172f0 uses weapon bounds/BSP leaves")]
    internal static ActorLightSet LightAtEye(RenderMap map, FVector eye) =>
        map.ActorLighting.Select(eye, 64f, map.AmbientAt(eye, 0), -1);

    /// <summary>
    /// The weapon's Skins. Skins[3] is the rate-of-fire screen (spec/equipment/merc-rifle.md rule 16).
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "SWeaponDefense defaults Skins[3] = SWeaponTex.Armes.SI_rof_auto (ROFMode ROF_Auto); the mesh's own slot 3 is SI_rof_single")]
    private void DrawSkins(SWeaponDefense weapon)
    {
        int slots = _model!.Slots.Count;
        for (int i = 0; i < slots; i++)
        {
            _model.SetSlotSkin(i, i < weapon.Skins.Count ? weapon.Skins[i].Path : null);
        }
    }

    /// <summary>The merc's sleeves and gloves, the same material in every merc view model.</summary>
    public const string ArmsMaterial = "SWeaponTex.1DEF_01";

    private IReadOnlyList<MeshInstance3D> _arms = [];
    private (RenderMap Map, bool Wears)? _mercOwnModel;
    private CosmeticItem? _gunCosmetic;
    private CosmeticItem? _bodyCosmetic;
    private SkeletalModel? _cosmeticModel;

    /// <summary>
    /// OpenSCCT's own: the player's camo or tint on the gun, under its Skins, and the body's on the arms. A map outfit
    /// has no camo, so the arms keep the outfit's sleeves while one is worn.
    /// </summary>
    private void DrawCosmetic(Pawn? pawn, SWeaponDefense? weapon)
    {
        CosmeticItem? gun = pawn is null ? null : PawnCosmetics.GunItem(pawn, weapon);
        CosmeticItem? body = pawn is null || MercWearsOwnModel ? null : PawnCosmetics.LookOf(pawn)[CosmeticSlot.Body];
        if (ReferenceEquals(_cosmeticModel, _model) && ReferenceEquals(_gunCosmetic, gun) && ReferenceEquals(_bodyCosmetic, body))
        {
            return;
        }

        foreach (MeshInstance3D mesh in _model!.Meshes)
        {
            PawnCosmetics.ApplyItem(_model, mesh, _arms.Contains(mesh) ? body : gun);
        }

        _gunCosmetic = gun;
        _bodyCosmetic = body;
        _cosmeticModel = _model;
    }

    /// <summary>The material drawn over view model slot <paramref name="slot"/> last frame (null: the mesh's own), for tests.</summary>
    public string? SlotSkin(int slot) => _model?.SlotSkin(slot);

    /// <summary>
    /// Marks the view model's pixels in the stencil (MaterialCompiler.StencilFirstPerson), so the gun covers the laser
    /// beam that starts 50 uu behind the muzzle (spec/equipment/merc-laser.md rule 9a).
    /// </summary>
    public const string MaskShaderPath = "res://Shaders/svm_first_person_mask.gdshader";

    private static ShaderMaterial? s_mask;

    private void Load(string asset)
    {
        _asset = asset;
        if (_model is not null) _model.Root.Visible = false;
        if (_loaded.TryGetValue(asset, out var cached))
        {
            (_model, _applier, _arms) = cached;
            _model.Root.Visible = true;
            return;
        }
        _model = null;
        _arms = [];
        _applier = null;
        if (SkeletalModel.FindGlb(asset, SharedRoot ?? Map?.SharedRoot) is not { } glb)
        {
            GD.PushWarning("first-person mesh not in the shared packs: " + asset);
            return;
        }

        _model = SkeletalModel.Load(glb);
        _arms = _model.SplitPart(ArmsMaterial);
        DressArms(glb);
        s_mask ??= new ShaderMaterial { Shader = GD.Load<Shader>(MaskShaderPath), RenderPriority = (int)Material.RenderPriorityMin };
        foreach (MeshInstance3D mesh in _model.Meshes)
        {
            mesh.MaterialOverlay = s_mask;
        }

        AddChild(_model.Root);
        // Arms and gun float at the eye: the main view draws them, the shadow cameras do not (RenderLayers.FirstPerson).
        foreach (MeshInstance3D mesh in _model.Root.FindChildren("*", nameof(MeshInstance3D), true, false))
        {
            mesh.Layers = RenderLayers.FirstPerson;
        }
        _model.SetFirstPersonDepth();

        _applier = new ChannelPoseApplier(_model.Skeleton);
        _loaded[asset] = (_model, _applier, _arms);
    }

    /// <summary>The map outfit's sleeves and gloves on the arms (spec/additions/map-outfits.md).</summary>
    private void DressArms(string viewModelGlb)
    {
        string? root = SharedRoot ?? Map?.SharedRoot;
        if (_arms.Count == 0 || Map is null || SkeletalModel.FindGlb(PawnOutfits.StockAsset(spy: false), root) is not { } stock)
        {
            return;
        }

        if (PawnOutfits.FirstPersonArms(viewModelGlb, ArmsMaterial, stock, Map.Outfits.For(spy: false), Map.Folder, root) is { } arms)
        {
            _model!.SetOutfitTexture(ArmsMaterial, arms.Key, arms.Texture);
        }
    }

    // The mercs wear a model of the map's own (one that is found), which has no camo textures.
    private bool MercWearsOwnModel
    {
        get
        {
            if (Map is null)
            {
                return false;
            }

            if (_mercOwnModel is not { } known || !ReferenceEquals(known.Map, Map))
            {
                known = (Map, Map.Outfits.For(spy: false)?.Model is { Glb: not null } model &&
                    PawnOutfits.ModelPath(model, Map.Folder, SharedRoot ?? Map.SharedRoot) is not null);
                _mercOwnModel = known;
            }

            return known.Wears;
        }
    }

    private void Pose(ViewModelAnim anim, float dt, float alpha) =>
        _applier!.Apply(_pose.Update(anim, _model!.Sampler, dt, alpha));
}

/// <summary>The view models a match can draw, decided when its map loads.</summary>
/// <param name="Merc">The merc's guns in first person: the local player can be a merc, or a demo shows observed mercs.</param>
/// <param name="Spy">The spy's eye-view P190: the local player can be a spy in a live round.</param>
public readonly record struct FirstPersonNeeds(bool Merc, bool Spy)
{
    /// <summary>Everything, as every match read before.</summary>
    public static readonly FirstPersonNeeds All = new(true, true);

    /// <summary>
    /// The needs of a round. A remote round can switch the player's side, so it keeps both. Merc Deathmatch is mercs
    /// only. A demo draws observed mercs' guns and never the spy's eye view.
    /// </summary>
    public static FirstPersonNeeds Of(bool demo, bool remote, bool merc, string? mode)
    {
        bool mercsOnly = OpenScct.Server.MapCatalog.ModeOfKey(mode) == EGameMode.GM_MercDeathMatch;
        bool mayBeMerc = demo || mercsOnly || remote || merc;
        bool mayBeSpy = !demo && !mercsOnly && (remote || !merc);
        return new FirstPersonNeeds(mayBeMerc, mayBeSpy);
    }
}
