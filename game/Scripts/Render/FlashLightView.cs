using System;
using Godot;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;
using OpenScctGame.Render.Data;
using OpenScctGame.Views;

namespace OpenScctGame.Render;

/// <summary>
/// Draws one merc torch (SGadTorche, spec/equipment/merc-flashlight.md rule 7) as a spot shadow light: the local merc's
/// own, else the nearest. It sits on the drawn Laser bone. The local one follows the first-person eye view, because the
/// hidden body pose would shift its hotspot at close range. Also draws the nearest searchlight and the map's own spots
/// (<see cref="MapSpotLights"/>).
/// </summary>
[PortOf("nat:SBase.SGadTorche.NativeTickTorche", Spec = "spec/equipment/merc-flashlight.md#rules")]
public sealed partial class FlashLightView : Node
{
    private static readonly Name LaserBone = new("Laser");

    private SpotShadowLight? _light;
    private PoseCameraBones? _bones;

    public RenderMap? Map { get; set; }

    public PawnViews? Pawns { get; set; }

    /// <summary>The merc whose torch is drawn, or null.</summary>
    public SBasePawn? LitBy { get; private set; }

    /// <summary>The light is on (its shadow pass runs and the template adds it).</summary>
    public bool On => _light?.On == true;

    /// <summary>Where the light was last placed (UE).</summary>
    public (FVector Location, FRotator Rotation) Placement => _light?.Placement ?? default;

    /// <summary>Frames the light was on (a smoke counts them).</summary>
    public int LitFrames { get; private set; }

    /// <summary>True when the last placement came from the drawn Laser bone.</summary>
    public bool FromBone { get; private set; }

    /// <summary>The map's own LE_ESpotShadow lights, once a map is set.</summary>
    public MapSpotLights? MapLights => _mapLights;

    private MapSpotLights? _mapLights;

    public void Draw(Level? level, SBasePawn? local, FVector cameraLocation,
        (FVector Location, FRotator Rotation)? firstPersonView = null)
    {
        if (Map is not null)
        {
            _mapLights ??= new MapSpotLights(Map, this);
            _mapLights.Update(cameraLocation);
        }

        DrawProjector(level, cameraLocation);
        SGadTorche? best = null;
        float bestD = float.MaxValue;
        if (level is not null)
        {
            foreach (SGadTorche torch in level.AllActors<SGadTorche>())
            {
                if (torch.bDeleteMe || torch.LightType == ELightType.LT_None || torch.Instigator is not SBasePawn { bDeleteMe: false, Health: > 0 } owner)
                {
                    continue;
                }

                float d = ReferenceEquals(owner, local) ? -1f : FVector.Dist(owner.Location, cameraLocation);
                if (d < bestD && d <= SpotShadowShape.Torch.Range * 2f)
                {
                    bestD = d;
                    best = torch;
                }
            }
        }

        if (best?.Instigator is not SBasePawn pawn || Map is null)
        {
            LitBy = null;
            if (_light is { On: true })
            {
                _light.On = false;
            }

            return;
        }

        _light ??= new SpotShadowLight(this, Map.Pack, SpotShadowShape.Torch, cacheStatic: true);
        FVector location = best.Location;
        FRotator rotation = best.Rotation;
        FromBone = false;
        bool inCamera = pawn.bUsingCamNetwork && pawn.UsedObject is SCamNetwork;
        if (!inCamera && ReferenceEquals(pawn, local) && firstPersonView is { } ownView)
        {
            location = ownView.Location;
            rotation = ownView.Rotation;
        }
        else if (!inCamera && Pawns is not null)
        {
            _bones ??= new PoseCameraBones(Pawns);
            if (_bones.TryGetBone(pawn, LaserBone, out FVector boneAt, out FRotator boneRot))
            {
                location = boneAt;
                FromBone = true;
                if (SGadTorche.AimRotation(pawn) is null)
                {
                    rotation = boneRot;
                }
            }
        }

        LitBy = pawn;
        _light.Place(location, rotation);
        if (!_light.On)
        {
            _light.On = true;
        }

        LitFrames++;
    }

    /// <summary>The searchlight spot lighting the scene (an SProjoFixe's SProjoLight), or null.</summary>
    public SProjoLight? LitByProjector { get; private set; }

    /// <summary>Draws the nearest lit searchlight spot (spec/devices/projector.md) in a spot slot.</summary>
    [Provenance(ProvenanceKind.Estimated, "SProjoLight has no EchelonLightMaterial: drawn with the torch cookie and attenuation; only the nearest is drawn")]
    private void DrawProjector(Level? level, FVector cameraLocation)
    {
        SProjoLight? best = null;
        float bestD = float.MaxValue;
        if (level is not null)
        {
            foreach (SProjoLight spot in level.AllActors<SProjoLight>())
            {
                if (spot.bDeleteMe || spot.LightType == ELightType.LT_None)
                {
                    continue;
                }

                float d = FVector.Dist(spot.Location, cameraLocation);
                if (d < bestD && d <= MathF.Max(spot.EchelonRange, 1f) * 2f)
                {
                    bestD = d;
                    best = spot;
                }
            }
        }

        LitByProjector = best;
        if (best is null || Map is null)
        {
            if (_projo is { On: true })
            {
                _projo.On = false;
            }

            return;
        }

        var shape = new SpotShadowShape(MathF.Max(best.EchelonRange, 1f), best.SpotWidth, best.SpotHeight, best.NearPlaneRatio,
            best.LightBrightness, best.LightHue, best.LightSaturation, best.EchelonNormalInfluence, RenderK.TorchAttenuation,
            RenderPack.TorchCookie, best.bDynamicLight);
        if (_projo is not null && _projo.Shape != shape)
        {
            _projo.On = false;
            _projo.Dispose();
            _projo = null;
        }

        _projo ??= new SpotShadowLight(this, Map.Pack, shape, cacheStatic: true);
        _projo.Zone = Map.ZoneIndexAt(best.Location);
        _projo.Place(best.Location, best.Rotation);
        if (!_projo.On)
        {
            _projo.On = true;
        }
    }

    private SpotShadowLight? _projo;

    public override void _ExitTree()
    {
        _light?.Dispose();
        _light = null;
        _projo?.Dispose();
        _projo = null;
        _mapLights?.Dispose();
        _mapLights = null;
    }
}
