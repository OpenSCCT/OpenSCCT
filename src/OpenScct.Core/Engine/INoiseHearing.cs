namespace OpenScct.Core.Engine;

/// <summary>
/// Hears MakeNoise noises (AActor::CheckNoiseHearing, spec/native/make-noise.md rules 4 to 6). Only OpenSCCT's bots
/// install one, as a level service. In the original no SBase controller implements HearNoise.
/// </summary>
public interface INoiseHearing
{
    /// <summary>
    /// A noise by <paramref name="NoiseMaker"/> for its <paramref name="Instigator"/>. Already dampened (rules 2 and
    /// 3).
    /// </summary>
    void CheckNoiseHearing(Actor NoiseMaker, Pawn Instigator, float Loudness);
}
