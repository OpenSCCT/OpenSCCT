using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.Combat;
using OpenScct.Game.Devices;
using OpenScct.Game.Equipment;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

/// <summary>
/// SBase.SLaserTrigger: a laser tripwire (spec/devices/laser-trigger.md). The server fires the Event with the spy who
/// crosses it. Every drawing machine cuts its own beam at the spy. SpawnPerCent can leave it out of the round.
/// </summary>
public partial class SLaserTrigger
{
    public static new readonly StateTable ClassStates =
        new(SBasicGamePlayObject.ClassStates, s_Active.Instance, s_Inactive.Instance, s_LockedByChaff.Instance, s_Absent.Instance);

    public override StateTable GetStateTable() => ClassStates;

    internal static readonly Name NAME_s_Active = new("s_Active");
    internal static readonly Name NAME_s_Inactive = new("s_Inactive");
    internal static readonly Name NAME_s_Absent = new("s_Absent");

    /// <summary>
    /// The U scale of the beam's texture, so it keeps its size when the beam is cut. The original keeps it on a
    /// TexScaler (LaserScaler). The views read it here.
    /// </summary>
    public float LaserScalerUScale = 1f;

    /// <summary>The beam goes with the tripwire, and so do its sparks; then the gameplay object's clean-up.</summary>
    [Uc("SBase.SLaserTrigger.Destroyed", Sha1 = "fea9911d1874a66d86fc9f81a691f6ab72738356")]
    [PortOf("uc:SBase.SLaserTrigger:Destroyed", Spec = "spec/devices/laser-trigger.md#rules")]
    protected override void Destroyed()
    {
        Laser?.Destroy();
        if (MalfunctionEmitter is not null)
        {
            KillEmitter(MalfunctionEmitter);
        }

        base.Destroyed();
    }

    [Uc("SBase.SLaserTrigger.PostBeginPlay", Sha1 = "030d7feca4773230ec2e35f15db73464e1de913d")]
    [PortOf("uc:SBase.SLaserTrigger:PostBeginPlay", Spec = "spec/devices/laser-trigger.md#rules")]
    protected override void PostBeginPlay() => base.PostBeginPlay();

    /// <summary>The server rolls SpawnPerCent for this round. Drawing machines spawn the beam.</summary>
    [Uc("SBase.SLaserTrigger.PostNetBeginPlay", Sha1 = "ef3e4e96d57bccc198a11a3f932af37a685f9a9c")]
    [PortOf("uc:SBase.SLaserTrigger:PostNetBeginPlay", Spec = "spec/devices/laser-trigger.md#rules")]
    protected override void PostNetBeginPlay()
    {
        base.PostNetBeginPlay();
        if (Role == ENetRole.ROLE_Authority)
        {
            if (FRand() * 100f > SpawnPerCent)
            {
                bLaserHidden = true;
                Objectives.ObjectiveNatives.MirrorState(this, NAME_s_Absent);
                return;
            }

            bLaserHidden = false;
        }

        Rotation.GetAxes(out FVector x, out _, out _);
        LaserEndLocation = Location + (x * LaserLength);
        if (Level.NetMode != ENetMode.NM_DedicatedServer)
        {
            Laser = DeviceClasses.Spawn(this, SensorK.LaserBeamClass, this, Name.None, Location, (LaserEndLocation - Location).Rotation()) as SLaserBeam;
            if (Laser is { } beam)
            {
                beam.SetStaticMesh(LaserStaticmesh);
                beam.SetCollision(false);
                beam.SetDrawType(EDrawType.DT_StaticMesh);
                beam.bHidden = bLaserHidden;
                beam.HeatIntensity = 1f;
                if (beam.GetRainVolume(beam.Location) is not null)
                {
                    beam.HeatIntensity *= SensorK.RainHeatFactor;
                }

                beam.bUnlit = true;
                beam.bHideInNormalVision = bHideLaserInNormalVision;
                beam.bDynamicLight = false;

                // LaserScaler is a new TexScaler over LaserSkin in the beam's first skin (U scale LaserScalerUScale).
                AdjustScale(LaserEndLocation);
                beam.Skins.Insert(0, LaserSkin);
            }
        }

        GotoState(NAME_s_Active);
    }

    /// <summary>
    /// AdjustScale (native 1326, 0x10ab6970 / 0x10ab6820): draws the beam from the emitter to
    /// <paramref name="LaserEnd"/>. Its mesh is 1 uu long.
    /// </summary>
    [UcNative("ASLaserTrigger::execAdjustScale", Exe = 0x10ab6970)]
    [PortOf("nat:SBase.SLaserTrigger.AdjustScale", Spec = "spec/devices/laser-trigger.md#rules")]
    public void AdjustScale(FVector LaserEnd)
    {
        if (Laser is not { } beam)
        {
            return;
        }

        float dist = FVector.Dist(Location, LaserEnd);
        beam.DrawScale3D = new FVector(dist - 1f, DrawScale, DrawScale);
        LaserScalerUScale = LaserLength / dist;
        beam.SetLocation(Location);
    }

