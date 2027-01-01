using OpenScct.Game.Animation;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The server pawn's side of a forced reinit (spec/net/proxy-pawns.md rule 7).
public partial class SBasePawn
{
    public uint NetworkResetId { get; private set; } = 1;

    public OpenScct.Core.FVector NetworkCorrectionOffset { get; set; }
    public float NetworkCorrectionSeconds { get; set; }
    public bool NetworkPoseReady { get; set; } = true;
    /// <summary>Client: puts the body away of an enemy behind walls, whose place the server does not tell.</summary>
    public bool NetworkUnseen { get; set; }
    public NetworkPawnAttachments? NetworkAttachments { get; set; }

    public void ResetNetworkHistory() { NetworkResetId++; NetworkAttachments = null; }

    /// <summary>A forced reinit (type 0) also resets the action batch time, which starts a new epoch.</summary>
    [Uc("SBase.SBasePawn.DistantClientReinit", Sha1 = "ab555afc3a159aa28867b4618082d34ae1436f63")]
    [PortOf("uc:SBase.SBasePawn:DistantClientReinit", Spec = "spec/net/proxy-pawns.md#rules")]
    public void DistantClientReinit(byte RT)
    {
        ResetNetworkHistory();
        if (RT == 0)
        {
            fRepTimeOfLastActionChange = ProxyAnimation.ReinitBatchTime;
        }
    }
}
