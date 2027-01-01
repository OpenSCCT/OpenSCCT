using System;
using System.Runtime.InteropServices;
using Godot;
using OpenScct.Provenance;
using OpenScctGame.Render.Data;

namespace OpenScctGame.Render.Post;

/// <summary>What the display-space pass does this frame. Set from the main thread, read on the render thread.</summary>
public sealed record DisplayPostSettings
{
    /// <summary>
    /// The view's distance fog: display colour, start and end in uu. From the zone's ZoneInfo.bDistanceFog, or EMF's
    /// own.
    /// </summary>
    public bool Fog { get; init; }

    public Color FogColor { get; init; }

    public float FogStart { get; init; }

    public float FogEnd { get; init; }

    public PortalFogFrame? PortalFog { get; init; }

    /// <summary>The camera's materials already evaluated fog at their own surface depth.</summary>
    public bool SurfaceFogApplied { get; init; }

    /// <summary>The glow composite's dark gate (applies whenever PlayerController.DoGlow is on, even at threshold 255).</summary>
    public bool GlowGate { get; init; } = true;

    /// <summary>
    /// LevelInfo.GlowThreshold: what is brighter than this / 255 glows, in the normal view. 255: none.
    /// </summary>
    public int GlowThreshold { get; init; } = 255;

    /// <summary>PlayerController.RendMap: 5 normal, 34 night, 36 thermal, 37 motion, 38 EMF.</summary>
    public int RendMap { get; init; } = RenderK.RendMapNormal;

    /// <summary>LevelInfo.MTVSlope and MTVOffset (motion vision ramp).</summary>
    public int MtvSlope { get; init; } = RenderK.DefaultMtvSlope;

    public int MtvOffset { get; init; } = RenderK.DefaultMtvOffset;

    /// <summary>The shared render pack. Without it the grain is a stand-in and thermal has no table.</summary>
    public RenderPack? Pack { get; init; }

    /// <summary>The final sRGB decode. Off only for diagnostics.</summary>
    public bool Linearize { get; init; } = true;

    public float Near { get; init; } = RenderK.NearClipUnits;

    public float Far { get; init; } = RenderK.FarClipUnits;

    /// <summary>
    /// Parts of the picture (0..1) that motion vision redraws in clean monochrome (ASMotionTrackingVision::Tick,
    /// 0x10ac0e30). At most <see cref="MaxCleanRects"/>.
    /// </summary>
    public Rect2[] CleanRects { get; init; } = [];

    public const int MaxCleanRects = 8;

    /// <summary>Screen pixel rectangles to parts of the picture.</summary>
    public static Rect2[] Normalize(System.Collections.Generic.IReadOnlyList<Rect2> rects, Vector2 screen)
    {
        ArgumentNullException.ThrowIfNull(rects);
        if (rects.Count == 0 || screen.X <= 0f || screen.Y <= 0f)
        {
            return [];
        }

        var parts = new Rect2[Math.Min(rects.Count, MaxCleanRects)];
        for (int i = 0; i < parts.Length; i++)
        {
            Rect2 r = rects[i].Abs();
            parts[i] = new Rect2(r.Position / screen, r.Size / screen);
        }

        return parts;
    }
}

/// <summary>
/// The Faithful pipeline's post pass, after the transparent pass: glow gate, blur pyramid, the vision pass of RendMap,
/// then an exact sRGB decode. Godot's Linear tonemapper at exposure 1 encodes that back, so the original's display
/// values reach the screen. docs/RENDERING.md#display-space, #vision-modes.
/// </summary>
/// <remarks>Registered views apply fog in their materials. This pass only fogs the others.</remarks>
[PortOf("eng:Render.DisplaySpace", Spec = "docs/RENDERING.md#display-space")]
public partial class DisplaySpaceEffect : CompositorEffect
{
    public const string ShaderPath = "res://Shaders/svm_display_post.glsl";
    public const string BlurShaderPath = "res://Shaders/svm_vision_blur.glsl";
    public const string GlowShaderPath = "res://Shaders/svm_glow.glsl";
    public const string NormalShaderPath = "res://Shaders/svm_display_normal.glsl";
    public const string BrightShaderPath = "res://Shaders/svm_glow_bright.glsl";
    private const int NoiseSize = 128;
    private const int ParamVectors = 17 + DisplayPostSettings.MaxCleanRects;

