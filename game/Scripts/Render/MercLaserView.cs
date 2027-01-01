using OpenScctGame.Render.Materials;
using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using BoneTraceResult = OpenScct.Game.Combat.BoneTraceResult;
using CombatServices = OpenScct.Game.Combat.CombatServices;
using IHitZones = OpenScct.Game.Combat.IHitZones;
using OpenScct.Game.Equipment;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;
using OpenScct.Provenance;
using OpenScctGame.Views;

namespace OpenScctGame.Render;

/// <summary>
/// The merc laser sight (SGadTorcheLaser, spec/equipment/merc-laser.md rules 8 and 9). The local merc's beam follows
/// the animated barrel and has no corona, as the original clears bCorona on the owner's machine. Other mercs' beams
/// follow NativeReplaceLaserDistant and have a glint of at least 15 pixels.
/// </summary>
[PortOf("nat:SBase.SGadTorcheLaser.NativeReplaceLaserLocal", Spec = "spec/equipment/merc-laser.md#rules")]
public sealed partial class MercLaserView : Node3D
{
    [Provenance(ProvenanceKind.Decoded, "SLaserBeam defaults StaticMesh SGameplayObjects.Objects.LaserBeam")]
    public const string BeamMesh = "SGameplayObjects.Objects.LaserBeam";

    private static readonly Name BoneFx = new("FX");
    private static readonly Name BoneRightHand = new("B R Hand");

    private readonly Dictionary<SGadTorcheLaser, (MeshInstance3D Beam, MeshInstance3D Dot)> _beams = new();
    private readonly List<SGadTorcheLaser> _gone = new();
    private readonly Dictionary<OpenScctGame.Render.Characters.SkeletalModel, Transform3D> _sightReferences = new();
    private Mesh? _mesh;
    private bool _meshTried;
    private EffectMaterial? _dotMaterial;
    private EffectMaterial? _beamLook;
    private EffectMaterial? _finLook;
    private bool _beamLookTried;

    public RenderMap? Map { get; set; }

    public PawnViews? Pawns { get; set; }

    public FirstPersonView? FirstPerson { get; set; }

    public int BeamsDrawn { get; private set; }

    /// <summary>The local merc's beam was drawn last frame, from <see cref="LocalStart"/> to <see cref="LocalEnd"/> (UE).</summary>
    public bool LocalVisible { get; private set; }

    public FVector LocalStart { get; private set; }

    public FVector LocalEnd { get; private set; }

    /// <summary>The beams drawn last frame (uu).</summary>
    public IReadOnlyList<(SBasePawn Pawn, FVector Start, FVector End, bool Local)> Drawn => _drawn;

    private readonly List<(SBasePawn Pawn, FVector Start, FVector End, bool Local)> _drawn = new();

    /// <summary>Where the local beam begins (UE): the drawn FX bone, pulled back 50 uu for the rifle's overlay.</summary>
    public FVector DrawnFrom { get; private set; }

    private bool _localFromFx;

    /// <summary>Frames the local merc's beam was drawn.</summary>
    public int LocalFrames { get; private set; }

    /// <summary>True when the beam mesh came from the render pack (else a thin stand-in).</summary>
    public bool PackMesh { get; private set; }

