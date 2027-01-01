using OpenScct.Provenance;
using K = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.SBase;

/// <summary>SBase.SFlareBurnProjector: a flare's burn mark, for 30 s (spec/equipment/flare.md rule 5).</summary>
public partial class SFlareBurnProjector
{
    [Uc("SBase.SFlareBurnProjector.PostBeginPlay", Sha1 = "870ac64566914fef659b4de33b3daa22e0b838bf")]
    [PortOf("uc:SBase.SFlareBurnProjector:PostBeginPlay", Spec = "spec/equipment/flare.md#rules")]
    protected override void PostBeginPlay()
    {
        AttachProjector();
        AbandonProjector(K.FlareBurnLifetime);
        Destroy();
    }
}