    private RenderingDevice? _rd;
    private Rid _shader;
    private Rid _pipeline;
    private Rid _blurShader;
    private Rid _blurPipeline;
    private Rid _glowShader;
    private Rid _glowPipeline;
    private Rid _normalShader;
    private Rid _normalPipeline;
    private Rid _brightShader;
    private Rid _brightPipeline;
    private Rid _bright;
    private Rid _nearest;
    private Rid _linearRepeat;
    private Rid _linearClamp;
    private Rid _noise;
    private Rid _lut;
    private Rid _sonar;
    private Rid _portalFog;
    private int _portalFogBytes;
    private PortalFogFrame? _uploadedPortalFog;
    private readonly Rid[] _params = new Rid[2];
    // The vision levels (RenderK.BlurTargets), then the glow's two further runs, at RenderK.PostDetailScale. Remade
    // when the frame width crosses its thresholds.
    private static readonly Vector2I[] BaseLevelSizes = [.. RenderK.BlurTargets, .. RenderK.GlowExtraTargets];
    private Vector2I[] _levelSizes = BaseLevelSizes;
    private Vector2I _brightSize = RenderK.GlowBrightTarget;
    private Vector2I _detail = Vector2I.One;
    private readonly Rid[] _levels = new Rid[BaseLevelSizes.Length];
    // Made once per detail scale. They hold only this effect's resources and are freed before them.
    private readonly Rid[] _levelSets = new Rid[BaseLevelSizes.Length];
    private readonly Rid[] _glowPairSets = new Rid[BaseLevelSizes.Length / 2];
    private RenderPack? _uploaded;
    private volatile DisplayPostSettings _settings = new();
    private uint _frame;
    private uint _grain = 0x2545F491u;
    // The colour buffer as a storage image (a copy of it with MSAA, rl:gfx.aa).
    private readonly StorageColor _storage = new("display post");
    private readonly BloomPrefilter _bloomPrefilter = new();

