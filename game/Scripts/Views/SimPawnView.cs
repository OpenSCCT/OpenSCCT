using System;
using OpenScct.Net.Cosmetics;
using System.Collections.Generic;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Animation;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;
using OpenScct.Provenance;
using OpenScctGame.Render;
using OpenScctGame.Render.Characters;

namespace OpenScctGame.Views;

/// <summary>
/// Draws one simulated pawn between the last two ticks: its mesh posed by the <see cref="ChannelPoseApplier"/> from all
/// 25 animation channels, its weapons (<see cref="PawnAttachments"/>) and the map's actor lighting. Only reads the
/// simulation.
/// </summary>
public partial class SimPawnView : Node3D
{
    /// <summary>Bounding sphere radius used to rank lights for a pawn (cylinder 35 x 89 half height).</summary>
    public const float LightRadius = 95f;

    private readonly ChannelPose[] _channels = new ChannelPose[PawnAnimation.ChannelCount];
    private readonly TickChannel[] _prev = new TickChannel[PawnAnimation.ChannelCount];
    private readonly TickChannel[] _cur = new TickChannel[PawnAnimation.ChannelCount];
    private readonly Dictionary<Name, int> _boneOf = new();
    private SkeletalModel? _model;
    private ChannelPoseApplier? _applier;
    private PawnAttachments? _attachments;
    private GoggleGlowView? _goggleGlow;
    private MercShockImmunityView? _shockImmunity;
    private FVector _prevLocation;
    private FVector _location;
    private OpenScct.Core.Engine.EPhysics _previousPhysics, _physics;
    /// <summary>The drawn body still includes the airborne endpoint of a landing interpolation.</summary>
    public bool InterpolatingFromAirborne { get; private set; }
    public float DrawAlpha { get; private set; }
    /// <summary>The body origin used by the current rendered pose, including network correction and interpolation.</summary>
    public FVector DrawnLocation { get; private set; }

    /// <summary>How far to raise a walking pawn's mesh onto escalator treads, from its feet and radius.</summary>
    public Func<FVector, float, float>? FeetLift { get; set; }

    // Per second: how fast the drawn lift follows a new tread (a step taken walking up or down is not a jump).
    private const float FeetLiftEase = 20f;
    private float _feetLift;
    /// <summary>The actual interpolated channels submitted for the last drawn pose, for pose diagnostics.</summary>
    internal ReadOnlySpan<ChannelPose> DrawnChannels => _channels;
    private uint _networkReset;
    private FVector _prevPrePivot;
    private FVector _prePivot;
    private int _prevYaw;
    private int _yaw;
    private Vector2 _prevAim, _aim;
    private (float Blend, float Phase, float Stride) _prevCrawl, _crawl;
    private (float Blend, float Typing, float Pitch) _prevHack, _hack;
    private HackingUnitView? _hackingUnit;
    private Dictionary<Name, BoneDirection> _prevDirections = new();
    private Dictionary<Name, BoneDirection> _directions = new();
    private bool _placed;
    private float _relightClock;
    private StickySkins? _stickySkins;
    private string? _glb;
    private PawnOutfits.Dressed? _dressed;
    private SkinShown _skinShown;
    private CosmeticLook _lookDrawn = new(-1, -1);

    public SimPawnView()
    {
        Name = "Pawn";
    }

    /// <summary>The pawn drawn (on the client world).</summary>
    public SBasePawn? Pawn { get; private set; }

    public RenderMap? Map { get; set; }

    public SkeletalModel? Model => _model;

    /// <summary>The applier posing the mesh (for checks).</summary>
    public ChannelPoseApplier? Applier => _applier;

    /// <summary>The weapons drawn on the pawn's bones.</summary>
    public PawnAttachments? Attachments => _attachments;

    /// <summary>The pawn's goggle glow (spec/equipment/goggle-glow.md).</summary>
    public GoggleGlowView? GoggleGlow => _goggleGlow;

    /// <summary>OpenSCCT's world-space shock-protection cue (merc bodies only).</summary>
    public MercShockImmunityView? ShockImmunity => _shockImmunity;

