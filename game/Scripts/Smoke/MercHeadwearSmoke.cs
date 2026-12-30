using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Net.Cosmetics;
using OpenScctGame.Render;
using OpenScctGame.Render.Characters;
using OpenScctGame.Render.Data;
using OpenScctGame.Render.Materials;
using OpenScctGame.Render.Post;
using OpenScctGame.UI;
using OpenScctGame.Views;

namespace OpenScctGame.Smoke;

/// <summary>
/// A merc's balaclavas on a pawn as another player's game draws him: from his replicated look, over the plain armour, a finish
/// and the skeleton, which has a face of its own. Each cut must change the face alone. The usual one must be the retail
/// material. In heat vision the covered parts must be as cool as the cloth: each cut has a heat skin of its own. With a window it also takes pictures from the front, from the
/// side and at 3 metres (SVM_PLAY_SHOTS).
/// </summary>
public sealed class MercHeadwearSmoke : SmokeTest
{
    public const string TestName = "merc-headwear";

    private sealed record View(string Name, float Angle, bool Far = false, int Mode = RenderK.RendMapNormal, string? Armour = null);

    private static readonly View[] s_views =
    [
        new("front", 0f), new("quarter", 40f), new("side", 90f), new("far", 15f, Far: true), new("desert", 25f, Armour: "merc.body.desert"),
        new("skeleton", 25f, Armour: "merc.body.skeleton"), new("night", 0f, Mode: RenderK.RendMapNight), new("heat", 0f, Mode: RenderK.RendMapThermal),
        new("emf", 0f, Mode: RenderK.RendMapEmf), new("motion", 0f, Mode: RenderK.RendMapMotion),
    ];

    private static readonly CosmeticItem?[] s_cuts = [null, .. CosmeticCatalog.Balaclavas];

    private readonly Dictionary<string, Material?[]> _usual = [];
    private SubViewport? _viewport;
    private Camera3D _camera = null!;
    private DisplaySpaceEffect _display = null!;
    private SimPawnView _view = null!;
    private SPAWNDEFENSE _pawn = null!;
    private RenderPack? _pack;
    private int _at, _cut, _frames;

    public override string Name => TestName;

    public override SmokeResult Step(SmokeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_viewport is null)
        {
            if (SkeletalModel.FindGlb("SPerso.DEF_01") is null) return SmokeResult.Fail("the converted merc is required");
            Build(context);
            Dress();
        }

        if (++_frames < 10) return SmokeResult.Running;
        View view = s_views[_at];
        string where = $"{view.Name} {s_cuts[_cut]?.Pattern ?? "usual"}";
        if (Check(view) is { } problem) return Finish(SmokeResult.Fail(where + ": " + problem));
        MenuPage.Shot(_viewport!, "headwear-" + where.Replace(' ', '-'));
        if (++_cut == s_cuts.Length)
        {
            _cut = 0;
            if (++_at == s_views.Length) return Finish(SmokeResult.Pass($"{s_cuts.Length} balaclavas in {s_views.Length} views"));
        }

