using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Two ways out of a standstill: an oncoming teammate, and a bar or fence that holds the pawn.</summary>
public sealed partial class NavFollower
{
    /// <summary>Gap within which two stuck teammates block each other (uu).</summary>
    private const float GiveWayGap = 24f;

    /// <summary>Farthest and shortest step back (uu), and how long it lasts in all (s).</summary>
    private const float GiveWayReach = 330f, GiveWayLeast = 90f, GiveWaySeconds = 3.5f;

    /// <summary>On a bar or fence without a route: seconds in one direction before trying the other.</summary>
    private const float DangleSeconds = 4f;

    private FVector _giveWayTo;
    private float _giveWayUntil = -1f;
    private float _dangleSince = -1f;
    private FVector _fenceAt;
    private float _fenceSeen = -1f, _fenceSince = -1f, _fenceTurnUntil = -1f;

    /// <summary>Steps back for an oncoming teammate. With room for both, the later in the level's list.</summary>
    private bool GiveWay(Pawn pawn, float now)
    {
        SBasePawn? mate = null;
        bool afterMate = false;
        foreach (SBasePawn p in _world.Level.DynamicActors<SBasePawn>())
        {
            if (ReferenceEquals(p, pawn))
            {
                afterMate = mate is not null;
                continue;
            }

            if (p.bDeleteMe || p.Health <= 0 || !p.bCollideActors || p is SPawnAttaque != _spy) continue;
            FVector d = p.Location - pawn.Location;
            if (MathF.Abs(d.Z) <= pawn.CollisionHeight + p.CollisionHeight &&
                Horizontal(d) - pawn.CollisionRadius - p.CollisionRadius < GiveWayGap) mate = p;
        }

        if (mate is null || !RoomBehind(pawn, mate, out FVector to) || !afterMate && RoomBehind(mate, pawn, out _)) return false;
        _giveWayTo = to;
        _giveWayUntil = now + GiveWaySeconds;
        ResetClock();
        Trace?.Invoke($"stuck at {pawn.Location}: gives way to a teammate, back to {to}");
        return true;
    }

    /// <summary>The farthest place to walk straight to, away from <paramref name="mate"/>.</summary>
    private bool RoomBehind(Pawn pawn, Pawn mate, out FVector to)
    {
        FVector feet = Feet(pawn), away = pawn.Location - mate.Location;
        float best = GiveWayLeast;
        to = default;
        Graph.NodesNear(feet, GiveWayReach, _avoidScratch);
        foreach (int n in _avoidScratch)
        {
            FVector floor = Graph.Node(n).Floor, d = floor - feet;
            float far = Horizontal(d);
            if (far <= best || (d.X * away.X) + (d.Y * away.Y) < 0.5f * far * Horizontal(away) ||
                !Clear(feet, floor, !Graph.Node(n).Standing)) continue;
            best = far;
            to = floor;
        }

        return best > GiveWayLeast;
    }

    private NavCommand StepBack(Pawn pawn)
    {
        var cmd = new NavCommand { Tolerance = 16384 };
        ResetClock();
        if (Horizontal(_giveWayTo - pawn.Location) < 20f) return cmd;
        cmd.Yaw = YawTo(pawn.Location, _giveWayTo);
        cmd.Keys.BT_Up = 1;
        cmd.Keys.FastSpeed = true;
        int node = Graph.NearestNode(_giveWayTo);
        cmd.Crouched = pawn.bIsCrouched || node >= 0 && !Graph.Node(node).Standing;
        return cmd;
    }

    /// <summary>True while the pawn goes the other way after being blocked on a fence by a lip or a body.</summary>
    private bool HeldOnFence(FVector at, float now)
    {
        if (now - _fenceSeen > 0.5f || now < _fenceSeen || (at - _fenceAt).SizeSquared() > 24f * 24f)
        {
            _fenceAt = at;
            _fenceSince = now;
            if (now - _fenceSeen > 0.5f || now < _fenceSeen) _fenceTurnUntil = -1f;
        }
        else if (now - _fenceSince > DangleSeconds * 0.5f)
        {
            _fenceSince = now;
            _fenceTurnUntil = now < _fenceTurnUntil ? -1f : now + DangleSeconds;
        }

        _fenceSeen = now;
        return now < _fenceTurnUntil;
    }

    /// <summary>Leaves a bar that the route does not use: lets go over floor, else moves along it.</summary>
    private bool LeaveBar(SBasePawn pawn, float now, out NavCommand cmd)
    {
        cmd = new NavCommand { Tolerance = 65536, Busy = true };
        if (_phase != TPhase.None || pawn.Physics != EPhysics.PHYS_OnPipeH)
        {
            _dangleSince = -1f;
            return false;
        }

        if (_dangleSince < 0f || now < _dangleSince) _dangleSince = now;
        float t = now - _dangleSince;
        if (t > 4f * DangleSeconds || _world.FloorWithin(pawn.Location, Graph.Profile.SafeDrop)) cmd.Keys.bCrouch = (byte)(t % 1f < 0.5f ? 1 : 0);
        else if ((int)(t / DangleSeconds) % 2 == 0) cmd.Keys.BT_Up = 1;
        else cmd.Keys.BT_Down = 1;
        cmd.Keys.FastSpeed = true;
        _offRoute = true;
        ResetClock();
        return true;
    }
}