    /// <param name="view">The camera as drawn this frame (location and rotation, UE), or null.</param>
    public void Draw(Level? level, SBasePawn? local, (FVector Location, FRotator Rotation)? view = null, float? drawnTime = null)
    {
        BeamsDrawn = 0;
        LocalVisible = false;
        _drawn.Clear();
        foreach (SGadTorcheLaser laser in _beams.Keys)
        {
            if (laser.bDeleteMe || level is null)
            {
                _gone.Add(laser);
            }
        }

        foreach (SGadTorcheLaser laser in _gone)
        {
            _beams[laser].Beam.QueueFree();
            _beams[laser].Dot.QueueFree();
            _beams.Remove(laser);
        }

        _gone.Clear();
        if (level is null)
        {
            return;
        }

        foreach (SGadTorcheLaser laser in level.AllActors<SGadTorcheLaser>())
        {
            bool show = !laser.bDeleteMe && laser.bInUse && laser.Instigator is SBasePawn { bDeleteMe: false, Health: > 0 } owner &&
                (owner.WeaponLoaded == 2 || (owner.bUsingCamNetwork && owner.UsedObject is SCamNetwork));
            if (!show)
            {
                if (_beams.TryGetValue(laser, out var hidden))
                {
                    hidden.Beam.Visible = false;
                    hidden.Dot.Visible = false;
                }

                continue;
            }

            var pawn = (SBasePawn)laser.Instigator!;
            bool isLocal = ReferenceEquals(pawn, local);
            (FVector start, FVector end, FVector corona) = isLocal ? LocalBeam(laser, pawn, view) : DistantBeam(pawn);
            (MeshInstance3D beam, MeshInstance3D dot) = NodesFor(laser);
            FVector d = end - start;
            float length = d.Size();
            FRotator rotation = length > 0f ? d.Rotation() : default;
            // Draw the beam from behind the muzzle. The drawn gun marks the stencil and covers that stretch, as the
            // original's weapon overlay does. Starting at the FX bone leaves a gap, as that bone is ahead of the drawn
            // barrel.
            DrawnFrom = isLocal ? start : DrawnFrom;
            beam.Transform = UeSpace.TransformToGodot(start, rotation, new FVector(MathF.Max(length, 0.01f) + 1f, 1f, 1f), default);
            beam.Visible = true;
            if (PackMesh && _beamLook is not null)
            {
                // The glow quad at the local beam's start is inside the rifle, where the overlay hides it.
                OpenScctGame.Fx.SpyLaserView.ApplyBeamLook(beam, _beamLook, _finLook, showFin: !(isLocal && _localFromFx));
            }

            dot.Visible = !isLocal;
            if (!isLocal)
            {
                dot.GlobalPosition = UeSpace.ToGodot(corona);
            }

            BeamsDrawn++;
            _drawn.Add((pawn, start, end, isLocal));
            if (isLocal)
            {
                LocalVisible = true;
                LocalStart = start;
                LocalEnd = end;
                LocalFrames++;
            }
        }

        OpenScctGame.Fx.SpyLaserView.AnimateBeam(_beamLook, drawnTime ?? level.TimeSeconds);
    }

    /// <summary>
    /// The local beam, mounted to the drawn barrel. Camera-network lasers keep the simulation's placement.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT weapon-mounted laser: animated FX frame relative to a calibrated neutral idle pose")]
    private (FVector Start, FVector End, FVector Corona) LocalBeam(SGadTorcheLaser laser, SBasePawn pawn, (FVector Location, FRotator Rotation)? view)
    {
        FVector end = laser.HitLocation;
        FVector start = laser.BeamStart;
        _localFromFx = false;
        if (!(pawn.bUsingCamNetwork && pawn.UsedObject is SCamNetwork) && FirstPerson is { Shown: true, Model: { } model } &&
            model.Skeleton.FindBone(BoneFx.ToString()) is var fx and >= 0)
        {
            Transform3D barrel = model.Skeleton.GlobalTransform * model.CurrentBonePose(fx);
            if (pawn.MyWeapon is SWeaponDefense weapon)
            {
                Transform3D? reference = null;
                // Calibrate against a fixed pose, as the rigs use different FX axes. Aiming from each animated muzzle
                // would make the beam swivel.
                if (model.Sampler.Find("FirstWaitStFd2") is { } idle)
                {
                    if (!_sightReferences.TryGetValue(model, out Transform3D zero))
                    {
                        zero = model.Sampler.SampleBone(idle, fx, .5f);
                        _sightReferences.Add(model, zero);
                    }
                    reference = model.Skeleton.GlobalTransform * zero;
                }
                FRotator aim = pawn.Controller is SPlayerController pc ? pc.MyDesiredRotation : weapon.AccurateRotation;
                (start, end) = TraceMountedBeam(weapon, barrel, reference, aim, view);
            }
            _localFromFx = true;
        }

        return (start, end, start);
    }

    /// <summary>
    /// The nearest the sight's zero comes to the eye (uu). Nearer, the zero could be behind the muzzle (65 uu ahead of
    /// the eye) and turn the beam around.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "OpenSCCT: about twice the FX bone's distance ahead of the eye")]
    internal const float SightZeroMin = 150f;

    /// <summary>The sight's zero: the point under the centre of the view, no nearer the eye than <see cref="SightZeroMin"/>.</summary>
    internal static FVector SightZero(SWeaponDefense weapon, (FVector Start, FVector End) ray)
    {
        FVector along = (ray.End - ray.Start).SafeNormal();
        BoneTraceResult seen = CombatServices.HitZones(weapon).TraceBone(weapon, ray.End, ray.Start, false);
        float reach = seen.bHit ? MathF.Max((seen.HitLocation - ray.Start) | along, SightZeroMin) : FVector.Dist(ray.End, ray.Start);
        return ray.Start + along * reach;
    }