    /// <summary>Loads the pawn's mesh with the map's outfit. False when the shared packs lack it.</summary>
    public bool Bind(SBasePawn pawn, string? sharedRoot)
    {
        Pawn = pawn ?? throw new ArgumentNullException(nameof(pawn));
        bool spy = pawn is not SPAWNDEFENSE;
        string asset = PawnOutfits.StockAsset(spy);
        string? root = sharedRoot ?? Map?.SharedRoot;
        string? glb = SkeletalModel.FindGlb(asset, root);
        if (glb is null)
        {
            return false;
        }

        _dressed = PawnOutfits.Load(glb, Map?.Outfits.For(spy), Map?.Folder, root);
        _model = _dressed.Model;
        _model.ApplyAnimations(pawn.XLevel.GetService<OpenScct.Server.AnimationWorld>()?.Project, asset);
        _glb = _dressed.Glb;
        AddChild(_model.Root);
        _stickySkins = StickySkins.For(root);
        // BoneMirrors counts the team's stock skeleton. Bone names in that order find the drawn model's bones, because
        // an outfit model has its own order.
        _applier = new ChannelPoseApplier(_model.Skeleton, pawn.BoneMirrors, SkeletalModel.PackageBonesOf(glb));
        _attachments = new PawnAttachments(this, root) { Map = Map };
        _goggleGlow = new GoggleGlowView(this, root, bone => (TryGetBone(bone, out Transform3D world), world))
        {
            Outfit = _dressed.Outfit is { } outfit ? (new Name(outfit.GoggleBone), outfit.GoggleOffset) : null,
        };
        _shockImmunity = new MercShockImmunityView(_model);
        Name = $"Pawn{pawn.ActorId}";
        return true;
    }

    /// <summary>Surfaces now drawn with the Stickess skin (0 when the pawn is not shocked).</summary>
    public int StickySurfaces { get; private set; }

    /// <summary>Surfaces now drawn with a wet skin (0 when the pawn is dry or the view is in normal vision).</summary>
    public int WetSurfaces { get; private set; }

    private enum SkinShown
    {
        Own,
        Sticky,
        WetSpyMachine,
        WetMercMachine,
    }

