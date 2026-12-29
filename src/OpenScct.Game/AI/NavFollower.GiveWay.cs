using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Two ways out of a standstill: a teammate who comes the other way, and a bar or a fence that holds him.</summary>
public sealed partial class NavFollower
{
    /// <summary>Teammates this close (uu between them) and both stuck stand in each other's way.</summary>
    private const float GiveWayGap = 24f;

    /// <summary>He steps back up to so far (uu), at least so far to be out of the way, and stands there until this long after he began (s).</summary>
    private const float GiveWayReach = 330f, GiveWayLeast = 90f, GiveWaySeconds = 3.5f;

    /// <summary>On a bar or a fence without a route: one way for so long (s), then the other.</summary>
    private const float DangleSeconds = 4f;

    private FVector _giveWayTo;
    private float _giveWayUntil = -1f;
    private float _dangleSince = -1f;
    private FVector _fenceAt;
    private float _fenceSeen = -1f, _fenceSince = -1f, _fenceTurnUntil = -1f;

    /// <summary>
    /// Stuck against a teammate who wants the other way (a passage one body wide): the one with room behind him steps
    /// back and lets the other by. With room for both it is the one further on in the level's list.
    /// </summary>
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

    /// <summary>The farthest place <paramref name="pawn"/> can walk straight to, away from <paramref name="mate"/>.</summary>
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

    /// <summary>Held at one place of a fence (a lip or a body above him): the other way for a while. True while that lasts.</summary>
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

    /// <summary>On a bar that no link under way uses (the route was dropped on it): lets go over a floor, else goes on along it.</summary>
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
