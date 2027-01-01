using System;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;

namespace OpenScctGame.Render;

/// <summary>
/// Copies a shadow camera's depth to its tile of a shared atlas, as linear distance (svm_spot_depth.glsl).
/// </summary>
internal sealed partial class ShadowDepthCapture : CompositorEffect
{
    public const string ShaderPath = "res://Shaders/svm_spot_depth.glsl";

    private readonly Vector2I _size;
    private readonly float _near;
    private readonly float _far;
    private readonly Vector2I _origin;
    private readonly bool _parallel;
    private readonly Func<Rid> _atlas;
    private readonly Func<Rid>? _staticAtlas;
    private RenderingDevice? _rd;
    private Rid _shader;
    private Rid _pipeline;
    private Rid _sampler;

    /// <param name="size">The camera's viewport size. Frames of another size are skipped.</param>
    /// <param name="near">The camera's near plane (m).</param>
    /// <param name="far">The camera's far plane (m).</param>
    /// <param name="origin">The tile's first texel in the atlas.</param>
    /// <param name="parallel">True for an orthographic camera.</param>
    /// <param name="atlas">The atlas texture, read each frame. Invalid until it is made.</param>
    /// <param name="staticAtlas">Cached static depth to take the nearest of, read each frame. Invalid for none.</param>
    public ShadowDepthCapture(Vector2I size, float near, float far, Vector2I origin, bool parallel, Func<Rid> atlas, Func<Rid>? staticAtlas = null)
    {
        _size = size;
        _near = near;
        _far = far;
        _origin = origin;
        _parallel = parallel;
        _atlas = atlas ?? throw new ArgumentNullException(nameof(atlas));
        _staticAtlas = staticAtlas;
        EffectCallbackType = EffectCallbackTypeEnum.PostOpaque;
        AccessResolvedDepth = true;
        RenderingServer.CallOnRenderThread(Callable.From(Init));
    }

    /// <summary>The pipeline is made and the atlas exists: the tile is written each frame the camera renders.</summary>
    public bool Ready => _pipeline.IsValid && _atlas().IsValid;

    private volatile bool _released;

    // Tile writes so far x 2, plus 1 when the last one took the cached static depth (written on the render thread).
    private long _stamp;

    /// <summary>
    /// Changes with each write. Bit 0: that write used the cached static depth. A tile keeps its last depth.
    /// </summary>
    public long Stamp => Interlocked.Read(ref _stamp);

    private void Init()
    {
        if (_released)
        {
            return;
        }

        _rd = RenderingServer.GetRenderingDevice();
        if (_rd is null)
        {
            return;
        }

        // Captures share one shader and pipeline, because they are made in pairs while lights come into view.
        if (!ComputeShaderSource.AcquireShared(_rd, ShaderPath, "svm_spot_depth", out _shader, out _pipeline, out string? error))
        {
            GD.PushError("svm_spot_depth: " + error);
            return;
        }

        _sampler = _rd.SamplerCreate(new RDSamplerState
        {
            MinFilter = RenderingDevice.SamplerFilter.Nearest,
            MagFilter = RenderingDevice.SamplerFilter.Nearest,
        });
    }

    /// <summary>Frees the render device objects on the render thread. The effect draws nothing after.</summary>
    public void Release()
    {
        _released = true;
        if (_rd is not { } rd)
        {
            return;
        }

        Rid shader = _shader;
        Rid sampler = _sampler;
        _rd = null;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            ComputeShaderSource.ReleaseShared(rd, shader);
            if (sampler.IsValid)
            {
                rd.FreeRid(sampler);
            }
        }));
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete)
        {
            Release();
        }

        base._Notification(what);
    }

    private Post.UniformSlots? _slots;
    private readonly byte[] _push = new byte[32];

    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        // Release these wrappers here. On the finalizer thread the last reference to a freed viewport's buffers would
        // free GPU resources there and crash the process at exit.
        using RenderData? frameData = renderData;
        using RenderSceneBuffers? sceneBuffers = renderData?.GetRenderSceneBuffers();
        Rid atlas = _atlas();
        Rid staticAtlas = _staticAtlas?.Invoke() ?? default;
        if (_rd is null || !_pipeline.IsValid || !atlas.IsValid || sceneBuffers is not RenderSceneBuffersRD buffers)
        {
            return;
        }

        Vector2I size = buffers.GetInternalSize();
        if (size != _size)
        {
            return;
        }

        // The uniform list and the constant bytes are kept from frame to frame (no wrappers made per frame).
        Post.UniformSlots slots = _slots ??= new Post.UniformSlots(RenderingDevice.UniformType.SamplerWithTexture,
            RenderingDevice.UniformType.Image, RenderingDevice.UniformType.SamplerWithTexture);
        slots.Set(0, _sampler, buffers.GetDepthLayer(0, false));
        slots.Set(1, atlas);
        slots.Set(2, _sampler, staticAtlas.IsValid ? staticAtlas : buffers.GetDepthLayer(0, false));
        Rid set = UniformSetCacheRD.GetCache(_shader, 0, slots.Array);
        Span<float> push = [_near, _far, size.X, size.Y, _origin.X, _origin.Y, _parallel ? 1f : 0f, staticAtlas.IsValid ? 1f : 0f];
        MemoryMarshal.AsBytes(push).CopyTo(_push);
        byte[] bytes = _push;
        long list = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, _pipeline);
        _rd.ComputeListBindUniformSet(list, set, 0);
        _rd.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        _rd.ComputeListDispatch(list, (uint)((size.X + 7) / 8), (uint)((size.Y + 7) / 8), 1);
        _rd.ComputeListEnd();
        Interlocked.Exchange(ref _stamp, (((_stamp >> 1) + 1) << 1) | (staticAtlas.IsValid ? 1L : 0L));
    }
}
