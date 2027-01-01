using OpenScct.Core;
using OpenScct.Provenance;
using K = OpenScct.Game.Equipment.K;

namespace OpenScct.Game.SBase;

/// <summary>
/// SBase.SFlareEmitter: the burning flare left where an SProjFlare caught (spec/equipment/flare.md rules 6 and 7). It
/// lights its zone for 20 s and dies down in the last 5.
/// </summary>
public partial class SFlareEmitter
{
    /// <summary>The burn loop, and the time the flare caught (on each machine, as it spawns there).</summary>
    [Uc("SBase.SFlareEmitter.PostBeginPlay", Sha1 = "d4ceadc6be19c3049e0df8cf5d84489e2ce33950")]
    [PortOf("uc:SBase.SFlareEmitter:PostBeginPlay", Spec = "spec/equipment/flare.md#rules")]
    protected override void PostBeginPlay()
    {
        AmbientSound = SoundEffect;
        fDateEmission = Level.TimeSeconds;
    }

    /// <summary>The native tick (game 0x10a863f0): the light flickers, and after 15 s it dies down.</summary>
    [UcNative("ASFlareEmitter::Tick", Exe = 0x10a863f0)]
    [Provenance(ProvenanceKind.Decoded, "0x10a863f0: AEmitter::Tick; TimeSeconds > fDateEmission (+0x368); age < 15 -> LightBrightness (+0xf8) = (int(age * 1234.567) & 15) + 100; else max(0, 100 - (age - 15) * 20 + (int(age * 1234.567) & 7))")]
    protected override void NativeTick(float DeltaSeconds)
    {
        base.NativeTick(DeltaSeconds);
        if (bDeleteMe || !(Level.TimeSeconds > fDateEmission))
        {
            return;
        }

        LightBrightness = BrightnessAt(Level.TimeSeconds - fDateEmission);
    }

    /// <summary>The light's brightness <paramref name="age"/> seconds after the flare caught.</summary>
    public static float BrightnessAt(float age)
    {
        int flicker = SvmMath.Trunc(age * K.FlareFlickerRate);
        if (age < K.FlareFullBurn)
        {
            return (flicker & K.FlareFullFlicker) + K.FlareBrightness;
        }

        float b = K.FlareBrightness - ((age - K.FlareFullBurn) * K.FlareFadeRate) + (flicker & K.FlareFadeFlicker);
        return b > 0f ? b : 0f;
    }
}
