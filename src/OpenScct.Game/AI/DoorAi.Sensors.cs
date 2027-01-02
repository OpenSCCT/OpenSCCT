using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Doors with a touch sensor: which open for this walker, and which somebody else has opened.</summary>
public sealed partial class DoorAi
{
    private static readonly Name NameGrabbing = new("s_GrabbingPlayer");

    private enum Opening : byte
    {
        /// <summary>No sensor opens it from here.</summary>
        No,

        /// <summary>Walking on opens it.</summary>
        OnTheWay,

        /// <summary>A sensor beside the route opens it.</summary>
        Aside,
    }

    private readonly List<int> _openWays = new();

    /// <summary>How the door opens from the side <paramref name="normal"/> points to, and where.</summary>
    private Opening Sensor(Mover door, SBasePawn pawn, FVector normal, FVector from, out FVector spot)
    {
        spot = default;
        if (SensorDoors.OpensToABump(door)) return Opening.OnTheWay;
        if (HoldsAKey(door, pawn)) return Opening.OnTheWay;
        if (_bot.World.SensorDoors(_spy)?.Of(door)?.Toward(normal) is not { Opens: true } face) return Opening.No;
        foreach (Actor sensor in face.Sensors)
        {
            // Check where the route meets the door and the points before it.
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

    /// <summary>A spy dragging a merc opens the mercs' sensors that check for that (SPresenceTrigger.Touch).</summary>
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

    /// <summary>Finds open doors that do not open for this walker but can be reached in time.</summary>
    private void SeeOpenDoors(SBasePawn pawn)
    {
        if (_bot.World.SensorDoors(_spy) is not { } doors) return;
        _openWays.Clear();
        float now = _bot.World.Now, speed = MathF.Max(200f, pawn.GroundSpeed);
        float[]? costs = null;
        foreach (SensorDoors.Door door in doors.Doors)
        {
            if (door.IsShut) continue;
            float reach = MathF.Min(LongestRun, door.TimeLeft(now)) * speed;
            if (reach <= 0f) continue;
            foreach (SensorDoors.Face face in door.Faces)
            {
                if (face.Usable || NavFollower.Horizontal(pawn.Location - face.Middle) > reach) continue;
                costs ??= _walk.CostsAround(pawn, LongestRun * speed);
                foreach (int floor in face.Floors)
                {
                    if (costs[floor] > reach) continue;
                    foreach (int way in face.Ways)
                        if (!_bot.World.ShutForGood(_spy, way)) _openWays.Add(way);
                    break;
                }
            }
        }

        _route.TakeOpen(_openWays);
    }

    /// <summary>Longest run to an open door that is considered (s).</summary>
    private const float LongestRun = 6f;
}
