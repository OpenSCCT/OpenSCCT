namespace OpenScct.Game.SBase;

public partial class SMineProxEmitter
{
    // The smoke particles can live for 8 seconds after the initial burst.
    private const float EffectLifetime = 9f;

    protected override void PostBeginPlay()
    {
        base.PostBeginPlay();

        // The renderer runs the particles, so AutoDestroy cannot retire the actor here. Sent once per client, then each
        // copy expires.
        bNetTemporary = true;
        LifeSpan = EffectLifetime;
    }
}
