using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.Objectives;
using OpenScct.Provenance;

namespace OpenScct.Game.SBase;

// The Disk Hunt disk: kept by spies, dropped when the carrier dies, sent home by mercs or its timer
// (spec/objectives/disk-hunt.md).
public partial class SDisk
{
    [Uc("SBase.SDisk.PreBeginPlay", Sha1 = "057abcab77d799acded157e2806b0d9b76a36765")]
    [PortOf("uc:SBase.SDisk:PreBeginPlay", Spec = "spec/objectives/disk-hunt.md#rules")]
    protected override void PreBeginPlay() => SetTimer(0f, false);

    /// <summary>Remembers home, runs the pickable setup (the "Pick Up" entry), then turns collision off.</summary>
    [Uc("SBase.SDisk.PostBeginPlay", Sha1 = "2513ed584b4ed84a4b9c698e9e992acba99f4f2f")]
    [PortOf("uc:SBase.SDisk:PostBeginPlay", Spec = "spec/objectives/disk-hunt.md#rules")]
    protected override void PostBeginPlay()
    {
        InitialLocation = Location;
        InitialRotation = Rotation;
        base.PostBeginPlay();
        SetCollision(false, false, false);
    }

    /// <summary>A spy takes the disk (rule 8), which lets the mission test whether the spies hold enough.</summary>
    [Uc("SBase.SDisk.NotifyPickup", Sha1 = "95de6328d625414fad471724a77bdc2df5e071e8")]
    [PortOf("uc:SBase.SDisk:NotifyPickup", Spec = "spec/objectives/disk-hunt.md#rules")]
    protected internal override bool NotifyPickup(Controller Instigator)
    {
        base.NotifyPickup(Instigator);
        bActive = false;
        ControllerWhoTakesIt = Instigator as PlayerController;
        eventTakeObjective();
        SetTimer(0f, false);
        return true;
    }

    /// <summary>A merc walking over a dropped disk puts it back home (placement only: no reset, no message).</summary>
    [Uc("SBase.SDisk.Touch", Sha1 = "b0e5e7afbf239b74cdb5d5be07e9f6eec9b2cb7f")]
    [PortOf("uc:SBase.SDisk:Touch", Spec = "spec/objectives/disk-hunt.md#rules")]
    protected override void Touch(Actor Other)
    {
        if (!bActive || Other is not SPAWNDEFENSE)
        {
            return;
        }

        if (Location.X == InitialLocation.X && Location.Y == InitialLocation.Y)
        {
            return;
        }

        PlaceHome();
        if (PickupInteraction is { } pickup)
        {
            pickup.bCanPickup = true;
        }
    }

    /// <summary>
    /// Puts the disk at rest at home, whether it was falling, on a lift or carried. Clear the owner, or the server
    /// refuses the disk to every spy.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "The stop, the cleared owner and the entry following a merc's touch are ours: the original places a disk that has come to rest")]
    private void PlaceHome()
    {
        if (GetStateName() == nameof(s_Flying))
        {
            GotoState(Name.None);
        }

        if (Owner is Controller { Pawn: SBasePawn carrier } holder && carrier.Disks.Remove(this))
        {
            if (ReferenceEquals(carrier.HandItem, this))
            {
                carrier.HandItem = null;
            }

            if (holder.PlayerReplicationInfo is { } pri)
            {
                pri.iNbObjectivesTaken = carrier.Disks.Count;
            }
        }

        SetOwner(null);
        if (Base is Pawn)
        {
            ObjectiveNatives.DetachFromBone(this);
        }

        Velocity = FVector.Zero;
        SetPhysics(EPhysics.PHYS_None);
        // It may have lain on a lift, a crate or anything else that moves. A disk with such a base would ride it.
        SetBase(null);
        SetCollision(false, false, false);
        bCollideWorld = false;
        SetLocation(InitialLocation);
        ObjectiveNatives.SetRotation(this, InitialRotation);
        DesiredRotation = InitialRotation;
        bCollideWorld = true;
        SetCollision(true, false, false);
        if (PickupInteraction is { } entry)
        {
            entry.SetBase(null);
            entry.SetLocation(Location);
            ObjectiveNatives.SetRotation(entry, Rotation);
            entry.SetBase(this);
        }
    }

