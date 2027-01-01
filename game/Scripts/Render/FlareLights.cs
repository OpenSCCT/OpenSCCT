using System;
using System.Collections.Generic;
using Godot;
using OpenScct.Core;
using OpenScct.Provenance;
using OpenScctGame.Render.Data;

namespace OpenScctGame.Render;

/// <summary>
/// Cube shadows for burning flares, an OpenSCCT addition (docs/RENDERING.md#flare-lights). The original's flare has no
/// shadows and stops at its zone's portals. Here it lights every surface in reach that it can see. Six depth cameras
/// per flare fill a shared atlas, a few faces a frame.
/// </summary>
[Provenance(ProvenanceKind.Estimated, "OpenSCCT addition: flares light across zones (Ryan, AquaD Entrance / Blue Room) and are shadowed by the world; not in the original")]
public sealed partial class FlareLights : Node3D
{
    public const string ParamRows = "svm_flares";
    public const string ParamCount = "svm_flare_count";
    public const string ParamDepth = "svm_flare_depth";

    /// <summary>The most flares lit at once, nearest first.</summary>
    public const int MaxFlares = 8;

    /// <summary>The most flares with a cube shadow, nearest first.</summary>
    public const int MaxShadowed = 4;

    /// <summary>Texels per flare row of the row texture (svm_world.gdshaderinc, svm_flare_light).</summary>
    private const int RowTexels = 5;

    /// <summary>Near plane of the shadow cameras (uu).</summary>
    private const float NearUnits = 2f;

    /// <summary>Far plane of the shadow cameras (uu). A flare reaches 25 x (25 + 1) = 650 uu.</summary>
    private const float FarUnits = 1000f;

    /// <summary>Depth bias (uu) and bias per uu of depth.</summary>
    private const float BiasUnits = 3f;
    private const float BiasSlope = 0.01f;

    /// <summary>The surface point moves this far along its normal before the shadow test (uu), against acne.</summary>
    private const float NormalOffsetUnits = 3f;

    /// <summary>Disc radius (texels) softening the shadow edges.</summary>
    private const float SoftRadius = 1.5f;

    /// <summary>How far the light source wavers with the flame (uu, each axis).</summary>
    private const float WaverUnits = 1.5f;

    /// <summary>Cube faces rendered per frame for a flare at rest. Depth lags by at most two frames.</summary>
    private const int FacesPerFrame = 2;

    /// <summary>A flare moving more than this per frame (uu: thrown, still flying) renders all six faces each frame.</summary>
    private const float MovingUnits = 1f;

    // The faces' forward and up axes (Godot space); the shader picks the same face for a direction.
    private static readonly Vector3[] FaceForward =
    [
        new(1f, 0f, 0f), new(-1f, 0f, 0f), new(0f, 1f, 0f), new(0f, -1f, 0f), new(0f, 0f, 1f), new(0f, 0f, -1f),
    ];

    private static readonly Vector3[] FaceUp =
    [
        new(0f, 1f, 0f), new(0f, 1f, 0f), new(0f, 0f, -1f), new(0f, 0f, 1f), new(0f, 1f, 0f), new(0f, 1f, 0f),
    ];

    private static readonly StringName s_rowsName = ParamRows;
    private static readonly StringName s_countName = ParamCount;
    private static readonly StringName s_depthName = ParamDepth;
    private static bool s_globalsAdded;
    private static int s_publishedCount;
    private static Image? s_rows;
    private static ImageTexture? s_rowsTexture;
    private static ImageTexture? s_noDepth;

    private readonly List<Flare> _frame = [];
    private readonly Cube?[] _cubes = new Cube?[MaxShadowed];
    private readonly Texture2Drd _atlasTexture = new();
    private int _faceSize;
    private Rid _atlas;
    private bool _atlasPending;
    private bool _bound;

    private readonly record struct Flare(object Key, LightEntry Light, float Distance2);

    public int Lit { get; private set; }

    public int Shadowed { get; private set; }

