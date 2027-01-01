using OpenScct.Core;

namespace OpenScct.Game.AI;

public sealed partial class MercAi
{
    /// <summary>Short bursts at a door or boards until they give way.</summary>
    protected override void FireAtBoard(FVector aim, bool started, ref AiPlan plan) => Shoot(World.Now, aim, 1f, ref plan);
}