    /// <summary>Straight home and back in play, for a disk that fell out of the world.</summary>
    [Provenance(ProvenanceKind.Estimated, "Ours: the original drops the disks of a carrier who fell out of the world at his start spot")]
    public void SendHome()
    {
        eventReset();
        (Objective as SMission)?.UpdateObjectivesLeft();
    }

    /// <summary>The bottom of the world destroys whatever falls there. The round needs every disk.</summary>
    [Provenance(ProvenanceKind.Estimated, "Ours: see SendHome")]
    public override void FellBelowWorld()
    {
        if (Role == ENetRole.ROLE_Authority)
        {
            SendHome();
        }
    }

    private FVector _flightCheckedAt;
    private float _flightCheckIn;

    /// <summary>
    /// Server, in flight. A disk below the kill height goes home. One wedged in mid-air is put on the floor below it,
    /// because only a disk at rest can be taken.
    /// </summary>
    [Provenance(ProvenanceKind.Estimated, "Ours: the original's disks fly by a collision that never wedges them this way")]
    private void WatchFlight(float DeltaSeconds)
    {
        if (Level.fDeathPawnHeight != 0f && Location.Z < Level.fDeathPawnHeight)
        {
            SendHome();
            return;
        }

        _flightCheckIn -= DeltaSeconds;
        if (_flightCheckIn > 0f)
        {
            return;
        }

        bool wedged = (Location - _flightCheckedAt).Size() < Modes.K.WedgedDiskTravel;
        _flightCheckIn = Modes.K.WedgedDiskSeconds;
        _flightCheckedAt = Location;
        if (!wedged)
        {
            return;
        }

        FVector below = Location - new FVector(0f, 0f, Modes.K.WedgedDiskDrop);
        if (MovementNatives.Trace(this, out FVector floor, out FVector normal, below, Location, false) is null ||
            normal.Z < Modes.K.SunkDiskFloorNormalZ)
        {
            SendHome();
            return;
        }

        Velocity = FVector.Zero;
        SetPhysics(EPhysics.PHYS_None);
        bCollideWorld = false;
        SetLocation(floor + new FVector(0f, 0f, CollisionHeight));
        bCollideWorld = true;
        eventStoppedMoving();
    }

    /// <summary>Lifts a home inside the floor onto it. Runs after the map loads, on every machine.</summary>
    [Provenance(ProvenanceKind.Estimated, "Ours: SancD, SancE, ScheU and StroD place five disks inside the floor")]
    public void LiftOntoFloor()
    {
        FVector above = Location + new FVector(0f, 0f, Modes.K.SunkDiskReach);
        if (MovementNatives.Trace(this, out FVector floor, out FVector normal, Location, above, false) is null ||
            normal.Z < Modes.K.SunkDiskFloorNormalZ || floor.Z - Location.Z < Modes.K.SunkDiskDepth)
        {
            return;
        }

        // A disk on a floor of its own lies under a shelf or a step, not inside the floor.
        FVector below = Location - new FVector(0f, 0f, Modes.K.SunkDiskOwnFloor);
        if (MovementNatives.Trace(this, out _, out FVector own, below, Location, false) is not null &&
            own.Z >= Modes.K.SunkDiskFloorNormalZ)
        {
            return;
        }

        InitialLocation = new FVector(Location.X, Location.Y, floor.Z + Modes.K.SunkDiskClearance);
        Location = InitialLocation;
        if (PickupInteraction is { } entry)
        {
            entry.Location = InitialLocation;
        }
    }

    /// <summary>Disks never block each other, or those a dying carrier drops together would stick in mid-air.</summary>
    [Provenance(ProvenanceKind.Estimated, "Ours: how the original's disks leave the shared point is not decoded")]
    public override bool PassesThrough(Actor Other) => Other is SDisk;

