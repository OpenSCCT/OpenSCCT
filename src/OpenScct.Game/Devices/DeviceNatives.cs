using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;
using OpenScct.Physics;
using OpenScct.Physics.Collision;
using OpenScct.Physics.Movement;
using OpenScct.Provenance;

namespace OpenScct.Game.Devices;

/// <summary>
/// Overrides which mesh states a collider belongs to (the SVMap 1.1 <c>CSRC.variants</c> mask: bit 0 the initial
/// StaticMesh, bit 1 TriggeredMesh, bit 2 + i DamagedMeshes[i]).
/// </summary>
public interface IColliderVariants
{
    /// <summary>The variants mask of a collider. False when the map has none for it.</summary>
    bool TryGetVariants(int ColliderIndex, out ushort Variants);
}

/// <summary>
/// The engine natives the devices need (<see cref="IActorNatives"/>), over the physics driver and its collision world.
/// Without a driver they only change the actor's fields.
/// <code>
/// DeviceNatives.Install(level, physicsWorld.Driver, animations);   // after PhysicsWorld.Bind
/// </code>
/// </summary>
public sealed class DeviceNatives : IActorNatives
{
    private readonly List<List<Actor>> _listPool = new();
    private readonly List<int> _colliders = new(8);
    private int _listDepth;

    public DeviceNatives(PhysicsDriver? driver = null, IColliderVariants? variants = null)
    {
        Driver = driver;
        Variants = variants;
    }

    /// <summary>The physics driver, or null when the level has no collision world.</summary>
    public PhysicsDriver? Driver { get; }

    /// <summary>Optional mesh-state overrides. Null uses the collision world's CSRC masks.</summary>
    public IColliderVariants? Variants { get; set; }

    /// <summary>
    /// Installs these natives and the class index on <paramref name="level"/>, plus the optional services given.
    /// </summary>
    public static DeviceNatives Install(Level level, PhysicsDriver? driver = null, IMeshAnimations? animations = null,
        IDeviceHooks? hooks = null, IColliderVariants? variants = null)
    {
        var natives = new DeviceNatives(driver, variants);
        level.SetService<IActorNatives>(natives);
        level.SetService(DeviceClasses.Index);
        if (animations is not null)
        {
            level.SetService(animations);
        }

        if (hooks is not null)
        {
            level.SetService(hooks);
        }

        return natives;
    }

    public void SetCollision(Actor Actor, bool NewColActors, bool NewBlockActors, bool NewBlockPlayers)
    {
        if (Driver is not null)
        {
            Driver.SetCollision(Actor, NewColActors, NewBlockActors, NewBlockPlayers);
            return;
        }

        Actor.bCollideActors = NewColActors;
        Actor.bBlockActors = NewBlockActors;
        Actor.bBlockPlayers = NewBlockPlayers;
    }

    /// <summary>
    /// Switches the colliders of the new mesh state on and the others off. Without variant data every collider follows
    /// "has a mesh".
    /// </summary>
    [UcNative("AActor::execSetStaticMesh", Exe = 0x10a24ea0)]
    [PortOf("nat:Engine.Actor.SetStaticMesh", Spec = "spec/devices/gameplay-object.md#trigger-and-untrigger")]
    [Provenance(ProvenanceKind.Estimated, "Collision follows the swapped mesh (RE+ measured); variant selection from SVMap 1.1 CSRC")]
    public void SetStaticMesh(Actor Actor, AssetRef NewStaticMesh)
    {
        if (Driver is null)
        {
            return;
        }

        CollisionWorld cw = Driver.Collision;
        _colliders.Clear();
        if (cw.GetActorColliders(Actor, _colliders) == 0)
        {
            return;
        }

        int bit = NewStaticMesh.IsNone ? -1 : VariantBit(Actor, NewStaticMesh);
        foreach (int ci in _colliders)
        {
            ushort mask = Variants is not null && Variants.TryGetVariants(ci, out ushort supplied)
                ? supplied : cw.GetColliderVariants(ci);
            bool on;
            if (bit < 0)
            {
                on = false;
            }
            else if (mask != 0)
            {
                on = (mask & (1 << bit)) != 0;
            }
            else
            {
                on = true;
            }

            cw.SetColliderEnabled(ci, on);
        }

        cw.NotifyCollisionChanged();
    }

    /// <summary>The CSRC variant bit of a mesh for a gameplay object. 0 (the initial mesh) for other actors.</summary>
    private static int VariantBit(Actor actor, AssetRef mesh)
    {
        if (actor is not SGamePlayObject gpo || mesh == gpo.InitialStaticMesh)
        {
            return 0;
        }

        if (mesh == gpo.TriggeredMesh)
        {
            return 1;
        }

        for (int i = 0; i < gpo.DamagedMeshes.Count && i < 14; i++)
        {
            if (gpo.DamagedMeshes[i].StaticMesh == mesh)
            {
                return 2 + i;
            }
        }

        return 0;
    }

