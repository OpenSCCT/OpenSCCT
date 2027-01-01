using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

/// <summary>
/// SBase.SFootPrint: a footprint left by dirty feet (spec/native/audio.md, footsteps). The original builds a Combiner
/// and a TexScaler for it at run time. This keeps what they draw: the texture, the tint and the flip for the right
/// foot.
/// </summary>
public partial class SFootPrint
{
    [Provenance(ProvenanceKind.Decoded, "SFootPrint.PostBeginPlay: FootStepColor.Color = (120, 120, 120, 170)")]
    public static readonly FColor DefaultTint = new() { R = 120, G = 120, B = 120, A = 170 };

    /// <summary>The colour and opacity the footprint is drawn in (FootStepColor.Color).</summary>
    public FColor StepTint
    {
        get => ProjectionTint ?? DefaultTint;
        set => ProjectionTint = value;
    }

    /// <summary>Starts with the sand texture and the default tint. The pawn sets the rest.</summary>
    [Uc("SBase.SFootPrint.PostBeginPlay", Sha1 = "20401438f2da0f387f6ac5f525d57244ab9b2e02")]
    [PortOf("uc:SBase.SFootPrint:PostBeginPlay", Spec = "spec/native/audio.md#footsteps-sbasepawn")]
    protected override void PostBeginPlay()
    {
        base.PostBeginPlay();
        ProjectionTint = DefaultTint;
        if (!FootStepSand.IsNone)
        {
            ProjTexture = FootStepSand;
        }

        ProjectionFlipV = false;
    }

    /// <summary>The right foot: the combiner turned upside down (FootStepRevert, VScale -1).</summary>
    public void UseRightFoot() => ProjectionFlipV = true;

    /// <summary>The texture the combiner takes its alpha from (FootStepCombiner.Material1).</summary>
    public void SetStepTexture(AssetRef Texture)
    {
        if (!Texture.IsNone)
        {
            ProjTexture = Texture;
        }
    }
}