    /// <summary>Registers the template's flare parameters (once per process).</summary>
    public static void EnsureGlobals()
    {
        if (s_globalsAdded)
        {
            return;
        }

        s_rows = Image.CreateEmpty(RowTexels, MaxFlares, false, Image.Format.Rgbaf);
        s_rowsTexture = ImageTexture.CreateFromImage(s_rows);
        s_noDepth = ImageTexture.CreateFromImage(Image.CreateEmpty(1, 1, false, Image.Format.Rf));
        ShaderGlobals.Add(ParamRows, RenderingServer.GlobalShaderParameterType.Sampler2D, s_rowsTexture);
        ShaderGlobals.Add(ParamCount, RenderingServer.GlobalShaderParameterType.Int, 0);
        ShaderGlobals.Add(ParamDepth, RenderingServer.GlobalShaderParameterType.Sampler2D, s_noDepth);
        s_globalsAdded = true;
    }

    /// <summary>Adds a flare burning this frame. <paramref name="key"/> is its actor.</summary>
    public void Add(object key, LightEntry light, FVector camera)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(light);
        _frame.Add(new Flare(key, light, (light.Location - camera).SizeSquared()));
    }

    /// <summary>Writes this frame's flares to the template, places their cameras and starts a new frame.</summary>
    public void Flush(float time)
    {
        EnsureGlobals();
        _frame.Sort(static (a, b) => a.Distance2.CompareTo(b.Distance2));
        int lit = Math.Min(_frame.Count, MaxFlares);
        AssignCubes(lit);
        int shadowed = 0;
        int rows = 0;
        s_reach.Clear();
        for (int i = 0; i < lit; i++)
        {
            Flare f = _frame[i];
            Cube? cube = CubeOf(f.Key);
            FVector at = f.Light.Location + Waver(time, f.Light.Seed);
            bool dark = cube is not null && !cube.Lights;
            cube?.Render(UeSpace.ToGodot(f.Light.Location), UeSpace.ToGodot(at));
            if (dark)
            {
                // Its tile still holds another light's depth: dark until its own depth is in.
                continue;
            }

            PackedLight p = ActorLighting.PackWorld(f.Light with { Location = at }, 1f);
            SetRow(rows, 0, p.Pos);
            s_reach.Add(p.Pos);
            SetRow(rows, 1, p.Col);
            SetRow(rows, 2, p.Spot);
            SetRow(rows, 3, new Vector4(cube?.Row ?? -1, UeSpace.LengthToGodot(BiasUnits), UeSpace.LengthToGodot(NormalOffsetUnits), SoftRadius));
            SetRow(rows, 4, new Vector4(1f / Cube.Widen(_faceSize), _faceSize, BiasSlope, 0f));
            rows++;
            shadowed += cube is null ? 0 : 1;
        }

        foreach (Cube? cube in _cubes)
        {
            cube?.Tick();
        }

        BindAtlas();
        // With no lit flares the shader never reads the row texture.
        if (rows != 0)
        {
            s_rowsTexture!.Update(s_rows);
        }
        PublishCount(rows);
        Lit = rows;
        Shadowed = shadowed;
        _frame.Clear();
    }

    private static readonly System.Collections.Generic.List<Vector4> s_reach = [];

    /// <summary>The lit flares of the last <see cref="Flush"/>: position and radius in metres, as their rows hold them.</summary>
    internal static System.Collections.Generic.IReadOnlyList<Vector4> Reach => s_reach;

    private static void PublishCount(int rows)
    {
        if (s_publishedCount == rows) return;
        ShaderGlobals.Set(s_countName, rows);
        s_publishedCount = rows;
    }

    /// <summary>The flame's waver: a few uu, smooth, different for each flare.</summary>
    private static FVector Waver(float time, int seed)
    {
        float s = (seed & 0xffff) * 0.001f;
        return new FVector(
            WaverUnits * (MathF.Sin((time * 11.3f) + s) * 0.6f + MathF.Sin((time * 23.7f) + (s * 2.1f)) * 0.4f),
            WaverUnits * (MathF.Sin((time * 13.1f) + (s * 1.3f)) * 0.6f + MathF.Sin((time * 19.9f) + (s * 0.7f)) * 0.4f),
            WaverUnits * 0.7f * MathF.Sin((time * 17.3f) + (s * 1.7f)));
    }

    private Cube? CubeOf(object key)
    {
        foreach (Cube? c in _cubes)
        {
            if (c is not null && ReferenceEquals(c.Key, key))
            {
                return c;
            }
        }

        return null;
    }

    /// <summary>Gives cubes to the nearest flares. A lit flare keeps its cube, so shadows do not hop.</summary>
    private void AssignCubes(int lit)
    {
        foreach (Cube? c in _cubes)
        {
            if (c?.Key is not { } key)
            {
                continue;
            }

            bool kept = false;
            for (int i = 0; i < lit && !kept; i++)
            {
                kept = ReferenceEquals(_frame[i].Key, key);
            }

            if (!kept)
            {
                c.Release();
            }
        }

        for (int i = 0; i < lit; i++)
        {
            object key = _frame[i].Key;
            if (CubeOf(key) is not null)
            {
                continue;
            }

            int free = Array.FindIndex(_cubes, c => c is null || c.Key is null);
            if (free < 0)
            {
                break;
            }

            EnsureAtlas();
            Cube cube = _cubes[free] ??= new Cube(this, free, _faceSize, () => _atlas);
            cube.Take(key);
        }
    }

    private static void SetRow(int row, int texel, Vector4 v) => s_rows!.SetPixel(texel, row, new Color(v.X, v.Y, v.Z, v.W));

    /// <summary>Asks the render thread for the cube atlas (six faces across, one cube per row).</summary>
    private void EnsureAtlas()
    {
        if (_faceSize == 0)
        {
            // A quarter of the spot shadow map is enough for a flare's short reach (about 5 uu a texel at 256).
            _faceSize = Math.Clamp(SpotShadowLight.MapSize / 4, 128, 256);
        }

        if (_atlas.IsValid || _atlasPending)
        {
            return;
        }

        _atlasPending = true;
        int width = _faceSize * 6;
        int height = _faceSize * MaxShadowed;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            RenderingDevice? rd = RenderingServer.GetRenderingDevice();
            if (rd is not null)
            {
                _atlas = rd.TextureCreate(new RDTextureFormat
                {
                    Format = RenderingDevice.DataFormat.R32Sfloat,
                    Width = (uint)width,
                    Height = (uint)height,
                    UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.StorageBit,
                }, new RDTextureView());
            }

            _atlasPending = false;
        }));
    }

    private void BindAtlas()
    {
        Rid atlas = _atlas;
        if (atlas.IsValid && (!_bound || _atlasTexture.TextureRdRid != atlas))
        {
            _atlasTexture.TextureRdRid = atlas;
            ShaderGlobals.Set(s_depthName, _atlasTexture);
            _bound = true;
        }
    }

    public override void _ExitTree()
    {
        foreach (Cube? c in _cubes)
        {
            c?.Dispose();
        }

        Array.Clear(_cubes);
        if (s_globalsAdded)
        {
            PublishCount(0);
            if (_bound && s_noDepth is not null)
            {
                ShaderGlobals.Set(s_depthName, s_noDepth);
            }
        }

        _bound = false;
        _atlasTexture.TextureRdRid = default;
        Rid atlas = _atlas;
        _atlas = default;
        if (atlas.IsValid)
        {
            RenderingServer.CallOnRenderThread(Callable.From(() => RenderingServer.GetRenderingDevice()?.FreeRid(atlas)));
        }

        base._ExitTree();
    }

    /// <summary>The six shadow cameras of one flare, writing row <see cref="Row"/> of the atlas.</summary>
    private sealed class Cube : IDisposable
    {
        private const int AllFaces = (1 << 6) - 1;

        private readonly SubViewport[] _viewports = new SubViewport[6];
        private readonly Camera3D[] _cameras = new Camera3D[6];
        private readonly ShadowDepthCapture[] _captures = new ShadowDepthCapture[6];
        private int _rendered;
        private int _readyFrames;
        private int _next;
        private Vector3? _last;

        public Cube(Node parent, int row, int size, Func<Rid> atlas)
        {
            Row = row;
            float near = UeSpace.LengthToGodot(NearUnits);
            float far = UeSpace.LengthToGodot(FarUnits);
            float fov = Mathf.RadToDeg(2f * MathF.Atan(Widen(size)));
            for (int f = 0; f < 6; f++)
            {
                _captures[f] = new ShadowDepthCapture(new Vector2I(size, size), near, far, new Vector2I(f * size, row * size), false, atlas);
                _viewports[f] = new SubViewport
                {
                    Name = $"FlareShadow{row}_{f}",
                    Size = new Vector2I(size, size),
                    Msaa3D = Godot.Viewport.Msaa.Disabled,
                    PositionalShadowAtlasSize = 0,
                    RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
                };
                _cameras[f] = new Camera3D
                {
                    Name = "FlareCamera",
                    KeepAspect = Camera3D.KeepAspectEnum.Height,
                    Projection = Camera3D.ProjectionType.Perspective,
                    Fov = fov,
                    Near = near,
                    Far = far,
                    CullMask = RenderLayers.FlareShadow,
                    Environment = FaithfulView.CreateEnvironment(),
                    Attributes = FaithfulView.CreateAttributes(),
                    Compositor = new Compositor { CompositorEffects = new Godot.Collections.Array<CompositorEffect> { _captures[f] } },
                    Current = true,
                };
                _viewports[f].AddChild(_cameras[f]);
                parent.AddChild(_viewports[f]);
                Diagnostics.ViewportTimings.Register(_viewports[f], Diagnostics.ViewportTimings.FlareFace);
            }
        }

        /// <summary>The cube's row of the atlas.</summary>
        public int Row { get; }

        /// <summary>The flare the cube follows, or null while free.</summary>
        public object? Key { get; private set; }

        /// <summary>Every face has rendered for the cube's own flare (a frame ago or more): the flare may light with it.</summary>
        public bool Lights => _readyFrames >= 1 && Array.TrueForAll(_captures, c => c.Ready);

        /// <summary>The faces see a little past 90 degrees, so a lookup at an edge stays inside its tile.</summary>
        public static float Widen(int size) => 1f + (4f / Math.Max(1, size));

        public void Take(object key)
        {
            Key = key;
            _rendered = 0;
            _readyFrames = 0;
            _last = null;
        }

        public void Release()
        {
            Key = null;
            foreach (SubViewport v in _viewports)
            {
                v.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            }
        }

        /// <summary>
        /// Renders this frame's faces from <paramref name="at"/> (the place with the waver): all six while the cube is
        /// new or the flare moves, else the next <see cref="FacesPerFrame"/>.
        /// </summary>
        public void Render(Vector3 flare, Vector3 at)
        {
            bool moving = _last is not { } last || last.DistanceTo(flare) > UeSpace.LengthToGodot(MovingUnits);
            _last = flare;
            if (moving || _rendered != AllFaces)
            {
                for (int f = 0; f < 6; f++)
                {
                    RenderFace(f, at);
                }

                return;
            }

            for (int i = 0; i < FacesPerFrame; i++)
            {
                RenderFace(_next, at);
                _next = (_next + 1) % 6;
            }
        }

        private void RenderFace(int f, Vector3 at)
        {
            Vector3 forward = FaceForward[f];
            Vector3 up = FaceUp[f];
            _cameras[f].GlobalTransform = new Transform3D(new Basis(forward.Cross(up), up, -forward), at);
            _viewports[f].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            _rendered |= 1 << f;
        }

        /// <summary>Counts the frames since every face rendered for the cube's flare.</summary>
        public void Tick()
        {
            if (Key is not null && _rendered == AllFaces && _readyFrames < 2)
            {
                _readyFrames++;
            }
        }

        public void Dispose()
        {
            Release();
            foreach (ShadowDepthCapture c in _captures)
            {
                c.Release();
            }

            foreach (SubViewport v in _viewports)
            {
                v.QueueFree();
            }
        }
    }
}