    public DisplaySpaceEffect()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
        AccessResolvedColor = true;
        AccessResolvedDepth = true;
        RenderingServer.CallOnRenderThread(Callable.From(InitOnRenderThread));
    }

    public DisplayPostSettings Settings
    {
        get => _settings;
        set => _settings = value ?? new DisplayPostSettings();
    }

    /// <summary>The RendMap of the last frame drawn (written on the render thread), or -1.</summary>
    public int LastDrawnRendMap => _lastDrawnRendMap;

    private volatile int _lastDrawnRendMap = -1;

    /// <summary>Clean view rectangles the last drawn frame redrew (render thread writes).</summary>
    public int LastDrawnCleanRects => _lastDrawnCleanRects;

    private volatile int _lastDrawnCleanRects;
    private bool _released;
    private volatile bool _warmupRequested;
    private volatile bool _warmupComplete;

    /// <summary>Prepare the view's vision blur/glow descriptors at its actual resolution before gameplay.</summary>
    public void Preload() => _warmupRequested = true;

    public bool WarmupComplete => _warmupComplete || Error is not null || !Enabled || _released;

    public bool Ready => _pipeline.IsValid && _blurPipeline.IsValid && _glowPipeline.IsValid;

    public string? Error { get; private set; }

    /// <summary>True once the render pack's thermal table, grain and sonar are on the GPU.</summary>
    public bool HasPackTextures { get; private set; }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete)
        {
            Release();
        }

        base._Notification(what);
    }

    /// <summary>
    /// Frees the GPU resources on the render thread. Nothing is drawn afterwards. Without this a closed play session
    /// keeps them until the process ends.
    /// </summary>
    public void Release()
    {
        if (_released || _rd is not { } rd)
        {
            return;
        }

        _released = true;
        Rid[] rids = [.. _levelSets, .. _glowPairSets, _nearest, _linearRepeat, _linearClamp, _noise, _lut, _sonar, _portalFog, .. _params, .. _levels, _bright];
        Rid[] shaders = [_shader, _blurShader, _glowShader, _normalShader, _brightShader];
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            // On the render thread, between frames: the pass stops drawing before its resources go.
            _rd = null;
            _storage.Free();
            _bloomPrefilter.Free(rd);
            foreach (Rid rid in rids)
            {
                if (rid.IsValid)
                {
                    rd.FreeRid(rid);
                }
            }

            // Shaders and pipelines are shared with other views (ComputeShaderSource).
            foreach (Rid shader in shaders)
            {
                ComputeShaderSource.ReleaseShared(rd, shader);
            }
        }));
    }

    private void InitOnRenderThread()
    {
        _rd = RenderingServer.GetRenderingDevice();
        if (_rd is null)
        {
            Error = "no RenderingDevice (compatibility renderer or headless)";
            return;
        }

        if (!Compile(ShaderPath, "svm_display_post", out _shader, out _pipeline) ||
            !Compile(BlurShaderPath, "svm_vision_blur", out _blurShader, out _blurPipeline) ||
            !Compile(GlowShaderPath, "svm_glow", out _glowShader, out _glowPipeline) ||
            !Compile(NormalShaderPath, "svm_display_normal", out _normalShader, out _normalPipeline) ||
            !Compile(BrightShaderPath, "svm_glow_bright", out _brightShader, out _brightPipeline))
        {
            return;
        }

        _nearest = _rd.SamplerCreate(new RDSamplerState
        {
            MinFilter = RenderingDevice.SamplerFilter.Nearest,
            MagFilter = RenderingDevice.SamplerFilter.Nearest,
        });
        _linearRepeat = _rd.SamplerCreate(new RDSamplerState
        {
            MinFilter = RenderingDevice.SamplerFilter.Linear,
            MagFilter = RenderingDevice.SamplerFilter.Linear,
            RepeatU = RenderingDevice.SamplerRepeatMode.Repeat,
            RepeatV = RenderingDevice.SamplerRepeatMode.Repeat,
        });
        _linearClamp = _rd.SamplerCreate(new RDSamplerState
        {
            MinFilter = RenderingDevice.SamplerFilter.Linear,
            MagFilter = RenderingDevice.SamplerFilter.Linear,
            RepeatU = RenderingDevice.SamplerRepeatMode.ClampToEdge,
            RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge,
        });
        _noise = Upload(GaussNoise(), NoiseSize, NoiseSize);
        _lut = Upload([255, 255, 255, 255], 1, 1);
        _sonar = Upload([255, 255, 255, 255], 1, 1);
        _portalFog = _rd.StorageBufferCreate(16);
        _portalFogBytes = 16;
        // One block per stage, so a frame's second dispatch does not see the first one's block rewritten.
        _params[0] = _rd.UniformBufferCreate(ParamVectors * 16);
        _params[1] = _rd.UniformBufferCreate(ParamVectors * 16);
        MakeTargets(Vector2I.One);
    }

    private int _pyramidScale = 1;
    private Rid _sampledBlurFrame;
    private bool _blurFrameCanSample;
    private static readonly bool s_manualVisionFilter = System.Environment.GetEnvironmentVariable("SVM_VISION_FRAME_FILTER") == "manual";

    /// <summary>The pyramid levels and the bright target at <paramref name="detail"/> (x and y factors), freeing the old ones.</summary>
    private void MakeTargets(Vector2I detail, int pyramidScale = 1)
    {
        RenderingDevice rd = _rd!;
        foreach (Rid set in (Rid[])[.. _levelSets, .. _glowPairSets])
        {
            if (set.IsValid && rd.UniformSetIsValid(set))
            {
                rd.FreeRid(set);
            }
        }

        foreach (Rid texture in (Rid[])[.. _levels, _bright])
        {
            if (texture.IsValid)
            {
                rd.FreeRid(texture);
            }
        }

        Array.Fill(_levelSets, default);
        Array.Fill(_glowPairSets, default);
        _detail = detail;
        _pyramidScale = pyramidScale;
        _levelSizes = Array.ConvertAll(BaseLevelSizes, v => v * detail);
        for (int i = 0; i < RenderK.BlurTargets.Length; i++) _levelSizes[i] *= pyramidScale;
        _brightSize = RenderK.GlowBrightTarget * detail;
        for (int i = 0; i < _levels.Length; i++)
        {
            // High-resolution EMF needs the third vertical intermediate for its 4:1 shrink.
            _levels[i] = i < RenderK.BlurTargets.Length || (i & 1) != 0 || pyramidScale > 1 && i == 4
                ? Target(_levelSizes[i]) : default;
        }

        _bright = Target(_brightSize);
    }

    private Rid Target(Vector2I size) => _rd!.TextureCreate(new RDTextureFormat
    {
        Format = RenderingDevice.DataFormat.R16G16B16A16Sfloat,
        Width = (uint)size.X,
        Height = (uint)size.Y,
        UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.StorageBit,
    }, new RDTextureView());

    private bool Compile(string path, string name, out Rid shader, out Rid pipeline)
    {
        if (!ComputeShaderSource.AcquireShared(_rd!, path, name, out shader, out pipeline, out string? error))
        {
            Error = name + ": " + error;
            GD.PushError(Error);
            return false;
        }

        return true;
    }

    private Rid Upload(byte[] rgbaOrR8, int width, int height)
    {
        bool single = rgbaOrR8.Length == width * height;
        return _rd!.TextureCreate(new RDTextureFormat
        {
            Format = single ? RenderingDevice.DataFormat.R8Unorm : RenderingDevice.DataFormat.R8G8B8A8Unorm,
            Width = (uint)width,
            Height = (uint)height,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit,
        }, new RDTextureView(), new Godot.Collections.Array<byte[]> { rgbaOrR8 });
    }

    /// <summary>Replaces a texture with a pack image (raw RGBA8 values).</summary>
    private void Replace(ref Rid texture, Image? image)
    {
        if (image is null || image.IsEmpty())
        {
            return;
        }

        Image copy = (Image)image.Duplicate();
        if (copy.GetFormat() != Image.Format.Rgba8)
        {
            copy.Convert(Image.Format.Rgba8);
        }

        Rid next = Upload(copy.GetData(), copy.GetWidth(), copy.GetHeight());
        if (texture.IsValid)
        {
            _rd!.FreeRid(texture);
        }

        texture = next;
    }

    private void UploadPack(RenderPack pack)
    {
        Replace(ref _noise, pack.Image(RenderPack.Noise));
        Replace(ref _lut, pack.Image(RenderPack.ThermalTable));
        Replace(ref _sonar, pack.Image(RenderPack.Sonar));
        HasPackTextures = pack.Image(RenderPack.ThermalTable) is not null && pack.Image(RenderPack.Noise) is not null;
        _uploaded = pack;
    }

    /// <summary>
    /// A stand-in for Engine.Noise0_gauss (128 x 128, mean 0.5): seeded grain, so every run draws the same.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "mean 0.5 and spread of Engine.Noise0_gauss (std 0.085 measured on the converted texture)")]
    private static byte[] GaussNoise()
    {
        var bytes = new byte[NoiseSize * NoiseSize];
        uint state = 0x9E3779B9u;
        float Next()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state + 0.5f) / 4294967296f;
        }

        for (int i = 0; i < bytes.Length; i++)
        {
            float u1 = Next();
            float u2 = Next();
            float g = MathF.Sqrt(-2f * MathF.Log(u1)) * MathF.Cos(2f * MathF.PI * u2);
            float v = 0.5f + (g * RenderK.NightVisionNoiseSigma);
            bytes[i] = (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        }

        return bytes;
    }

    /// <summary>The next of the grain's random numbers in [0, 1). Seeded, so renders repeat.</summary>
    private float NextGrain()
    {
        _grain ^= _grain << 13;
        _grain ^= _grain >> 17;
        _grain ^= _grain << 5;
        return (_grain >> 8) / 16777216f;
    }

    /// <summary>True when the mode reads the blur pyramid (thermal heat, motion and EMF scenes).</summary>
    [Provenance(ProvenanceKind.Decoded, "thermal post 0x10964d30, motion 0x10963dc0 and EMF 0x10965680 each run 0x10967d70 twice")]
    public static bool UsesPyramid(int rendMap) => rendMap is RenderK.RendMapThermal or RenderK.RendMapMotion or RenderK.RendMapEmf;

    /// <summary>True when the mode draws the normal scene (thermal and EMF draw their own passes).</summary>
    public static bool DrawsNormalScene(int rendMap) => rendMap is not (RenderK.RendMapThermal or RenderK.RendMapEmf);

    /// <summary>True when the mode takes distance fog: every mode but thermal (EMF has a fog of its own).</summary>
    [Provenance(ProvenanceKind.Decoded, "scene fog setup 0x10a15fb8: no SetDistanceFog for RendMap 36 (and 35)")]
    public static bool TakesFog(int rendMap) => rendMap != RenderK.RendMapThermal;

    /// <summary>
    /// Whether the frame runs the glow gate and glow. The night pass (0x10963090) reads the scene before them. The
    /// other vision passes have their own.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "glow driver 0x10967740 is called by the normal composite 0x10966010 (mode 0) and the night pass (mode 1) only")]
    public static bool RunsGlowComposite(int rendMap) => rendMap is RenderK.RendMapNormal or RenderK.RendMapBinoculars;

    /// <summary>The bright pass threshold (0..1), or null when nothing can pass it (255).</summary>
    [Provenance(ProvenanceKind.Decoded, "0x10966010: GlowThreshold byte x 1/255 (0x10c10a5c) into c5.a; cnd keeps L > T, and L is at most 1")]
    public static float? GlowCut(int glowThreshold) => glowThreshold >= 255 ? null : Math.Max(0, glowThreshold) / 255f;

    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        // Release both wrappers here, on the render thread. Left to the finalizer, the scene buffers' wrapper can free
        // a closed viewport's GPU resources on the wrong thread and crash the process at exit.
        using RenderData? frameData = renderData;
        using RenderSceneBuffers? sceneBuffers = renderData?.GetRenderSceneBuffers();
        if (_rd is null || !Ready || sceneBuffers is not RenderSceneBuffersRD buffers)
        {
            return;
        }

        Vector2I size = buffers.GetInternalSize();
        if (size.X <= 0 || size.Y <= 0)
        {
            return;
        }

        DisplayPostSettings s = _settings;
        int pyramidScale = UsesPyramid(s.RendMap) ? RenderK.VisionPyramidScale : 1;
        if (RenderK.PostDetailScale(size.X) is var detail && (detail != _detail || pyramidScale != _pyramidScale))
        {
            MakeTargets(detail, pyramidScale);
            GD.Print($"SVM_VISION_PYRAMID scale={pyramidScale} levels={_levelSizes[1]}/{_levelSizes[3]} detail={detail}");
        }

        if (!s.SurfaceFogApplied && s.PortalFog is { } portal && !ReferenceEquals(portal, _uploadedPortalFog))
        {
            byte[] data = MemoryMarshal.AsBytes(portal.Data.AsSpan()).ToArray();
            if (data.Length > _portalFogBytes)
            {
                _rd.FreeRid(_portalFog);
                _portalFogBytes = data.Length;
                _portalFog = _rd.StorageBufferCreate((uint)_portalFogBytes);
            }
            _rd.BufferUpdate(_portalFog, 0, (uint)data.Length, data);
            _uploadedPortalFog = portal;
        }
        if (s.Pack is not null && !ReferenceEquals(s.Pack, _uploaded))
        {
            UploadPack(s.Pack);
        }

        _frame++;
        float angle = NextGrain() * RenderK.NoiseAngleRange;
        float offU = NextGrain();
        float offV = NextGrain();
        int mode = s.RendMap;
        // Only the vision modes use grain. Leaving it alone in other views lets their parameter block stay on the GPU.
        bool grain = mode is >= RenderK.RendMapNight and <= RenderK.RendMapEmf;
        _lastDrawnRendMap = mode;
        _lastDrawnCleanRects = mode == RenderK.RendMapMotion ? Math.Min(s.CleanRects.Length, DisplayPostSettings.MaxCleanRects) : 0;
        bool fog = !s.SurfaceFogApplied && TakesFog(mode) && (s.Fog || s.PortalFog is not null);
        // Normal frame only. Night vision has its own glow term, which is not ported.
        bool gate = s.GlowGate && RunsGlowComposite(mode);
        float? cut = gate ? GlowCut(s.GlowThreshold) : null;
        bool glow = cut is not null;
        float slope = 1f + (3f * s.MtvSlope / 255f);
        Span<float> values =
        [
            s.FogColor.R, s.FogColor.G, s.FogColor.B, fog ? s.PortalFog is null ? 1f : 2f : 0f,
            UeSpace.LengthToGodot(s.FogStart), UeSpace.LengthToGodot(s.FogEnd), UeSpace.LengthToGodot(s.Near), UeSpace.LengthToGodot(s.Far),
            gate ? 1f : 0f, RenderK.GlowGateGain, RenderK.GlowGateOffset, glow ? 1f : 0f,
            RenderK.GlowGateLuma.X, RenderK.GlowGateLuma.Y, RenderK.GlowGateLuma.Z, 0f,
            mode, 0f, size.X, size.Y,
            grain ? MathF.Cos(angle) : 0f, grain ? MathF.Sin(angle) : 0f, grain ? offU : 0f, grain ? offV : 0f,
            1f / NoiseSize, 1f / NoiseSize, RenderK.SonarTiles.X, RenderK.SonarTiles.Y,
            RenderK.NightVisionTint.X, RenderK.NightVisionTint.Y, RenderK.NightVisionTint.Z, RenderK.NightVisionGain,
            RenderK.NightVisionLuma.X, RenderK.NightVisionLuma.Y, RenderK.NightVisionLuma.Z, s.Linearize ? 1f : 0f,
            RenderK.ThermalBlurAlpha, RenderK.ThermalLevelMix, RenderK.ThermalLutGain, 0f,
            2f * slope, s.MtvOffset / 255f, RenderK.MotionRampScale, RenderK.MotionFoldAt,
            RenderK.MotionLow.R, RenderK.MotionLow.G, RenderK.MotionLow.B, 0f,
            RenderK.MotionHigh.R, RenderK.MotionHigh.G, RenderK.MotionHigh.B, 0f,
            RenderK.MotionFold.X, RenderK.MotionFold.Y, RenderK.MotionFold.Z, 0f,
            RenderK.EmfGain, s.RendMap == RenderK.RendMapMotion ? Math.Min(s.CleanRects.Length, DisplayPostSettings.MaxCleanRects) : 0f, 0f, 0f,
            RenderK.MotionCleanTint.X, RenderK.MotionCleanTint.Y, RenderK.MotionCleanTint.Z, RenderK.MotionCleanGain,
            RenderK.MotionCleanBias.X, RenderK.MotionCleanBias.Y, RenderK.MotionCleanBias.Z, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
        ];
        for (int i = 0; i < Math.Min(s.CleanRects.Length, DisplayPostSettings.MaxCleanRects); i++)
        {
            Rect2 r = s.CleanRects[i];
            int at = (17 * 4) + (i * 4);
            values[at] = r.Position.X;
            values[at + 1] = r.Position.Y;
            values[at + 2] = r.End.X;
            values[at + 3] = r.End.Y;
        }

        bool pyramid = UsesPyramid(mode);
        uint views = buffers.GetViewCount();
        for (uint view = 0; view < views; view++)
        {
            // The legacy one-argument binding can return the MSAA image. These passes require the resolved layer.
            Rid color = _storage.Begin(_rd, buffers.GetColorLayer(view, false), size);
            if (!color.IsValid)
            {
                continue;
            }

            Rid depth = buffers.GetDepthLayer(view, false);
            if (_warmupRequested && !_warmupComplete)
            {
                // Write only this effect's scratch targets, so loading never touches the live vision mode or the colour
                // buffer.
                Glow(color, size, 228f / 255f, emf: true);
                Blur(color, size, _levels[0], new Vector2(0f, 1f), fromFrame: true);
                Blur(_levels[0], _levelSizes[0], _levels[1], new Vector2(1f, 0f), fromFrame: false);
                Blur(_levels[1], _levelSizes[1], _levels[2], new Vector2(0f, 1f), fromFrame: false);
                Blur(_levels[2], _levelSizes[2], _levels[3], new Vector2(1f, 0f), fromFrame: false);
                _warmupComplete = true;
            }
            if (glow)
            {
                // The bright pass reads the fogged scene, so fog runs first.
                if (fog)
                {
                    Main(values, StageFog, color, depth, size);
                }

                _rd.CaptureTimestamp("Display Glow");
                Glow(color, size, cut!.Value);
                _rd.CaptureTimestamp("Display Main");
                if (LeanNormal) Normal(color, size, gate, glow: true, s.Linearize);
                else Main(values, StageGlow | StageVision, color, depth, size);
                _rd.CaptureTimestamp("Display End");
            }
            else if (pyramid)
            {
                if (fog || gate)
                {
                    Main(values, mode == RenderK.RendMapEmf ? StageFog : StageFog | StageGlow, color, depth, size);
                }

                if (mode == RenderK.RendMapEmf)
                {
                    // 0x109678b0: threshold the inverted scene, blur four levels, remove the mask interior with
                    // SRCALPHASAT, then multiply the scene by 1 - halo.
                    Glow(color, size, 228f / 255f, emf: true);
                    Main(values, StageGlow, color, depth, size);
                }

                Blur(color, size, _levels[0], new Vector2(0f, 1f), fromFrame: true);
                Blur(_levels[0], _levelSizes[0], _levels[1], new Vector2(1f, 0f), fromFrame: false);
                Blur(_levels[1], _levelSizes[1], _levels[2], new Vector2(0f, 1f), fromFrame: false);
                Blur(_levels[2], _levelSizes[2], _levels[3], new Vector2(1f, 0f), fromFrame: false);
                Main(values, StageVision, color, depth, size);
            }
            else
            {
                // The normal view without fallback fog: the gate and the decode alone, in a shader that holds no more.
                _rd.CaptureTimestamp("Display Main");
                if (LeanNormal && !fog && !grain) Normal(color, size, gate, glow: false, s.Linearize);
                else Main(values, StageFog | StageGlow | StageVision, color, depth, size);
                _rd.CaptureTimestamp("Display End");
            }

            _storage.End();
        }
    }

    // The uniform lists and constant bytes of the passes, kept from frame to frame (no wrappers made per frame).
    private UniformSlots? _mainSlots;
    private UniformSlots? _blurSlots;
    private readonly byte[]?[] _mainBytes = new byte[]?[2];
    private byte[]? _blurBytes;

    private const int StageFog = 1;
    private const int StageVision = 2;
    private const int StageGlow = 4;

    /// <summary>SVM_POST_LEAN=0 runs the normal view through the full post shader, for measuring.</summary>
    private static bool LeanNormal { get; } = System.Environment.GetEnvironmentVariable("SVM_POST_LEAN") != "0";

    private UniformSlots? _normalSlots;
    private readonly byte[] _normalBytes = new byte[48];

    /// <summary>
    /// The last pass of a normal frame (svm_display_normal.glsl): glow gate, glow and sRGB decode, with the results of
    /// stages 4 and 2 of <see cref="Main"/>.
    /// </summary>
    private void Normal(Rid color, Vector2I size, bool gate, bool glow, bool linearize)
    {
        RenderingDevice rd = _rd!;
        UniformSlots slots = _normalSlots ??= new UniformSlots(RenderingDevice.UniformType.Image, RenderingDevice.UniformType.SamplerWithTexture);
        slots.Set(0, color);
        slots.Set(1, _linearClamp, _bright);
        Rid set = UniformSetCacheRD.GetCache(_normalShader, 0, slots.Array);
        Span<float> push =
        [
            gate ? 1f : 0f, RenderK.GlowGateGain, RenderK.GlowGateOffset, glow ? 1f : 0f,
            RenderK.GlowGateLuma.X, RenderK.GlowGateLuma.Y, RenderK.GlowGateLuma.Z, linearize ? 1f : 0f,
            size.X, size.Y, 0f, 0f,
        ];
        MemoryMarshal.AsBytes(push).CopyTo(_normalBytes);
        long list = rd.ComputeListBegin();
        rd.ComputeListBindComputePipeline(list, _normalPipeline);
        rd.ComputeListBindUniformSet(list, set, 0);
        rd.ComputeListSetPushConstant(list, _normalBytes, (uint)_normalBytes.Length);
        rd.ComputeListDispatch(list, (uint)((size.X + 7) / 8), (uint)((size.Y + 7) / 8), 1);
        rd.ComputeListEnd();
    }

    private void Main(Span<float> values, int stage, Rid color, Rid depth, Vector2I size)
    {
        RenderingDevice rd = _rd!;
        values[17] = stage;
        Span<byte> raw = MemoryMarshal.AsBytes(values);
        // The vision stage always ends a frame's passes: an earlier stage has its own block.
        int blockIndex = (stage & StageVision) == 0 ? 0 : 1;
        Rid block = _params[blockIndex];
        byte[]? bytes = _mainBytes[blockIndex];
        if (bytes is null || !raw.SequenceEqual(bytes))
        {
            bytes ??= new byte[raw.Length];
            raw.CopyTo(bytes);
            _mainBytes[blockIndex] = rd.BufferUpdate(block, 0, (uint)bytes.Length, bytes) == Godot.Error.Ok ? bytes : null;
        }
        UniformSlots slots = _mainSlots ??= new UniformSlots(RenderingDevice.UniformType.Image,
            RenderingDevice.UniformType.SamplerWithTexture, RenderingDevice.UniformType.SamplerWithTexture,
            RenderingDevice.UniformType.UniformBuffer, RenderingDevice.UniformType.SamplerWithTexture,
            RenderingDevice.UniformType.SamplerWithTexture, RenderingDevice.UniformType.SamplerWithTexture,
            RenderingDevice.UniformType.SamplerWithTexture, RenderingDevice.UniformType.SamplerWithTexture,
            RenderingDevice.UniformType.StorageBuffer);
        slots.Set(0, color);
        slots.Set(1, _nearest, depth);
        slots.Set(2, _linearRepeat, _noise);
        slots.Set(3, block);
        slots.Set(4, _linearClamp, _lut);
        slots.Set(5, _linearRepeat, _sonar);
        slots.Set(6, _linearClamp, _levels[1]);
        slots.Set(7, _linearClamp, _levels[3]);
        slots.Set(8, _linearClamp, _bright);
        slots.Set(9, _portalFog);
        Rid set = UniformSetCacheRD.GetCache(_shader, 0, slots.Array);
        long list = rd.ComputeListBegin();
        rd.ComputeListBindComputePipeline(list, _pipeline);
        rd.ComputeListBindUniformSet(list, set, 0);
        rd.ComputeListDispatch(list, (uint)((size.X + 7) / 8), (uint)((size.Y + 7) / 8), 1);
        rd.ComputeListEnd();
    }

    /// <summary>
    /// One blur pass. <paramref name="fused"/> joins two glow passes when each axis shrinks by exactly half. The frame
    /// is read as an image, pyramid levels through the bilinear sampler. The unused source binding gets a texture the
    /// pass does not write.
    /// </summary>
    private void Blur(Rid source, Vector2I sourceSize, Rid target, Vector2 axis, bool fromFrame, bool fused = false)
    {
        int index = Array.IndexOf(_levels, target);
        Vector2I size = _levelSizes[index];
        Rid spare = _levels[index == _levels.Length - 1 ? 0 : _levels.Length - 1];
        UniformSlots slots = _blurSlots ??= new UniformSlots(RenderingDevice.UniformType.SamplerWithTexture,
            RenderingDevice.UniformType.Image, RenderingDevice.UniformType.Image);
        Rid set;
        bool sampledFrame = false;
        if (fromFrame)
        {
            if (_pyramidScale > 1 && !s_manualVisionFilter)
            {
                if (source != _sampledBlurFrame)
                {
                    _sampledBlurFrame = source;
                    using RDTextureFormat format = _rd!.TextureGetFormat(source);
                    _blurFrameCanSample = (format.UsageBits & RenderingDevice.TextureUsageBits.SamplingBit) != 0;
                    GD.Print($"SVM_VISION_FRAME_FILTER sampler={_blurFrameCanSample}");
                }
                sampledFrame = _blurFrameCanSample;
            }
            slots.Set(0, _linearClamp, sampledFrame ? source : _lut);
            slots.Set(1, target);
            slots.Set(2, source);
            set = UniformSetCacheRD.GetCache(_blurShader, 0, slots.Array);
        }
        else
        {
            ref Rid cached = ref (fused ? ref _glowPairSets[index / 2] : ref _levelSets[index]);
            if (!cached.IsValid || !_rd!.UniformSetIsValid(cached))
            {
                slots.Set(0, _linearClamp, source);
                slots.Set(1, target);
                slots.Set(2, spare);
                cached = _rd!.UniformSetCreate(slots.Array, _blurShader, 0);
            }

            set = cached;
        }
        Span<float> push =
        [
            axis.X, axis.Y, sourceSize.X, sourceSize.Y,
            size.X, size.Y, RenderK.BlurNearWeight, RenderK.BlurFarWeight,
            fromFrame && !sampledFrame ? 1f : 0f, fused ? 1f : 0f, 0f, 0f,
        ];
        Span<byte> raw = MemoryMarshal.AsBytes(push);
        if (_blurBytes?.Length != raw.Length)
        {
            _blurBytes = new byte[raw.Length];
        }

        raw.CopyTo(_blurBytes);
        byte[] bytes = _blurBytes;
        long list = _rd!.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, _blurPipeline);
        _rd.ComputeListBindUniformSet(list, set, 0);
        _rd.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        _rd.ComputeListDispatch(list, (uint)((size.X + 7) / 8), (uint)((size.Y + 7) / 8), 1);
        _rd.ComputeListEnd();
    }

    private UniformSlots? _glowSlots;
    private byte[]? _glowBytes;

    /// <summary>
    /// The glow driver (0x10967740) and the EMF halo driver (0x109678b0): the bright pass at 512 x 512, four blur runs
    /// down to 256, 128, 64 and 32 texels, then their weighted sum back into the bright target.
    /// </summary>
    [Provenance(ProvenanceKind.Decoded, "glow driver 0x10967740 mode 0: bright pass 0x10967200 (ps 0x10c4e898), 0x10967d70 x 4, composite 0x109684f0 (ps 0x10c4ed00)")]
    [Provenance(ProvenanceKind.Estimated, "the bright pass samples the frame bilinear; the original asks for texture filter 5 (gaussian cubic), which drivers do not offer")]
    private void Glow(Rid color, Vector2I size, float cut, bool emf = false)
    {
        if ((LeanNormal || BloomPrefilter.Enabled) && !emf) Bright(color, cut);
        else GlowPass(color, size, emf ? 2f : 0f, cut);
        _rd!.CaptureTimestamp("Display Glow Blur");
        Rid source = _bright;
        Vector2I sourceSize = _brightSize;
        // Levels 1 (256), 3 (128), 5 (64) and 7 (32).
        for (int i = 1; i < _levels.Length; i += 2)
        {
            // The fused tile reads two source columns per output column. High-resolution vision has 1:1 and 4:1 pairs,
            // where it would leave a scaled copy of the scene in the halo. Use the two general passes there.
            if (sourceSize.X == _levelSizes[i].X * 2)
                Blur(source, sourceSize, _levels[i], Vector2.Zero, fromFrame: false, fused: true);
            else
            {
                Blur(source, sourceSize, _levels[i - 1], new Vector2(0f, 1f), fromFrame: false);
                Blur(_levels[i - 1], _levelSizes[i - 1], _levels[i], new Vector2(1f, 0f), fromFrame: false);
            }
            source = _levels[i];
            sourceSize = _levelSizes[i];
        }

        _rd!.CaptureTimestamp("Display Glow Composite");
        GlowPass(color, size, emf ? 3f : 1f, cut);
    }

    private UniformSlots? _brightSlots;
    private readonly byte[] _brightBytes = new byte[32];

    /// <summary>The normal view's bright pass (GlowPass mode 0), sampled bilinearly (svm_glow_bright.glsl).</summary>
    private void Bright(Rid color, float cut)
    {
        RenderingDevice rd = _rd!;
        color = _bloomPrefilter.Filter(rd, color, _brightSize);
        UniformSlots slots = _brightSlots ??= new UniformSlots(RenderingDevice.UniformType.SamplerWithTexture, RenderingDevice.UniformType.Image);
        slots.Set(0, _linearClamp, color);
        slots.Set(1, _bright);
        Rid set = UniformSetCacheRD.GetCache(_brightShader, 0, slots.Array);
        Vector2I target = _brightSize;
        Span<float> push =
        [
            cut, RenderK.GlowBrightGain, target.X, target.Y,
            RenderK.GlowBrightLuma.X, RenderK.GlowBrightLuma.Y, RenderK.GlowBrightLuma.Z, 0f,
        ];
        MemoryMarshal.AsBytes(push).CopyTo(_brightBytes);
        long list = rd.ComputeListBegin();
        rd.ComputeListBindComputePipeline(list, _brightPipeline);
        rd.ComputeListBindUniformSet(list, set, 0);
        rd.ComputeListSetPushConstant(list, _brightBytes, (uint)_brightBytes.Length);
        rd.ComputeListDispatch(list, (uint)((target.X + 7) / 8), (uint)((target.Y + 7) / 8), 1);
        rd.ComputeListEnd();
    }

    /// <summary>One pass into the bright target: normal bright or composite (0, 1), EMF mask or halo (2, 3).</summary>
    private void GlowPass(Rid color, Vector2I frameSize, float mode, float cut)
    {
        UniformSlots slots = _glowSlots ??= new UniformSlots(RenderingDevice.UniformType.SamplerWithTexture,
            RenderingDevice.UniformType.SamplerWithTexture, RenderingDevice.UniformType.SamplerWithTexture,
            RenderingDevice.UniformType.SamplerWithTexture, RenderingDevice.UniformType.Image, RenderingDevice.UniformType.Image);
        slots.Set(0, _linearClamp, _levels[1]);
        slots.Set(1, _linearClamp, _levels[3]);
        slots.Set(2, _linearClamp, _levels[5]);
        slots.Set(3, _linearClamp, _levels[7]);
        slots.Set(4, color);
        slots.Set(5, _bright);
        Rid set = UniformSetCacheRD.GetCache(_glowShader, 0, slots.Array);
        Vector2I target = _brightSize;
        Vector4 w = RenderK.GlowLevelWeights;
        Span<float> push =
        [
            mode, cut, RenderK.GlowBrightGain, 0f,
            frameSize.X, frameSize.Y, target.X, target.Y,
            w.X, w.Y, w.Z, w.W,
            RenderK.GlowBrightLuma.X, RenderK.GlowBrightLuma.Y, RenderK.GlowBrightLuma.Z, 0f,
        ];
        Span<byte> raw = MemoryMarshal.AsBytes(push);
        if (_glowBytes?.Length != raw.Length)
        {
            _glowBytes = new byte[raw.Length];
        }

        raw.CopyTo(_glowBytes);
        long list = _rd!.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, _glowPipeline);
        _rd.ComputeListBindUniformSet(list, set, 0);
        _rd.ComputeListSetPushConstant(list, _glowBytes, (uint)_glowBytes.Length);
        _rd.ComputeListDispatch(list, (uint)((target.X + 7) / 8), (uint)((target.Y + 7) / 8), 1);
        _rd.ComputeListEnd();
    }
}
