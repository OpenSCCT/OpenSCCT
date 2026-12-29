using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Core.Uc;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

/// <summary>What the state of the map's own machinery costs a route: running fans and gas, and doors that are shut now.</summary>
public sealed partial class AiWorld
{
    /// <summary>A step through a running hazard costs this per node (uu): any other way is better, but it is still a way.</summary>
    private const float HazardCost = 3000f;

    /// <summary>What a shut door costs a walker that it opens for, and one that has to find its switch (uu of a run: about 1 and 5 s).</summary>
    private const float SelfOpeningDoorCost = 400f, SwitchedDoorCost = 1900f;

    /// <summary>A walk through a door frame passes about this many of its nodes.</summary>
    private const float NodesPerDoor = 1.5f;

    /// <summary>A hazard or a door, with the nodes in it and what each costs while it is on or shut.</summary>
    private sealed class WayCostSource(Actor actor, int shutKey, int[] nodes, float cost)
    {
        public readonly int[] Nodes = nodes;
        public readonly float Cost = cost;
        public bool Counted;

        public bool On => !actor.bDeleteMe && actor switch
        {
            SDamageVolume volume => volume.bActive,
            Mover door => door.CurrentKey == shutKey && !door.bInterpolating,
            _ => false,
        };
    }

    private readonly WayCostSource[]?[] _waySources = new WayCostSource[]?[2];
    private readonly Dictionary<int, float>[] _wayCosts = [new(), new()];

    /// <summary>What a node costs the side beyond its walk, as the hazards and doors were at the last <see cref="RefreshWayCosts"/>.</summary>
    public float WayCost(bool spy, int node) => _wayCosts[spy ? 0 : 1].GetValueOrDefault(node);

    /// <summary>Reads the hazards and doors again: true when any way costs something now.</summary>
    public bool RefreshWayCosts(bool spy)
    {
        int side = spy ? 0 : 1;
        Dictionary<int, float> costs = _wayCosts[side];
        foreach (WayCostSource source in _waySources[side] ??= FindWaySources(spy))
        {
            bool on = source.On;
            if (on == source.Counted) continue;
            source.Counted = on;
            foreach (int n in source.Nodes)
            {
                float cost = costs.GetValueOrDefault(n) + (on ? source.Cost : -source.Cost);
                if (cost > 0.5f) costs[n] = cost;
                else costs.Remove(n);
            }
        }

        return costs.Count > 0;
    }

    private DoorEvents? _doorEvents;
    private readonly SensorDoors?[] _sensorDoors = new SensorDoors?[2];
    private readonly HashSet<int>[] _withDoors = [new(), new()];
    private readonly int[] _withDoorsRevision = [-1, -1];
    private readonly float[] _doorsReadAt = [-1f, -1f];

    /// <summary>What switches, sensors and relays do to the level's doors.</summary>
    public DoorEvents DoorEvents => _doorEvents ??= new DoorEvents(Level);

    /// <summary>The doors with a touch sensor as the side can use them, or null without the map's collision.</summary>
    public SensorDoors? SensorDoors(bool spy) => Collision is not CollisionWorld world ? null :
        _sensorDoors[spy ? 0 : 1] ??= new SensorDoors(NavFor(spy), Level, DoorEvents, world, spy, IsCabin);

    /// <summary><paramref name="shut"/> and the ways into sensor doors that do not open to the side from there.</summary>
    private IReadOnlySet<int> WithSensorDoors(int side, HashSet<int> shut)
    {
        if (SensorDoors(side == 0) is not { Doors.Count: > 0 } doors) return shut;
        if (_doorsReadAt[side] != Now)
        {
            _doorsReadAt[side] = Now;
            if (doors.Refresh(Now)) BadRevision++;
        }

        if (doors.ShutEdges.Count == 0) return shut;
        HashSet<int> both = _withDoors[side];
        if (_withDoorsRevision[side] == BadRevision && both.Count > 0) return both;
        _withDoorsRevision[side] = BadRevision;
        both.Clear();
        foreach (int edge in shut) both.Add(edge);
        foreach (int edge in doors.ShutEdges) both.Add(edge);
        return both;
    }

    private WayCostSource[] FindWaySources(bool spy)
    {
        if (Collision is not CollisionWorld world) return [];
        var volumes = new List<SDamageVolume>();
        var doors = new List<Mover>();
        foreach (Actor actor in Level.AllActors<Actor>())
        {
            if (actor.bDeleteMe) continue;
            if (actor is SDamageVolume { HitPoints: > 0 } volume && AiDevices.Hurts(volume, spy)) volumes.Add(volume);
            else if (actor is Mover mover && mover is not (SLift or SLiftDoor) && mover.KeyCount > 1 && !IsCabin(mover)) doors.Add(mover);
        }

        var sources = new List<WayCostSource>();
        NavGraph graph = NavFor(spy);
        var body = new FVector(graph.Profile.Radius, graph.Profile.Radius, 40f);
        foreach (SDamageVolume volume in volumes) Add(volume, -1, body, HazardCost);
        // A door that stands open when the match starts is not looked for: where it shuts is not known from its shape.
        foreach (Mover door in doors)
        {
            bool opens = AI.SensorDoors.OpensToABump(door) || SensorDoors(spy)?.Of(door) is { Opens: true };
            Add(door, door.CurrentKey, new FVector(16f, 16f, 40f), (opens ? SelfOpeningDoorCost : SwitchedDoorCost) / NodesPerDoor);
        }

        return sources.ToArray();

        void Add(Actor actor, int key, FVector extent, float cost)
        {
            int[] nodes = NodesIn(graph, world, actor, extent);
            if (nodes.Length > 0) sources.Add(new WayCostSource(actor, key, nodes, cost));
        }
    }

    private bool IsCabin(Mover mover)
    {
        foreach (List<NavLift> lifts in _lifts)
            foreach (NavLift lift in lifts)
                if (ReferenceEquals(lift.Cabin, mover)) return true;
        return false;
    }

    /// <summary>The nodes where a body of half size <paramref name="extent"/> at crouch height touches the actor's shape.</summary>
    private static int[] NodesIn(NavGraph graph, CollisionWorld world, Actor actor, FVector extent)
    {
        var colliders = new List<int>();
        world.GetActorColliders(actor, colliders);
        var found = new HashSet<int>();
        var near = new List<int>();
        foreach (int c in colliders)
        {
            ColliderInfo info = world.GetCollider(c);
            FVector middle = (info.Min + info.Max) * 0.5f, half = (info.Max - info.Min) * 0.5f;
            for (float z = info.Min.Z - 100f; z < info.Max.Z + 100f; z += 200f)
            {
                graph.NodesNear(new FVector(middle.X, middle.Y, z), half.Size2D() + 48f, near);
                foreach (int n in near)
                    if (!found.Contains(n) && world.OverlapsCollider(c, graph.Node(n).Floor + new FVector(0f, 0f, 60f), extent)) found.Add(n);
            }
        }

        var nodes = new int[found.Count];
        found.CopyTo(nodes);
        Array.Sort(nodes);
        return nodes;
    }
}