    /// <summary>The carrier lets the disk go (rule 12): it flies, is back in play and counts again.</summary>
    [Uc("SBase.SDisk.Throw", Sha1 = "5dac2c08f946d7ea3cdf141e294ade9f1975a847")]
    [PortOf("uc:SBase.SDisk:Throw", Spec = "spec/objectives/disk-hunt.md#rules")]
    protected internal override void Throw(Controller? Thrower, FVector ThrowVelocity)
    {
        base.Throw(Thrower, ThrowVelocity);
        _flightCheckedAt = Location;
        _flightCheckIn = Modes.K.WedgedDiskSeconds;
        bActive = true;
        bHidden = false;
        // StoppedMoving starts this again. One that never comes to rest (out of the world, wedged) still goes home.
        SetTimer(ResetTime, false);
        if (Objective is SMission mission)
        {
            mission.TotalObjectivesLeft++;
        }
    }

    /// <summary>At rest after a drop: the pickable-object rest, then the timer that sends it home.</summary>
    [Uc("SBase.SDisk.StoppedMoving", Sha1 = "b6c9293c9164cd5625607011ce9b4f61ba1c7511")]
    [PortOf("uc:SBase.SDisk:StoppedMoving", Spec = "spec/objectives/disk-hunt.md#rules")]
    protected internal override void StoppedMoving()
    {
        base.StoppedMoving();
        SetTimer(ResetTime, false);
    }

    [Uc("SBase.SDisk.Timer", Sha1 = "19e33bddd3d57172161c8d5f551a14974c3c5ead")]
    [PortOf("uc:SBase.SDisk:Timer", Spec = "spec/objectives/disk-hunt.md#rules")]
    protected override void Timer() => eventReset();

    /// <summary>Puts the disk in play at home (rule 5), out of the menus of players standing on it.</summary>
    [Uc("SBase.SDisk.Reset", Sha1 = "f6dbda9094c21eda1e096d9b5d363492859ffc61")]
    [PortOf("uc:SBase.SDisk:Reset", Spec = "spec/objectives/disk-hunt.md#rules")]
    public override void Reset()
    {
        base.Reset();
        if (PickupInteraction is { } pickup)
        {
            bPickable = true;
            pickup.bCanPickup = true;
            var touching = new List<Actor>(pickup.Touching);
            foreach (Actor a in touching)
            {
                if (a is Pawn { Controller: SPlayerController { IManager: { } manager } })
                {
                    manager.RemoveInteractionObj(pickup);
                }
            }
        }

        PlaceHome();
        bHidden = false;
    }

    /// <summary>Out of play (rule 6): hidden, not takeable from the menu, then the objective trigger version.</summary>
    [UcNative("ASDisk::execDesactivate", Exe = 0x10ABFE50, Editor = 0x111CE980)]
    [PortOf("nat:SBase.SDisk.Desactivate", Spec = "spec/objectives/disk-hunt.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "Shared thunk 0x10AE9C60, vtable slot 0x138 of ASDisk: bHidden, bPickable and bCanPickup, then ASObjectiveTrigger::Desactivate")]
    public override void Desactivate()
    {
        bHidden = true;
        if (PickupInteraction is { } pickup)
        {
            bPickable = false;
            pickup.bCanPickup = false;
        }

        base.Desactivate();
    }

    /// <summary>Client visibility (rule 16): overrides the replicated flag when the disk is out of play.</summary>
    [UcNative("ASDisk::Tick", Exe = 0x10ABFDC0, Editor = 0x111CE7F0)]
    [PortOf("eng:ASDisk::Tick", Spec = "spec/objectives/disk-hunt.md#rules")]
    [Provenance(ProvenanceKind.Decoded, "ASDisk::Tick: Role below authority, no Base and not bActive hides, else shows")]
    protected override void NativeTick(float DeltaSeconds)
    {
        base.NativeTick(DeltaSeconds);
        if (bDeleteMe || Role == ENetRole.ROLE_Authority)
        {
            if (!bDeleteMe && Physics == EPhysics.PHYS_Falling && GetStateName() == nameof(s_Flying))
            {
                WatchFlight(DeltaSeconds);
            }

            return;
        }

        if (Base is null)
        {
            if (!bActive && HasInactiveVisibility)
            {
                UpdateInactiveVisibility();
                return;
            }
            if (!bHidden && !bActive)
            {
                bHidden = true;
                return;
            }

            if (!bActive)
            {
                return;
            }
        }

        if (bHidden)
        {
            bHidden = false;
        }
    }
}
