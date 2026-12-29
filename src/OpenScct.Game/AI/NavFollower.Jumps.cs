using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.Movement;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

public sealed partial class NavFollower
{
    private NavCommand TraverseJump(SBasePawn pawn, float now, int viewYaw, NavStep step, NavLink link)
    {
        var cmd = new NavCommand { Busy = true, Crouched = false, Tolerance = 1500, Yaw = link.Yaw };
        FVector direction = YawVector(link.Yaw);
        if (_phase == TPhase.None)
        {
            _crossed = false;
            Enter(TPhase.Approach, now);
        }
        if (_phase == TPhase.Approach)
        {
            FVector runup = link.Start - direction * 80f;
            if (Horizontal(runup - pawn.Location) > 12f)
            {
                cmd.Yaw = YawTo(pawn.Location, runup);
                cmd.Keys.BT_Up = 1;
                if (now - _phaseAt > 6f) return Fail(pawn, link, step);
                return cmd;
            }
            Enter(TPhase.Face, now);
        }
        if (_phase == TPhase.Face)
        {
            if (pawn.bIsCrouched || !Still(pawn) || YawError(viewYaw, link.Yaw) > 300)
            {
                if (now - _phaseAt > 4f) return Fail(pawn, link, step);
                return cmd;
            }
            Enter(TPhase.RunUp, now);
        }
        if (_phase == TPhase.RunUp)
        {
            if (PawnNear(pawn, AiK.PawnNoJumpGap) || TeammateBelow(pawn, link.End))
            {
                if (now - _phaseAt > 4f) return Fail(pawn, link, step);
                return cmd;
            }
            cmd.Keys.BT_Up = 1;
            cmd.Keys.FastSpeed = true;
            if (((pawn.Location - link.Start) | direction) >= -12f)
            {
                if (pawn.Physics != EPhysics.PHYS_Walking || Speed(pawn) < Graph.Profile.JumpSpeed * 0.7f)
                    return Fail(pawn, link, step);
                cmd.Keys.Press(AiCommand.Jump);
                Enter(TPhase.Air, now);
            }
            else if (now - _phaseAt > 3f) return Fail(pawn, link, step);
            return cmd;
        }
        if (_phase == TPhase.Air)
        {
            cmd.Tolerance = 65536;
            cmd.Keys.FastSpeed = true;
            // Keep the checked heading through flight, then absorb momentum on the supported run-out.
            cmd.Keys.BT_Up = 1;
            _crossed |= pawn.Physics == EPhysics.PHYS_Falling;
            if (pawn.Physics == EPhysics.PHYS_Walking && now - _phaseAt > 0.25f)
            {
                bool reached = ((pawn.Location - link.Start) | direction) >=
                    ((link.End - link.Start) | direction) - Graph.Profile.Radius;
                return _crossed && reached ? Done(pawn, link, step) : Fail(pawn, link, step);
            }
            if (now - _phaseAt > 2f) return Fail(pawn, link, step);
        }
        return cmd;
    }

    /// <summary>
    /// In the air of a hop onto a step (<see cref="NavEdgeKind.HopUp"/>): forward stays held, so the body slides over
    /// the edge or the ledge's own climb takes it. Missed, it is tried twice more from the start.
    /// </summary>
    private NavCommand HopUp(SBasePawn pawn, float now, NavStep step, NavLink link, NavCommand cmd)
    {
        cmd.Yaw = link.Yaw;
        cmd.Keys.BT_Up = 1;
        cmd.Keys.FastSpeed = true;
        float t = now - _phaseAt;
        if (pawn.Controller is SPlayerController pc && pc.IsInState(MovementStateNames.OnLedge))
        {
            Enter(TPhase.Hang, now);
            return cmd;
        }

        if (pawn.Physics == EPhysics.PHYS_Walking && t > 0.3f)
        {
            if (MathF.Abs(Feet(pawn).Z - link.End.Z) <= Graph.Profile.StepUp + 6f) return Done(pawn, link, step);
            if (++_tries > 2) return Fail(pawn, link, step);
            Enter(TPhase.Approach, now);
            return new NavCommand { Tolerance = 9000, Busy = true };
        }

        return t > 5f ? Fail(pawn, link, step) : cmd;
    }

    /// <summary>
    /// A low edge takes a runner up by itself: he stands on top before he pressed jump, and a jump from there would
    /// throw him off the far side.
    /// </summary>
    private bool CarriedUp(SBasePawn pawn, NavLink link) =>
        link.Kind is NavEdgeKind.HopUp or NavEdgeKind.LedgeClimb && pawn.Physics == EPhysics.PHYS_Walking &&
        link.End.Z - link.Start.Z > 2f * Graph.Profile.StepUp && MathF.Abs(Feet(pawn).Z - link.End.Z) <= Graph.Profile.StepUp + 6f;
}