    /// <summary>
    /// CheckPresence (native 1327, 0x10ab69c0). Spies near the beam shorten the check period to distance / 650 + 0.01
    /// s, 0.016 s when on it. A spy blocks it with their body pills in the current pose, so a curled roll can pass. One
    /// crossing at 250 to 460 uu/s blocks it at the nearest beam point. The nearest block cuts the beam and fires the
    /// Event on the server. DetectedClass is not read.
    /// </summary>
    [UcNative("ASLaserTrigger::execCheckPresence", Exe = 0x10ab69c0)]
    [PortOf("nat:SBase.SLaserTrigger.CheckPresence", Spec = "spec/devices/laser-trigger.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "0x10ab6ba2: the pawn primitive's LineCheck (vtable +0x5c) takes flags 0x40093, which carry the pill bit 0x40000: the skeletal mesh's pill check (hit-zones.md rule 2), not the cylinder")]
    public void CheckPresence()
    {
        IPillPose pose = XLevel.GetService<IPillPose>() ?? EstimatedPillPose.Instance;
        FVector best = LaserEndLocation;
        SBasePawn? blocker = null;
        fCheckFrequency = SensorK.LaserIdlePeriod;
        foreach (SBasePawn p in GadgetWorld.Pawns(XLevel))
        {
            if (p is Svm.SpyClone || p.bDeleteMe || p.SPawnType != PawnType.SPAWNOFFENSE)
            {
                continue;
            }

            FVector nearest = ClosestPointOnSegment(Location, LaserEndLocation, p.Location);
            float dx = nearest.X - p.Location.X;
            float dy = nearest.Y - p.Location.Y;
            float flat = MathF.Sqrt((dx * dx) + (dy * dy)) - p.CollisionRadius;
            if (MathF.Abs(nearest.Z - p.Location.Z) > p.CollisionHeight)
            {
                continue;
            }

            if (flat > SensorK.LaserTouchDistance)
            {
                float d = flat * SensorK.LaserPeriodPerUnit;
                float period = d <= SensorK.LaserPeriodMin ? SensorK.LaserPeriodMin
                    : d <= SensorK.LaserPeriodMax ? d + SensorK.LaserPeriodMin
                    : SensorK.LaserPeriodMax;
                if (period <= fCheckFrequency)
                {
                    fCheckFrequency = period;
                }

                continue;
            }

            fCheckFrequency = SensorK.LaserBlockedPeriod;
            FVector along = Location - LaserEndLocation;
            along.Normalize();
            float across = p.Velocity.Size() - MathF.Abs(along | p.Velocity);
            FVector hit;
            if (across > SensorK.LaserSlowCross && across <= SensorK.LaserFastCross)
            {
                hit = nearest;
            }
            else
            {
                _pills.Clear();
                pose.GetPills(p, _pills);
                if (_pills.Count == 0 || !PillLineCheck.Check(_pills, Location, LaserEndLocation, out _, out hit, out _, out _))
                {
                    continue;
                }
            }

            if (FVector.DistSquared(best, Location) > FVector.DistSquared(hit, Location))
            {
                best = hit;
                blocker = p;
            }
        }

        if (best != PrevLaserEndLocation)
        {
            PrevLaserEndLocation = best;
            AdjustScale(best);
        }

        if (blocker is not null && Role == ENetRole.ROLE_Authority)
        {
            TriggerEvent(Event, this, blocker);
        }
    }

    /// <summary>The pills of the pawn CheckPresence is testing (reused between checks).</summary>
    private readonly List<PillShape> _pills = [];

    /// <summary>Locks a visible, unbroken tripwire for StickyNeutralizationTime, not the chaff's length.</summary>
    [Uc("SBase.SLaserTrigger.SetLockedByChaff", Sha1 = "64a44721295809c2793de114d0f2e7e05e4e7a08")]
    [PortOf("uc:SBase.SLaserTrigger:SetLockedByChaff", Spec = "spec/devices/laser-trigger.md#rules")]
    public override void SetLockedByChaff(float Length)
    {
        if (!bHidden && !bIsBroken)
        {
            base.SetLockedByChaff(StickyNeutralizationTime);
        }
    }

    /// <summary>The Tick of s_Active, s_Inactive and s_LockedByChaff, on every machine.</summary>
    internal void SyncLaserAndSparks()
    {
        if (Laser is { } beam && bLaserHidden != beam.bHidden)
        {
            beam.bHidden = bLaserHidden;
        }

        if (bIsBroken && MalfunctionEmitter is null)
        {
            MalfunctionEmitter = DeviceClasses.Spawn(this, SensorK.MalfunctionEmitterClass, this, Name.None, Location, Rotation) as SMalfunctionEmitter;
        }
        else if (!bIsBroken && MalfunctionEmitter is not null)
        {
            KillEmitter(MalfunctionEmitter);
            MalfunctionEmitter = null;
        }
    }

    internal void HideLaser(bool hidden)
    {
        bLaserHidden = hidden;
        if (Laser is { } beam)
        {
            beam.bHidden = hidden;
        }
    }

    /// <summary>The point of the segment a to b nearest <paramref name="p"/>.</summary>
    [Provenance(ProvenanceKind.Decoded, "0x10952b10: projection clamped to the segment's ends")]
    internal static FVector ClosestPointOnSegment(FVector a, FVector b, FVector p)
    {
        FVector ab = b - a;
        float t = (p - a) | ab;
        if (t <= 0f)
        {
            return a;
        }

        float len2 = ab.SizeSquared();
        if (t >= len2)
        {
            return b;
        }

        return a + (ab * (t / len2));
    }

    /// <summary>Emitter.Kill (native 1155): the sparks stop spawning and the live ones die out in the views.</summary>
    internal static void KillEmitter(Emitter emitter) => emitter.Kill();

    protected override void CleanupDestroyedReferences()
    {
        base.CleanupDestroyedReferences();
        Laser = Live(Laser);
        MalfunctionEmitter = Live(MalfunctionEmitter);
    }
}
