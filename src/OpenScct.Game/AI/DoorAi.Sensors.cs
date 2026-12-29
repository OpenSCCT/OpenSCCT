using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>What the walker knows of doors with a touch sensor: which open for him, from where, and which stand open for a while because of somebody else.</summary>
public sealed partial class DoorAi
{
    private static readonly Name NameGrabbing = new("s_GrabbingPlayer");

    private enum Opening : byte
    {
        /// <summary>No sensor opens it for this walker from here.</summary>
        No,

        /// <summary>Walking on opens it.</summary>
        OnTheWay,

        /// <summary>A sensor beside the way opens it.</summary>
        Aside,
    }

    private readonly List<int> _openWays = new();

    /// <summary>How the door opens to this walker from the side <paramref name="normal"/> points to; <paramref name="spot"/> is where its sensor is met.</summary>
    private Opening Sensor(Mover door, SBasePawn pawn, FVector normal, FVector from, out FVector spot)
    {
        spot = default;
        if (SensorDoors.OpensToABump(door)) return Opening.OnTheWay;
        if (HoldsAKey(door, pawn)) return Opening.OnTheWay;
        if (_bot.World.SensorDoors(_spy)?.Of(door)?.Toward(normal) is not { Opens: true } face) return Opening.No;
        foreach (Actor sensor in face.Sensors)
        {
            // Where the route meets the door, or anywhere between here and there.
            for (int k = 0; k <= 4; k++)
            {
                FVector at = pawn.Location + ((from - pawn.Location) * (k / 4f));
                if (SensorDoors.Touches(sensor, at - new FVector(0f, 0f, pawn.CollisionHeight), pawn.CollisionRadius, pawn.CollisionHeight)) return Opening.OnTheWay;
            }

            FVector stop = _hitAt + (_hitNormal * (pawn.CollisionRadius + 4f)) - new FVector(0f, 0f, pawn.CollisionHeight);
            if (ReferenceEquals(door, _door) && SensorDoors.Touches(sensor, stop, pawn.CollisionRadius, pawn.CollisionHeight)) return Opening.OnTheWay;
        }

        spot = face.Spot;
        return Opening.Aside;
    }

    /// <summary>A spy who drags a mercenary along opens the mercenaries' sensors that look for that (SPresenceTrigger.Touch).</summary>
    private bool HoldsAKey(Mover door, SBasePawn pawn)
    {
        if (pawn is not SPawnAttaque { m_AttackTarget: { } held } spy || spy.Controller?.GetStateName() != NameGrabbing) return false;
        foreach (Actor sensor in Events.Sensors)
        {
            if (sensor is SPresenceTrigger { bDetectGrab: true, bCollideActors: true, bDeleteMe: false } presence &&
                DoorEvents.IsClass(held.GetUcClass(), presence.DetectedClass) && Events.SensorReachesDoor(presence, door)) return true;
        }

        return false;
    }

    /// <summary>
    /// Doors that do not open for this walker but stand open now, because a mercenary or a mate went through: he may
    /// use them while they last. He knows the map, so it does not matter whether he sees the door, only whether the
    /// way to it is short enough to get through before it shuts.
    /// </summary>
    private void SeeOpenDoors(SBasePawn pawn)
    {
        if (_bot.World.SensorDoors(_spy) is not { } doors) return;
        _openWays.Clear();
        float now = _bot.World.Now, speed = MathF.Max(200f, pawn.GroundSpeed);
        float[]? costs = null;
        foreach (SensorDoors.Door door in doors.Doors)
        {
            if (door.Switched || door.IsShut) continue;
            float reach = MathF.Min(LongestRun, door.TimeLeft(now)) * speed;
            if (reach <= 0f) continue;
            foreach (SensorDoors.Face face in door.Faces)
            {
                if (face.Opens || NavFollower.Horizontal(pawn.Location - face.Middle) > reach) continue;
                costs ??= _walk.CostsAround(pawn, LongestRun * speed);
                foreach (int floor in face.Floors)
                {
                    if (costs[floor] > reach) continue;
                    _openWays.AddRange(face.Ways);
                    break;
                }
            }
        }

        _route.TakeOpen(_openWays);
    }

    /// <summary>The longest run (s) to an open door that is worked out.</summary>
    private const float LongestRun = 6f;
}