    public void SetPhysics(Actor Actor, EPhysics NewPhysics)
    {
        if (Driver is not null)
        {
            Driver.setPhysics(Actor, NewPhysics);
        }
        else
        {
            Actor.Physics = NewPhysics;
        }
    }

    public bool SetLocation(Actor Actor, FVector NewLocation)
    {
        if (Driver is not null)
        {
            return Driver.SetLocation(Actor, NewLocation);
        }

        Actor.Location = NewLocation;
        return true;
    }

    public bool FastTrace(FVector End, FVector Start) => Driver?.Collision.FastTrace(End, Start) ?? true;

    /// <summary>
    /// Moves an encroacher and its riders. Actors in the way are pushed. If one still overlaps, EncroachingOn can
    /// refuse the step. An encroacher without colliders moves freely.
    /// </summary>
    [UcNative("ULevel::CheckEncroachment")]
    [PortOf("nat:ULevel::CheckEncroachment", Spec = "spec/devices/mover.md#encroachment")]
    [Provenance(ProvenanceKind.Decoded, "Uses the shared MoveActor / CheckEncroachment path: bTryToMoveEncroachedActor, rotational shove and failed-shove rollback; spec/native/collision-movement.md")]
    public bool MoveEncroacher(Actor Actor, FVector Delta, FRotator NewRotation)
    {
        if (Driver is not null && Driver.Collision.HasColliders(Actor))
        {
            return Driver.MoveActor(Actor, Delta, NewRotation, out _);
        }

        if (Delta.IsZero() && NewRotation == Actor.Rotation)
        {
            return true;
        }

        FVector oldLocation = Actor.Location;
        FRotator oldRotation = Actor.Rotation;
        Actor.Location = oldLocation + Delta;
        Actor.Rotation = NewRotation;
        // The touch pass of CheckEncroachment: a mover touches the triggers it runs into (ClassProximityType Mover).
        if (Driver is not null && Actor.bCollideActors)
        {
            Driver.EncroachTouches(Actor);
            if (Actor.bDeleteMe)
            {
                return false;
            }
        }

        MoveRiders(Actor, oldLocation, oldRotation);
        return true;
    }

    /// <summary>Moves and turns the actors based on <paramref name="baseActor"/> with it.</summary>
    private void MoveRiders(Actor baseActor, FVector oldLocation, FRotator oldRotation)
    {
        if (baseActor.Attached.Count == 0)
        {
            return;
        }

        List<Actor> riders = RentList();
        try
        {
            riders.AddRange(baseActor.Attached);
            MoveRiderList(baseActor, riders, oldLocation, oldRotation);
        }
        finally
        {
            ReturnList(riders);
        }
    }

    private void MoveRiderList(Actor baseActor, List<Actor> riders, FVector oldLocation, FRotator oldRotation)
    {
        FVector delta = baseActor.Location - oldLocation;
        bool rotated = baseActor.Rotation != oldRotation;
        FCoords oldAxes = rotated ? FCoords.FromRotator(oldRotation) : default;
        FCoords newAxes = rotated ? FCoords.FromRotator(baseActor.Rotation) : default;
        for (int i = 0; i < riders.Count; i++)
        {
            Actor rider = riders[i];
            if (rider.bDeleteMe || !ReferenceEquals(rider.Base, baseActor))
            {
                continue;
            }

            FVector move = delta;
            FRotator rotation = rider.Rotation;
            if (rotated)
            {
                FVector rel = rider.Location - oldLocation;
                var local = new FVector(rel | oldAxes.XAxis, rel | oldAxes.YAxis, rel | oldAxes.ZAxis);
                FVector moved = newAxes.XAxis * local.X + newAxes.YAxis * local.Y + newAxes.ZAxis * local.Z;
                move = baseActor.Location + moved - rider.Location;
                rotation.Yaw += baseActor.Rotation.Yaw - oldRotation.Yaw;
            }

            if (Driver is not null)
            {
                Driver.MoveActor(rider, move, rotation, out _, Ignore: baseActor);
            }
            else
            {
                rider.Location += move;
                rider.Rotation = rotation;
            }
        }
    }

    // Scratch lists by nesting depth: a push or an encroach handler can move another encroacher.
    private List<Actor> RentList()
    {
        if (_listDepth == _listPool.Count)
        {
            _listPool.Add(new List<Actor>(32));
        }

        return _listPool[_listDepth++];
    }

    private void ReturnList(List<Actor> list)
    {
        list.Clear();
        _listDepth--;
    }
}
