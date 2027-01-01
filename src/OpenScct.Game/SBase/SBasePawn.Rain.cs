using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Devices;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The pawn in the rain: volume, cooling heat, wet flag, skin and the head splash (spec/equipment/rain.md).
public partial class SBasePawn
{
    private static readonly ClassRef FlicFlocClass = new("SBase.SFlicFlocEmitter");

    /// <summary>
    /// Finds the rain volume around the pawn and wets or dries the skin. Only the server changes HeatIntensity, which
    /// replicates (rule 2).
    /// </summary>
    [UcNative("ASBasePawn::Tick", Editor = 0x11205fb0)]
    [PortOf("eng:ASBasePawn::Tick", Spec = "spec/equipment/rain.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "ASBasePawn::Tick editor 0x11205fb0: CurrentRainVolume cleared when it is an ERainVolume, then UERainPrimitive::CheckPointCollision(Location) over the level's rain list; bWet is bit 0x8 of the bSpyBulletOn group")]
    [Provenance(ProvenanceKind.Decoded, "Leaving: the event (RestoreSkins, name 0x2832, the one PhosphoSkinTime's end also raises) is raised before bWet is cleared")]
    internal void TickRain(float DeltaSeconds)
    {
        if (CurrentRainVolume is ERainVolume)
        {
            CurrentRainVolume = null;
        }

        if (XLevel?.GetService<RainVolumeList>()?.At(Location) is { } volume)
        {
            CurrentRainVolume = volume;
        }

        if (Role == ENetRole.ROLE_Authority)
        {
            HeatIntensity = RainHeat(HeatIntensity, CurrentRainVolume, DeltaSeconds, HeatTransitionTime, InRainHeatIntensity);
        }

        if (CurrentRainVolume is null)
        {
            if (bWet && HeatIntensity == 1f)
            {
                RestoreSkins();
                bWet = false;
            }
        }
        else if (!bWet)
        {
            BeginWetSkin();
            bWet = true;
        }
    }

    /// <summary>The server's heat step (rule 2), kept between InRainHeatIntensity and 1.</summary>
    [Provenance(ProvenanceKind.Decoded, "ASBasePawn::Tick editor 0x11205fb0 (Role == ROLE_Authority); the volume's float at 0x304 is m_RainFalloff")]
    public static float RainHeat(float Heat, Actor? RainVolume, float DeltaSeconds, float HeatTransitionTime, float InRainHeatIntensity)
    {
        float period = HeatTransitionTime / (1f - InRainHeatIntensity);
        float next = RainVolume switch
        {
            null => Heat + (DeltaSeconds / period),
            ERainVolume rain => Heat - (rain.m_RainFalloff * DeltaSeconds / (period * 100f)),
            _ => Heat - ((DeltaSeconds + DeltaSeconds) / period),
        };

        return next < InRainHeatIntensity ? InRainHeatIntensity : next >= 1f ? 1f : next;
    }

    /// <summary>
    /// Empty: the pawn view draws the wet skins from bWet (rule 3). The original sets Skins: HEAT_SN02_SI_wet or
    /// HEAT_sn02_wet with heat_sn02_2_wet_head on the spy, DEF01_heat_bodu_sv on the merc.
    /// </summary>
    [Uc("SBase.SBasePawn.BeginWetSkin", Sha1 = "d7f4817e6f9e81e4bd323ae73873e8a38b92d2c3")]
    [PortOf("uc:SBase.SBasePawn:BeginWetSkin", Spec = "spec/equipment/rain.md#rules")]
    [Provenance(ProvenanceKind.Estimated, "The Skins array is not modelled: the view reads bWet, which the tick sets right after this event")]
    public void BeginWetSkin()
    {
    }

    /// <summary>Spawns the rain splash emitter (SFlicFlocEmitter) on every machine.</summary>
    [Uc("SBase.SBasePawn.PostBeginPlay", Sha1 = "08637dbcdf555ce83c7b957ee2dfd6ca4a66196a")]
    [PortOf("uc:SBase.SBasePawn:PostBeginPlay", Spec = "spec/equipment/rain.md#rules")]
    protected override void PostBeginPlay()
    {
        base.PostBeginPlay();
        FlicFloc = DeviceClasses.Spawn(this, FlicFlocClass, this, Name.None, Location, Rotation) as Emitter;
        FlicFloc?.SetBase(this);
    }
}
