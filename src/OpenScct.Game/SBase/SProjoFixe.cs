using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Devices;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

/// <summary>
/// SBase.SProjoFixe: a fixed searchlight a merc steers (spec/devices/projector.md). While in use, or always with
/// bPersistentLight, it carries an SProjoLight spot and a lit lens skin. bInUse replicates from the interaction.
/// </summary>
public partial class SProjoFixe
{
    private static readonly ClassRef ProjoLightClass = new("SBase.SProjoLight");

    /// <summary>Spawns or removes the spot with use. A viewer not steering adopts the replicated angles.</summary>
    [Uc("SBase.SProjoFixe.Tick", Sha1 = "ff0a393b779f26a34978bed7eafb1e45433b0cfc")]
    [PortOf("uc:SBase.SProjoFixe:Tick", Spec = "spec/devices/projector.md#rules")]
    protected override void Tick(float DeltaTime)
    {
        if (Role == ENetRole.ROLE_Authority)
        {
            bInUse = InteractionObj?.bInUse ?? false;
        }

        if (bPersistentLight)
        {
            bInUse = true;
        }

        if (bInUse && SLight is null)
        {
            SpawnSpot();
            bInUse = true;
        }

        if (!bInUse && SLight is not null)
        {
            bInUse = false;
            SLight.Destroy();
            SLight = null;
            if (!LightOnSkin.IsNone)
            {
                SetSkinSlot(LightOnSkinIndex, LightOffSkin);
            }
        }

        if (!bInUse)
        {
            return;
        }

        if ((iPitch != iReplicatedPitch || iYaw != iReplicatedYaw) &&
            Level.GetLocalPlayerController() is SPlayerController local && !ReferenceEquals(local.SBPawn?.UsedObject, this))
        {
            iPitch = iReplicatedPitch;
            iYaw = iReplicatedYaw;
        }

        Rotation = new FRotator(iPitch, iYaw, Rotation.Roll);
        Rotation.GetAxes(out FVector X, out FVector Y, out FVector Z);
        if (SLight is not null)
        {
            SLight.SetLocation(Location + (X * CameraOffset.X) + (Y * CameraOffset.Y) + (Z * CameraOffset.Z));
            SLight.Rotation = Rotation;
        }
    }

    private void SpawnSpot()
    {
        SLight = DeviceClasses.Spawn(this, ProjoLightClass, this, Name.None, Location, Rotation) as SProjoLight;
        if (SLight is not null)
        {
            IgnoredEchelonLights.Add(SLight);
            SLight.LightBrightness = LightBrightness;
            SLight.LightHue = LightHue;
            SLight.LightSaturation = LightSaturation;
            SLight.SpotHeight = SpotHeight;
            SLight.SpotWidth = SpotWidth;
            SLight.LightRadius = LightRadius;
            SLight.LightPeriod = LightPeriod;
            SLight.LightCone = LightCone;
            SLight.EchelonRange = EchelonRange;
        }

        if (!LightOnSkin.IsNone)
        {
            if (LightOnSkinIndex < Skins.Count && Skins[LightOnSkinIndex] != LightOnSkin)
            {
                LightOffSkin = Skins[LightOnSkinIndex];
            }

            SetSkinSlot(LightOnSkinIndex, LightOnSkin);
        }
    }

    /// <summary>UnrealScript dynamic-array assignment past the end grows the array.</summary>
    private void SetSkinSlot(int index, AssetRef skin)
    {
        if (index < 0)
        {
            return;
        }

        while (Skins.Count <= index)
        {
            Skins.Add(AssetRef.None);
        }

        Skins[index] = skin;
    }

    protected override void CleanupDestroyedReferences()
    {
        base.CleanupDestroyedReferences();
        SLight = Live(SLight);
    }
}
