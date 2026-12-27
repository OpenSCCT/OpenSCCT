using OpenScct.Core;

namespace OpenScct.Game.AI;

public sealed partial class MercAi
{
    /// <summary>A door or boards that bullets open: short bursts until they give way.</summary>
    protected override void FireAtBoard(FVector aim, bool started, ref AiPlan plan) => Shoot(World.Now, aim, 1f, ref plan);
}
