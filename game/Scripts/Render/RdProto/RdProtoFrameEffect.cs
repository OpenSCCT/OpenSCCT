using Godot;

namespace OpenScctGame.Render.RdProto;

/// <summary>
/// SVM_RD_PROTO=frame: hands the frame's buffers and scene data to <see cref="RdProtoGpu.RenderInFrame"/> before
/// Godot's opaque pass.
/// </summary>
internal sealed partial class RdProtoFrameEffect : CompositorEffect
{
    private readonly RdProtoGpu _gpu;

    public RdProtoFrameEffect(RdProtoGpu gpu)
    {
        _gpu = gpu;
        EffectCallbackType = EffectCallbackTypeEnum.PreOpaque;
    }

    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        // The managed wrappers are released here, on the render thread (see ShadowDepthCapture).
        using RenderData? frameData = renderData;
        using RenderSceneBuffers? sceneBuffers = renderData?.GetRenderSceneBuffers();
        using RenderSceneData? sceneData = renderData?.GetRenderSceneData();
        if (sceneBuffers is RenderSceneBuffersRD buffers && sceneData is not null)
        {
            _gpu.RenderInFrame(buffers, sceneData);
        }
    }
}