    /// <summary>
    /// The skins over the body: Stickess shaders while bStickySkinned, else the wet skins while bWet, else its own. Wet
    /// skins differ only in thermal and EMF here, because their normal-vision materials are not converted
    /// (docs/EFFECTS.md).
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "Entering rain during a shock keeps the Stickess skin until RestoreSkins (the original's BeginWetSkin would replace it)")]
    private void DrawSkins(SBasePawn pawn)
    {
        if (_model is null)
        {
            return;
        }

        SkinShown want = SkinShown.Own;
        if (pawn.bStickySkinned)
        {
            want = SkinShown.Sticky;
        }
        else if (pawn.bWet && Render.Materials.MaterialCompiler.Vision != RenderK.RendMapNormal)
        {
            // HEAT_SN02_SI_wet where this machine's player is a spy (no local player reads as a spy), HEAT_sn02_wet elsewhere.
            bool localSpy = ((pawn.Level.GetLocalPlayerController() as SPlayerController)?.SPawnType ?? PawnType.SPAWNOFFENSE) == PawnType.SPAWNOFFENSE;
            want = localSpy ? SkinShown.WetSpyMachine : SkinShown.WetMercMachine;
        }

        if (want == _skinShown)
        {
            return;
        }

        _skinShown = want;
        Func<string, Material?>? skin = want switch
        {
            SkinShown.Sticky => _stickySkins is { } sticky ? sticky.Over : null,
            SkinShown.WetSpyMachine or SkinShown.WetMercMachine =>
                WetSkins.For(_glb, want == SkinShown.WetSpyMachine, _dressed?.DryBody, _dressed?.DryHead, _dressed?.Stock) is { } wet
                    ? wet.Over : null,
            _ => null,
        };
        int surfaces = _model.SetSkins(skin);
        StickySurfaces = want == SkinShown.Sticky ? surfaces : 0;
        WetSurfaces = want is SkinShown.WetSpyMachine or SkinShown.WetMercMachine ? surfaces : 0;
    }

    /// <summary>OpenSCCT's own: the player's body camo or tint and light hue (lenses, lamp), when the look changes.</summary>
    private void DrawCosmetics(SBasePawn pawn)
    {
        OpenScct.Net.Cosmetics.CosmeticLook look = PawnCosmetics.LookOf(pawn);
        if (look == _lookDrawn || _model is null)
        {
            return;
        }

        _lookDrawn = look;
        PawnCosmetics.ApplyItem(_model, look[OpenScct.Net.Cosmetics.CosmeticSlot.Body]);
        _model.SetHeadwear(PawnCosmetics.Cut(look[OpenScct.Net.Cosmetics.CosmeticSlot.Headwear]));
        _model.SetGlowHue(PawnCosmetics.HueTurn(look[OpenScct.Net.Cosmetics.CosmeticSlot.Light], PawnCosmetics.SideOf(pawn)));
    }

    /// <summary>
    /// The camo suit: GlassEffect (spy-energy.md rule 7a) on the body and attachments in normal and night vision.
    /// Thermal and EMF still show the spy. The goggle glow is its own actor and keeps drawing.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "scene traversal 0x10a395d2 / 0x10a39c3a / 0x10a3f1ff: an actor with GlassEffect != 0 goes to the glass list only when RendMap == 5")]
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT also keeps the cloak in night vision so switching the spy's own goggles does not expose its body")]
    [Provenance(ProvenanceKind.Estimated, "The attachments (the gun) take the pawn's amount; in the original they are separate actors with their own GlassEffect")]
    private void DrawGlass(SBasePawn pawn)
    {
        float amount = Render.Materials.MaterialCompiler.Vision is RenderK.RendMapNormal or RenderK.RendMapNight
            ? pawn.GlassEffect / 255f : 0f;
        _model?.SetGlass(amount);
        _attachments?.SetGlass(amount);
        DrawMotionCloak(pawn);
    }

    /// <summary>
    /// Reloaded's camo fix for motion vision (rl:fix.camo_detection): a fully cloaked spy (GlassEffect 255) is not
    /// drawn in motion tracking. Only the body: the gun and the goggle glow are their own actors.
    /// </summary>
    [PortOf("rl:fix.camo_detection", Spec = "spec/native/reloaded-hooks.md#direct-code-patches")]
    [Provenance(ProvenanceKind.Decoded, "Reloaded.Core 0x1001a5b0 / 0x1001a580 at game 0x10a3d6a4: an SPawnAttaque with GlassEffect 255 while the local RendMap is 37 takes the bHideInNormalVision branch (0x10a3d6af), which draws only in RendMap 36 and 38")]
    private void DrawMotionCloak(SBasePawn pawn)
    {
        if (_model is null)
        {
            return;
        }

        bool hidden = pawn is (SPawnAttaque or OpenScct.Game.Svm.SpyClone) && pawn.GlassEffect == byte.MaxValue &&
            Render.Materials.MaterialCompiler.Vision == RenderK.RendMapMotion;
        _model.Root.Visible = !hidden;
    }

    private bool _shadowOnly;
    private readonly HashSet<GeometryInstance3D> _shadowGeometry = new();
    private SceneTree? _geometryTree;

    public override void _EnterTree()
    {
        _geometryTree = GetTree();
        _geometryTree.NodeAdded += TrackGeometry;
        _geometryTree.NodeRemoved += UntrackGeometry;
        TrackSubtree(this);
    }

    public override void _ExitTree()
    {
        if (_geometryTree is { } tree)
        {
            tree.NodeAdded -= TrackGeometry;
            tree.NodeRemoved -= UntrackGeometry;
        }

        _geometryTree = null;
        _shadowGeometry.Clear();
    }

    private void TrackSubtree(Node node)
    {
        TrackGeometry(node);
        int count = node.GetChildCount();
        for (int i = 0; i < count; i++) TrackSubtree(node.GetChild(i));
    }

    private void TrackGeometry(Node node)
    {
        if (node is GeometryInstance3D geometry && IsAncestorOf(node) && _shadowGeometry.Add(geometry) && _shadowOnly)
        {
            MoveLayer(geometry, RenderLayers.World, RenderLayers.ShadowOnly);
        }
    }

    private void UntrackGeometry(Node node)
    {
        if (node is GeometryInstance3D geometry) _shadowGeometry.Remove(geometry);
    }

    /// <summary>The pawn is seen from its own eyes: its meshes are on <see cref="RenderLayers.ShadowOnly"/>.</summary>
    public bool ShadowOnly => _shadowOnly;

    /// <summary>
    /// For a pawn seen from its own eyes: moves its meshes to <see cref="RenderLayers.ShadowOnly"/>, which only the
    /// flares' shadow cameras draw. Geometry added later follows.
    /// </summary>
    public void SetShadowOnly(bool on)
    {
        _shockImmunity?.SetFirstPerson(on);
        // Off-tree callers have no notifications, so discover changes on demand there.
        if (_geometryTree is null)
        {
            _shadowGeometry.Clear();
            TrackSubtree(this);
        }

        if (on == _shadowOnly)
        {
            return;
        }

        _shadowOnly = on;
        foreach (GeometryInstance3D geometry in _shadowGeometry)
        {
            MoveLayer(geometry, on ? RenderLayers.World : RenderLayers.ShadowOnly, on ? RenderLayers.ShadowOnly : RenderLayers.World);
        }
    }

    private static void MoveLayer(GeometryInstance3D geometry, uint from, uint to)
    {
        uint layers = geometry.Layers;
        if ((layers & from) != 0)
        {
            geometry.Layers = (layers & ~from) | to;
        }
    }

    private Vector4? _visionDrawn;

    /// <summary>
    /// Updates the pawn's vision values on the body when they change (HeatIntensity, HeatOpacity, EMF glow,
    /// EMFOpacity). See vision-goggles.md rule 12 and docs/RENDERING.md#vision-modes.
    /// </summary>
    private void DrawVision(SBasePawn pawn)
    {
        Vector4 vision = GameplayObjects.VisionOf(pawn);
        if (_visionDrawn == vision || _model is null)
        {
            return;
        }

        _visionDrawn = vision;
        _model.SetVision(vision);
    }

    /// <summary>Takes the pawn's state after a simulation tick (location, yaw and channel frames for the interpolation).</summary>
    public void OnTick()
    {
        if (Pawn is not { } pawn)
        {
            return;
        }

        FVector shown = pawn.Location + pawn.NetworkCorrectionOffset;
        if (_networkReset != pawn.NetworkResetId || (_placed && (shown - _location).SizeSquared() > 40000f))
        {
            _placed = false;
            _networkReset = pawn.NetworkResetId;
        }
        _prevLocation = _placed ? _location : shown;
        _previousPhysics = _placed ? _physics : pawn.Physics;
        _physics = pawn.Physics;
        _prevPrePivot = _placed ? _prePivot : pawn.PrePivot;
        _prevYaw = _placed ? _yaw : pawn.Rotation.Yaw;
        _location = shown;
        _prePivot = pawn.PrePivot;
        _yaw = pawn.Rotation.Yaw;
        _prevAim = _placed ? _aim : new Vector2(pawn.PawnAnim.Aim.FullYaw, pawn.PawnAnim.Aim.FullPitch);
        _aim = new Vector2(pawn.PawnAnim.Aim.FullYaw, pawn.PawnAnim.Aim.FullPitch);
        _prevCrawl = _placed ? _crawl : (pawn.CrawlBlend, pawn.CrawlPhase, pawn.CrawlStride);
        _crawl = (pawn.CrawlBlend, pawn.CrawlPhase, pawn.CrawlStride);
        var hack = pawn is SPawnAttaque hacker ? (hacker.RemoteHackBlend, hacker.RemoteHackTyping, RemoteHackPose.PitchOf(hacker)) : default;
        // While the arms go up from nothing there is no earlier aim to come from.
        _prevHack = !_placed ? hack : _hack.Blend > 0f ? _hack : (_hack.Blend, _hack.Typing, hack.Item3);
        _hack = hack;
        (_prevDirections, _directions) = (_directions, _prevDirections);
        _directions.Clear();
        foreach (BoneDirection direction in pawn.PawnAnim.Directions.All)
        {
            _directions.Add(direction.Bone, direction);
        }
        if (!_placed)
        {
            _prevDirections.Clear();
            foreach (BoneDirection direction in _directions.Values)
            {
                _prevDirections.Add(direction.Bone, direction);
            }
        }
        PawnAnimation anim = pawn.PawnAnim;
        for (int c = 0; c < PawnAnimation.ChannelCount; c++)
        {
            _prev[c] = _placed ? _cur[c] : default;
            PawnAnimChannel ch = anim[c];
            _cur[c] = new TickChannel(ch.Sequence, ch.Frame, ch.ClipFrame, ch.BlendAlpha, ch.StartBone);
        }

        _placed = true;
    }

    /// <summary>Places and poses the pawn for a frame <paramref name="alpha"/> of the way from the previous tick to the last.</summary>
    public void Draw(float alpha, float dt)
    {
        if (Pawn is not { } pawn || _model is null || _applier is null || !_placed)
        {
            return;
        }

        Visible = !pawn.bHidden && !pawn.bDeleteMe && (pawn.Role != OpenScct.Core.Engine.ENetRole.ROLE_SimulatedProxy || pawn.NetworkPoseReady);
        alpha = Math.Clamp(alpha, 0f, 1f);
        DrawAlpha = alpha;
        InterpolatingFromAirborne = _physics == OpenScct.Core.Engine.EPhysics.PHYS_Walking &&
            _previousPhysics == OpenScct.Core.Engine.EPhysics.PHYS_Falling && alpha < 1f;
        FVector location = _prevLocation + (_location - _prevLocation) * alpha;
        DrawnLocation = location;
        // Interpolate Location and PrePivot together. A stance change moves both by the same amount in one tick, so the
        // mesh stays put.
        FVector prePivot = _prevPrePivot + (_prePivot - _prevPrePivot) * alpha;
        int yaw = _prevYaw + (int)(FRotator.NormalizeAxis(_yaw - _prevYaw) * alpha);
        float lift = _physics == EPhysics.PHYS_Walking && FeetLift is { } feetLift
            ? feetLift(location - new FVector(0f, 0f, pawn.CollisionHeight), pawn.CollisionRadius)
            : 0f;
        _feetLift += (lift - _feetLift) * Math.Min(1f, dt * FeetLiftEase);
        _model.Place(location + new FVector(0f, 0f, _feetLift), new FRotator(0, yaw, 0), prePivot);
        _drawYaw = yaw;
        SetAim(pawn, yaw, alpha);
        SetDirections(pawn, alpha);
        SetCrawl(pawn, location + prePivot + new FVector(0f, 0f, _feetLift), yaw, alpha);
        SetRemoteHack(pawn, location + prePivot + new FVector(0f, 0f, _feetLift), yaw, alpha);
        Pose(pawn, alpha);
        DrawHackingUnit();
        _attachments?.Draw(pawn, dt);
        _goggleGlow?.Draw(pawn);
        DrawSkins(pawn);
        DrawCosmetics(pawn);
        DrawGlass(pawn);
        DrawVision(pawn);
        int visionMode = Render.Materials.MaterialCompiler.Vision;
        float cueOpacity = visionMode == RenderK.RendMapThermal ? pawn.HeatOpacity :
            visionMode == RenderK.RendMapEmf ? pawn.EMFOpacity : 1f;
        _shockImmunity?.Draw(OpenScct.Server.MercShockPresentation.Read(pawn, alpha), dt, Visible && _model.Root.Visible, cueOpacity);
        _relightClock -= dt;
        if (_relightClock <= 0f && Map is not null)
        {
            _relightClock = 0.1f;
            ActorLightSet lights = Map.LightActor(location, LightRadius, 0);
            _model.Light(lights);
            _attachments?.Light(lights);
        }
    }

    /// <summary>
    /// The local spy's view as drawn this frame, mouse turn not yet simulated included, or null. The arm aims at it
    /// (MeshAimIK.DrawnFullPair), so the pistol and its laser keep up with the camera. Set before each draw.
    /// </summary>
    public FRotator? DrawnView { get; set; }

    /// <summary>The world transform of one of the pawn's bones as last drawn, or false.</summary>
    public bool TryGetBone(Name bone, out Transform3D world)
    {
        world = default;
        if (_model is null || _applier is null)
        {
            return false;
        }

        int index = BoneIndex(bone);
        if (index < 0)
        {
            return false;
        }

        world = _model.Skeleton.GlobalTransform * _model.CurrentBonePose(index);
        return true;
    }

    /// <summary>
    /// Turns B Spine2 (bone 4) by the AAFULL pitch about Z x facing, then the yaw about Z (0x11102160).
    /// </summary>
    private void SetAim(SBasePawn pawn, int yaw, float alpha)
    {
        if (_applier is null || _model is null)
        {
            return;
        }

        MeshAimIK aim = pawn.PawnAnim.Aim;
        Vector2 drawnAim = _prevAim.Lerp(_aim, alpha);
        (float fullYaw, float fullPitch) = DrawnView is { } view
            ? aim.DrawnFullPair(view.Vector(), new FRotator(pawn.Rotation.Pitch, yaw, pawn.Rotation.Roll).Vector())
            : (drawnAim.X, drawnAim.Y);
        if (fullYaw == 0f && fullPitch == 0f)
        {
            _applier.AimBone = -1;
            return;
        }

        _applier.AimBone = _aimBone ??= _applier.FindBone(MeshAimIK.FullAimBoneName);
        Basis world = AimPose.WorldBasis(fullYaw, fullPitch, new FRotator(0, yaw, 0).Vector());
        Basis skeleton = _model.Skeleton.GlobalTransform.Basis.Orthonormalized();
        _applier.AimRotation = (skeleton.Inverse() * world * skeleton).GetRotationQuaternion();
    }

    private int? _aimBone;

    /// <summary>The crawl of this draw (<see cref="CrawlPose"/>), between the last two ticks. <paramref name="origin"/> is the mesh's.</summary>
    private void SetCrawl(SBasePawn pawn, FVector origin, int yaw, float alpha)
    {
        float blend = _prevCrawl.Blend + (_crawl.Blend - _prevCrawl.Blend) * alpha;
        if (blend <= 0f)
        {
            _applier!.Crawl = null;
            return;
        }

        float turn = _crawl.Phase - _prevCrawl.Phase;
        turn -= MathF.Round(turn);
        _applier!.Crawl = (BodyFrame(pawn, origin, yaw), blend,
            _prevCrawl.Phase + turn * alpha, _prevCrawl.Stride + (_crawl.Stride - _prevCrawl.Stride) * alpha);
    }

    /// <summary>The hacking arms of this draw (<see cref="RemoteHackPose"/>), between the last two ticks.</summary>
    private void SetRemoteHack(SBasePawn pawn, FVector origin, int yaw, float alpha)
    {
        float blend = Mathf.Lerp(_prevHack.Blend, _hack.Blend, alpha);
        // The typing starts over after its last press.
        float typing = _hack.Typing >= _prevHack.Typing ? Mathf.Lerp(_prevHack.Typing, _hack.Typing, alpha) : _hack.Typing;
        _applier!.RemoteHack = blend <= 0f ? null : (BodyFrame(pawn, origin, yaw), blend, typing, Mathf.Lerp(_prevHack.Pitch, _hack.Pitch, alpha));
    }

    /// <summary>The unit on the right forearm, while it is up.</summary>
    private void DrawHackingUnit()
    {
        if (_applier!.RemoteHack is not { Blend: > 0.35f } hack)
        {
            _hackingUnit?.SetShown(false);
            return;
        }

        _hackingUnit ??= HackingUnitView.AddTo(_model!.Skeleton);
        _hackingUnit.Draw(hack.Frame, hack.Typing);
    }

    /// <summary>The floor point under the pawn and its axes, in the skeleton's space. <paramref name="origin"/> is the mesh's.</summary>
    private CrawlFrame BodyFrame(SBasePawn pawn, FVector origin, int yaw)
    {
        Transform3D toSkeleton = _model!.Skeleton.GlobalTransform.AffineInverse();
        Vector3 feet = toSkeleton * UeSpace.ToGodot(origin - new FVector(0f, 0f, pawn.MeshAboveFeet));
        new FRotator(0, yaw, 0).GetAxes(out FVector x, out FVector y, out FVector z);
        System.Numerics.Vector3 Axis(FVector a)
        {
            Vector3 g = toSkeleton.Basis * UeSpace.DirectionToGodot(a) / UeSpace.UnitsPerMetre;
            return new System.Numerics.Vector3(g.X, g.Y, g.Z);
        }

        return new CrawlFrame(new System.Numerics.Vector3(feet.X, feet.Y, feet.Z), Axis(x), Axis(y), Axis(z));
    }

    /// <summary>
    /// Gives the applier the simulation's bone directions (TurnHead's arm aim, aim-ik.md rule 5). Remote arms
    /// interpolate between ticks. The local arm also takes the pending mouse turn, like the camera.
    /// </summary>
    private void SetDirections(SBasePawn pawn, float alpha)
    {
        ChannelPoseApplier applier = _applier!;
        applier.Directions.Clear();
        if (_directions.Count == 0)
        {
            return;
        }

        Basis toSkeleton = _model!.Skeleton.GlobalTransform.Basis.Orthonormalized().Inverse();
        foreach (BoneDirection d in _directions.Values)
        {
            int bone = BoneIndex(d.Bone);
            if (bone < 0)
            {
                continue;
            }

            FRotator drawn = d.Rotation;
            if (DrawnView is { } view)
            {
                drawn = ArmAim.DrawnRotation(pawn, d, view);
            }
            else if (_prevDirections.TryGetValue(d.Bone, out BoneDirection previous))
            {
                FRotator before = previous.Rotation;
                drawn = new FRotator(before.Pitch + (int)(FRotator.NormalizeAxis(drawn.Pitch - before.Pitch) * alpha),
                    before.Yaw + (int)(FRotator.NormalizeAxis(drawn.Yaw - before.Yaw) * alpha),
                    before.Roll + (int)(FRotator.NormalizeAxis(drawn.Roll - before.Roll) * alpha));
            }

            Quaternion rotation = (toSkeleton * UeSpace.RotationToGodot(drawn)).GetRotationQuaternion();
            applier.Directions[bone] = (rotation, d.Alpha);
        }
    }

    /// <summary>The skeleton index of a bone by its UE name (cached), or -1.</summary>
    public int BoneIndex(Name bone)
    {
        if (bone.IsNone || _applier is null)
        {
            return 0;
        }

        if (!_boneOf.TryGetValue(bone, out int index))
        {
            index = _applier.FindBone(bone.ToString());
            _boneOf[bone] = index;
        }

        return index;
    }

    private void Pose(SBasePawn pawn, float alpha)
    {
        AnimSampler sampler = _model!.Sampler;
        PawnAnimation anim = pawn.PawnAnim;
        Array.Clear(_channels);
        for (int c = 0; c < PawnAnimation.ChannelCount; c++)
        {
            PawnAnimChannel ch = anim[c];
            if (ch.Sequence.IsNone || ch.Clip is null || sampler.Find(ch.Sequence.ToString()) is not { } clip)
            {
                continue;
            }

            // The walk/strafe blender and upper-body channels change their weights each tick too. Sampling only
            // their newest weights made the pose step at simulation cadence even while its clip phase was smooth.
            bool sameSequence = _cur[c].Sequence == ch.Sequence && _prev[c].Sequence == ch.Sequence;
            bool compatibleMask = _cur[c].StartBone == _prev[c].StartBone || _cur[c].Alpha == 0f || _prev[c].Alpha == 0f;
            float weight = c == 0 ? 1f : sameSequence && compatibleMask
                ? _prev[c].Alpha + (_cur[c].Alpha - _prev[c].Alpha) * alpha : ch.BlendAlpha;
            if (!(weight > 0f))
            {
                continue;
            }

            (float frame, float clipFrame) = Interpolated(c, ch, alpha);
            // Ending an overlay clears its bone mask with its weight. Keep the mask while the old weight still fades
            // between ticks, or a draw clip's legs would replace the grounded pose.
            Name startBone = sameSequence && _cur[c].Alpha == 0f ? _prev[c].StartBone : ch.StartBone;
            int start = BoneIndex(startBone);
            _channels[c] = new ChannelPose
            {
                Clip = clip,
                Sequence = ch.Sequence.ToString(),
                Frame = frame,
                ClipFrame = clipFrame,
                Frames = ch.Frames,
                Fps = ch.Clip.Fps,
                Alpha = weight,
                StartBone = start < 0 ? 0 : start,
                Loop = ch.bLoop,
                Mirror = ch.bMirror,
                GlobalPose = ch.bGlobalPose,
            };
        }

        RootLock rootLock = RootLock.None;
        PawnAnimChannel c0 = anim[0];
        if (pawn.Physics == EPhysics.PHYS_RootMotion && pawn.iLockRootMotionType != 0)
        {
            // The mesh's own lock once physics has set it (the pose build reads the instance's lock), else the
            // action's.
            int lockType = ((OpenScct.Physics.Movement.ISBasePawnPhysics)pawn).RootMotionMesh is PawnRootMotion { RootLockType: not 0 } locked
                ? locked.RootLockType
                : pawn.iLockRootMotionType;
            rootLock = RootLock.Translation;
            if ((lockType & 2) != 0)
            {
                rootLock |= RootLock.Yaw;
            }
        }

        Vector3? offset = null;
        Quaternion? turn = null;
        if (rootLock != RootLock.None)
        {
            RootLockOf(pawn, c0, out offset, out turn);
        }

        _applier!.Apply(_channels, rootLock, c0.bBackward ? c0.AnimLast : 0f, offset, turn);
    }

    /// <summary>
    /// The locked root's offset in skeleton space (coop.md rule 24, anim.md rule 3.4): R(lock) - R(t) of channel 0 at
    /// the drawn frame. Null when not locked or without root data. Lock bit 2 also gives the turn to take back out of
    /// the root.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "pose build game 0x109ba4f0 at 0x109bcbac: with lock bit 2 bone 0's position and rotation are turned back by the root yaw since the lock (yaw of field 0x250 minus 0x1f0 with the GetRootRotationDelta sign rules: the root turn the actor carried, not other turns of the actor)")]
    private void RootLockOf(SBasePawn pawn, PawnAnimChannel c0, out Vector3? offset, out Quaternion? turn)
    {
        offset = null;
        turn = null;
        if (_model is null || ((OpenScct.Physics.Movement.ISBasePawnPhysics)pawn).RootMotionMesh is not PawnRootMotion { RootLockType: not 0 } mesh)
        {
            return;
        }

        Basis skeleton = _model.Skeleton.GlobalTransform.Basis;
        float clipFrame = _channels[0].Clip is not null ? _channels[0].ClipFrame : c0.ClipFrame;
        if (RootLockPose.Offset(c0.Clip, clipFrame, c0.bMirror, mesh.LockedRoot, mesh.RootLockType, c0.bBackward, c0.bLoop,
                out FVector local))
        {
            new FRotator(0, _drawYaw, 0).GetAxes(out FVector x, out FVector y, out FVector z);
            Vector3 world = UeSpace.DirectionToGodot((x * local.X) + (y * local.Y) + (z * local.Z)) / UeSpace.UnitsPerMetre;
            offset = skeleton.Inverse() * world;
        }

        if ((mesh.RootLockType & 2) != 0)
        {
            Basis unit = skeleton.Orthonormalized();
            int carried = (int)FRotator.NormalizeAxis(mesh.CarriedRootTurn(c0, clipFrame));
            Basis back = UeSpace.RotationToGodot(new FRotator(0, -carried, 0));
            turn = (unit.Inverse() * back * unit).GetRotationQuaternion();
        }
    }

    private int _drawYaw;

    /// <summary>
    /// A channel's frame between the last two ticks: interpolated while the clip moves forward and across a loop's
    /// wrap, else the last tick's. Without the wrap case every loop of a walk would hitch for a tick.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "Draws between ticks interpolate the channel frame; the original draws once per tick")]
    private (float Frame, float ClipFrame) Interpolated(int c, PawnAnimChannel ch, float alpha)
    {
        TickChannel cur = _cur[c];
        TickChannel prev = _prev[c];
        if (cur.Sequence != ch.Sequence || prev.Sequence != cur.Sequence || (prev.Frame < 0f) != (cur.Frame < 0f))
        {
            return (ch.Frame, ch.ClipFrame);
        }

        if (cur.Frame >= prev.Frame)
        {
            return (prev.Frame + ((cur.Frame - prev.Frame) * alpha), prev.ClipFrame + ((cur.ClipFrame - prev.ClipFrame) * alpha));
        }

        // A loop's wrap drops the frame by more than half a cycle. Any other step back shows the last tick's frame.
        if (!ch.bLoop || prev.Frame < 0f || prev.Frame - cur.Frame < 0.5f)
        {
            return (ch.Frame, ch.ClipFrame);
        }

        return (Wrapped(prev.Frame, cur.Frame + 1f, alpha), Wrapped(prev.ClipFrame, cur.ClipFrame + (ch.bBackward ? -1f : 1f), alpha));
    }

    /// <summary>The loop position <paramref name="alpha"/> of the way from <paramref name="from"/> to an unwrapped <paramref name="to"/>, back in [0, 1).</summary>
    private static float Wrapped(float from, float to, float alpha)
    {
        float f = from + ((to - from) * alpha);
        return f - MathF.Floor(f);
    }

    private readonly record struct TickChannel(Name Sequence, float Frame, float ClipFrame, float Alpha, Name StartBone);
}