    /// <summary>Aims the sight at the view's centre, turns it with the barrel and traces to the first hit.</summary>
    internal static (FVector Start, FVector End) TraceMountedBeam(SWeaponDefense weapon, Transform3D barrel,
        Transform3D? reference, FRotator aim, (FVector Location, FRotator Rotation)? view = null)
    {
        IHitZones zones = CombatServices.HitZones(weapon);
        // Use the weapon's interpolated camera frame. The tick's aim would make the beam judder.
        var ray = view is { } drawn
            ? (Start: drawn.Location, End: drawn.Location + drawn.Rotation.Vector() * K.TraceLength)
            : weapon.AimRay(aim);
        // Zero at what the view's centre hits. At full range the beam would stay beside the centre by the muzzle's
        // offset.
        FVector at = SightZero(weapon, ray);
        FVector muzzle = UeSpace.ToUe(barrel.Origin);
        FVector direction = (at - muzzle).SafeNormal();
        if (reference is { } zero)
        {
            // The sight is mounted to the gun: it turns with the animated barrel and does not re-aim each frame.
            Vector3 zeroDirection = UeSpace.DirectionToGodot((at - UeSpace.ToUe(zero.Origin)).SafeNormal());
            Basis rotation = barrel.Basis.Orthonormalized() * zero.Basis.Orthonormalized().Inverse();
            direction = UeSpace.DirectionToUe(rotation * zeroDirection).SafeNormal();
        }
        FVector start = muzzle - direction * K.LaserFireStartPullBack;
        FVector far = muzzle + direction * K.TraceLength;
        BoneTraceResult hit = zones.TraceBone(weapon, far, start, false);
        return (start, hit.bHit ? hit.HitLocation : far);
    }

