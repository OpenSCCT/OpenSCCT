using OpenScct.Game.Animation;
using OpenScct.Game.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

public partial class SBasePawn
{
    /// <summary>
    /// Another player's pawn starts with the walk set of its stance (spec/net/proxy-pawns.md rule 6).
    /// </summary>
    [Uc("SBase.SBasePawn.PostNetBeginPlay", Sha1 = "ef52ab3a7b6325d73d59405a0cd691bd2516647b")]
    [PortOf("uc:SBase.SBasePawn:PostNetBeginPlay", Spec = "spec/net/proxy-pawns.md#rules")]
    protected override void PostNetBeginPlay()
    {
        if (Controller is null && MovementService.Of(this) is not null)
        {
            ProxyAnimation.InitializeBasicActions(this);
        }

        base.PostNetBeginPlay();
    }
}