        Dress();
        return SmokeResult.Running;
    }

    private SmokeResult Finish(SmokeResult result)
    {
        MaterialCompiler.SetVision(RenderK.RendMapNormal);
        _viewport!.QueueFree();
        return result;
    }

    private void Build(SmokeContext context)
    {
        MaterialCompiler.EnsureGlobals();
        _viewport = new SubViewport
        {
            Size = new Vector2I(640, 640), OwnWorld3D = true, ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Fxaa, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        context.Tree.Root.AddChild(_viewport);
        _display = new DisplaySpaceEffect { Settings = new DisplayPostSettings { GlowGate = false } };
        _camera = new Camera3D
        {
            Current = true, Near = 0.02f, Far = 100f, CullMask = RenderLayers.MainView, Environment = FaithfulView.CreateEnvironment(),
            Attributes = FaithfulView.CreateAttributes(), Compositor = new Compositor { CompositorEffects = [_display] },
        };
        _viewport.AddChild(_camera);
        _camera.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(100f, 100f) }, Position = new Vector3(0f, 0f, -20f),
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.16f, 0.18f, 0.2f) },
        });
        var world = new World(1, ENetMode.NM_Standalone);
        _pawn = world.Level.SpawnActor(new SPAWNDEFENSE(), default, default)!;
        _pawn.PlayerReplicationInfo = world.Level.SpawnActor(new PlayerReplicationInfo(), default, default);
        _pawn.HeatIntensity = _pawn.HeatOpacity = 1f;
        _view = new SimPawnView();
        _viewport.AddChild(_view);
        if (!_view.Bind(_pawn, null)) throw new InvalidOperationException("the merc has no model");
        _view.OnTick();
        _pack = RenderPack.Load(SkeletalModel.DefaultSharedRoot());
    }

    private void Dress()
    {
        _frames = 0;
        View view = s_views[_at];
        CosmeticLook look = CosmeticLook.Default.With(CosmeticSlot.Headwear, s_cuts[_cut]).With(CosmeticSlot.Body, CosmeticCatalog.Find(view.Armour));
        PlayerReplicationInfo pri = _pawn.PlayerReplicationInfo!;
        (pri.SvmLookLow, pri.SvmLookHigh) = look.Split();
        MaterialCompiler.SetVision(view.Mode);
        _display.Settings = new DisplayPostSettings { GlowGate = false, RendMap = view.Mode, Pack = _pack };
        _view.Draw(1f, 0f);
        SkeletalModel model = _view.Model!;
        model.Sampler.Play("WaitStAlFd0");
        model.Pose();
        var light = new ActorLightSet { Ambient = new Vector3(0.34f, 0.36f, 0.36f), Count = 2 };
        light.Lights[0] = Directional(new Vector3(0.5f, 0.7f, 0.9f), new Vector3(1f, 0.96f, 0.9f) * 0.75f);
        light.Lights[1] = Directional(new Vector3(-0.8f, 0.2f, 0.4f), new Vector3(0.55f, 0.6f, 0.7f) * 0.35f);
        model.Light(light);

        Aabb bounds = model.Meshes.Select(m => m.GlobalTransform * m.GetAabb()).Aggregate((a, b) => a.Merge(b));
        // The turn of the idle pose: this is where he looks.
        float angle = Mathf.DegToRad(view.Angle);
        var head = new Vector3(bounds.GetCenter().X, bounds.End.Y - (bounds.Size.Y * 0.09f), bounds.GetCenter().Z);
        int bone = Enumerable.Range(0, model.Skeleton.GetBoneCount()).FirstOrDefault(b => model.Skeleton.GetBoneName(b).ToString().EndsWith("Head", StringComparison.OrdinalIgnoreCase), -1);
        if (bone >= 0) head = (model.Skeleton.GlobalTransform * model.Skeleton.GetBoneGlobalPose(bone)).Origin + (Vector3.Up * 0.08f);
        _camera.Fov = view.Far ? 40f : 28f;
        _camera.Position = head + (new Vector3(Mathf.Cos(angle), 0.05f, Mathf.Sin(angle)) * (view.Far ? 3f : 0.85f));
        _camera.LookAt(head);
    }

    private static PackedLight Directional(Vector3 toLight, Vector3 colour)
    {
        Vector3 d = toLight.Normalized(), c = colour * RenderK.SunLightGain;
        return new PackedLight(new Vector4(d.X, d.Y, d.Z, -1f), new Vector4(c.X, c.Y, c.Z, 1f), new Vector4(0f, 0f, 0f, -2f));
    }

    /// <summary>The face alone takes the balaclava, and only while there is one.</summary>
    private string? Check(View view)
    {
        Material?[] drawn = [.. _view.Model!.Meshes.SelectMany(m => Enumerable.Range(0, m.Mesh.GetSurfaceCount()).Select(m.GetActiveMaterial))];
        if (s_cuts[_cut] is null)
        {
            _usual[view.Name] = drawn;
            return drawn.Any(Painted) ? "the usual balaclava is painted" : null;
        }

        Material?[] usual = _usual[view.Name];
        int[] changed = [.. Enumerable.Range(0, drawn.Length).Where(i => drawn[i] != usual[i])];
        if (view.Mode == RenderK.RendMapThermal && changed.Any(i => Heat(drawn[i]) is not { } heat || heat == Heat(usual[i]))) return "the heat skin still shows the usual holes";
        if (view.Mode is RenderK.RendMapThermal or RenderK.RendMapEmf) return changed.Length == 0 || changed.All(i => Painted(drawn[i])) ? null : "another surface changed";
        return changed.Length == 0 ? "the face did not change" : changed.All(i => Painted(drawn[i])) ? null : "another surface changed";
    }

    private static Rid? Heat(Material? material) => (material as ShaderMaterial)?.GetShaderParameter("tex_heat").As<Texture2D>()?.GetRid();

    private static bool Painted(Material? material) =>
        material?.ResourceName is { } name && CosmeticCatalog.Balaclavas.Any(b => name == PawnCosmetics.MercFace + "+" + b.Pattern);
}