    /// <summary>
    /// Another merc's beam (NativeReplaceLaserDistant, game 0x10a99430): from the gun's FX bone towards the pawn's
    /// location raised by 55.5 uu (48 crouched) plus 15000 uu along iDesiredYawPitch. While IK_Type is IKT_NONE the
    /// bone gives the direction.
    /// </summary>
    [PortOf("nat:SBase.SGadTorcheLaser.NativeReplaceLaserDistant", Spec = "spec/equipment/merc-laser.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "NativeReplaceLaserDistant game 0x10a99430: end raise 55.5 / 48.0, corona at the beam start")]
    [Provenance(ProvenanceKind.Decoded, "NativeReplaceLaserDistant game 0x10a99430: the start is the third-person gun's FX bone (the drawn M160 on B R Hand)")]
    [Provenance(ProvenanceKind.Estimated, "Only while the drawn rifle is missing: the right hand bone 24 uu along the aim stands in")]
    private (FVector Start, FVector End, FVector Corona) DistantBeam(SBasePawn pawn)
    {
        int packed = pawn.iDesiredYawPitch;
        int pitch = (packed >> 16) & 0xFFFF;
        int yaw = packed & 0xFFFF;
        FRotator aim = new(pitch > 0x8000 ? pitch - 0x10000 : pitch, yaw > 0x8000 ? yaw - 0x10000 : yaw, pawn.Rotation.Roll);
        FVector dir = aim.Vector();
        FVector start = pawn.Location + new FVector(0f, 0f, pawn.EyeHeight * 0.6f) + (dir * 40f);
        if (Pawns?.ViewOf(pawn)?.Attachments is { } att && att.TryGetWeaponBone(BoneFx, out Transform3D fx))
        {
            // The FX bone of the rifle drawn in the merc's hands (SWeaponDefenseDummy, SWeaponFirst.M160, on B R Hand).
            start = UeSpace.ToUe(fx.Origin);
        }
        else if (Pawns is not null && Pawns.TryGetBone(pawn, BoneRightHand, out Transform3D hand))
        {
            start = UeSpace.ToUe(hand.Origin) + (dir * 24f);
        }

        float raise = pawn.bIsCrouched ? DistantRaiseCrouched : K.LaserEndRaiseStanding;
        FVector far = pawn.Location + (dir * K.TraceLength) + new FVector(0f, 0f, raise);
        FVector end = GadgetWorld.Line(pawn, far, start, ETraceFlags.TRACE_World | ETraceFlags.TRACE_Pawns, out FCheckResult hit)
            ? hit.Location
            : start + (dir * K.TraceLength);
        return (start, end, start);
    }

    [Provenance(ProvenanceKind.Decoded, "NativeReplaceLaserDistant game 0x10a99430: 48.0 added when bIsCrouched")]
    private const float DistantRaiseCrouched = 48f;

    private (MeshInstance3D Beam, MeshInstance3D Dot) NodesFor(SGadTorcheLaser laser)
    {
        if (_beams.TryGetValue(laser, out var nodes))
        {
            return nodes;
        }

        nodes = CreateNodes(this);
        _beams[laser] = nodes;
        return nodes;
    }

    /// <summary>Build and draw the actual beam materials during loading, including the weapon stencil and vision pass.</summary>
    public void Preload(Node3D samples)
    {
        var (beam, dot) = CreateNodes(samples);
        beam.Scale = new Vector3(100f, 1f, 1f);
        dot.Visible = true;
    }

    private (MeshInstance3D Beam, MeshInstance3D Dot) CreateNodes(Node3D parent)
    {
        var beam = new MeshInstance3D
        {
            Name = "MercLaser",
            Mesh = BeamMeshOrStandIn(),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        if (PackMesh)
        {
            if (!_beamLookTried)
            {
                _beamLookTried = true;
                _beamLook = OpenScctGame.Fx.SpyLaserView.WeaponBeamMaterial(Map);
                _finLook = OpenScctGame.Fx.SpyLaserView.WeaponBeamMaterial(Map, OpenScctGame.Fx.SpyLaserView.FinTexture);
                ConfigureBeamMaterial(_beamLook);
                ConfigureBeamMaterial(_finLook);
            }

            OpenScctGame.Fx.SpyLaserView.ApplyBeamLook(beam, _beamLook, _finLook, showFin: true);
        }
        else
        {
            var standIn = new EffectMaterial
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1f, 0.1f, 0.1f, 0.6f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                NextPass = OpenScctGame.Fx.SpyLaserView.ThermalBeamPass(null),
            };
            ConfigureBeamMaterial(standIn);
            beam.MaterialOverride = standIn;
        }

        _dotMaterial ??= new EffectMaterial
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(1f, 0.15f, 0.1f, 1f),
            AlbedoTexture = Map?.Textures.Get("sfx.Flare.ATT_flare") ?? CoronaFallback(),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = false,
            FixedSize = true,
        };
        var dot = new MeshInstance3D
        {
            Name = "MercLaserCorona",
            Mesh = new QuadMesh { Size = Vector2.One * 0.015f },
            MaterialOverride = _dotMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        parent.AddChild(beam);
        parent.AddChild(dot);
        return (beam, dot);
    }

    // A corona must fade to black at its edges, or the additive quad shows as a red square.
    private static Texture2D CoronaFallback() => new GradientTexture2D
    {
        Width = 64,
        Height = 64,
        Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(0.5f, 0.5f),
        FillTo = new Vector2(0.5f, 0f),
        Gradient = new Gradient
        {
            Offsets = new[] { 0f, 0.3f, 1f },
            Colors = new[] { Colors.White, new Color(0.5f, 0.5f, 0.5f, 0.5f), new Color(0f, 0f, 0f, 0f) },
        },
    };

    /// <summary>
    /// Hides the beam behind the first-person arms and rifle (MaterialCompiler.StencilFirstPerson). The vision pass is
    /// transparent too, so the gun has marked the stencil first.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "The first-person gun covers the beam through the stencil (the original's weapon overlay draws it over the world)")]
    private static void ConfigureBeamMaterial(EffectMaterial? material)
    {
        if (material is null)
        {
            return;
        }

        material.StencilMode = BaseMaterial3D.StencilModeEnum.Custom;
        material.StencilFlags = (int)BaseMaterial3D.StencilFlagsEnum.Read;
        material.StencilCompare = BaseMaterial3D.StencilCompareEnum.NotEqual;
        material.StencilReference = Materials.MaterialCompiler.StencilFirstPerson;
        if (material.NextPass is ShaderMaterial vision)
        {
            vision.Shader = ResponsiveSmokeShaders.Shared("shader_type spatial;\nrender_mode unshaded, fog_disabled, cull_disabled, depth_draw_opaque;\n"
                + $"stencil_mode read, compare_not_equal, {Materials.MaterialCompiler.StencilFirstPerson};\n"
                + "#define SVM_FIRST_PERSON_MASK\n#include \"res://Shaders/svm_laser.gdshaderinc\"\n", "");
            vision.SetShaderParameter("thermal_only", false);
        }
    }

    private Mesh BeamMeshOrStandIn()
    {
        if (!_meshTried)
        {
            _meshTried = true;
            // The same mesh the spy laser view draws, read once per map.
            if (Map is not null && OpenScctGame.Fx.SpyLaserView.PackedBeamMesh(Map) is { } packed)
            {
                _mesh = packed;
                PackMesh = true;
            }
        }

        if (_mesh is not null)
        {
            return _mesh;
        }

        // Stand-in for a missing beam mesh: a bar 1 uu long and 0.4 uu thick on +X (UE).
        float w = UeSpace.LengthToGodot(0.4f);
        var box = new BoxMesh { Size = new Vector3(UeSpace.LengthToGodot(1f), w, w) };
        var mesh = new ArrayMesh();
        Godot.Collections.Array arrays = box.GetMeshArrays();
        var verts = (Vector3[])arrays[(int)Mesh.ArrayType.Vertex];
        for (int i = 0; i < verts.Length; i++)
        {
            verts[i].X += UeSpace.LengthToGodot(0.5f);
        }

        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _mesh = mesh;
        return _mesh;
    }
}
