using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Provenance;

namespace OpenScct.Game.AI;

/// <summary>
/// The merc's feet in a fight: side-steps of changing length on floor he has checked, and a step or a walk to where no
/// team mate stands in his line of fire. The same walk takes him round a spy who holds a mate in front of him.
/// </summary>
public sealed partial class MercAi
{
    [Provenance(ProvenanceKind.Estimated, "Bot play choice: how far ahead a side-step looks for floor and walls")]
    private const float StrafeLook = 90f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: steps tried to clear a mate from the line, and the walk when none does")]
    private const float LaneWalk = 900f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: a lane found is walked to for this long before another look")]
    private const float LaneSeconds = 1.2f;

    [Provenance(ProvenanceKind.Estimated, "Bot play choice: the aim error of a merc who side-steps, against one who stands")]
    private const float StrafeSpread = 1.5f;

    private float _strafeUntil = -100f, _strafeCheckAt = -100f;
    private int _strafeSide;
    private FVector _lane;
    private float _laneUntil = -100f, _laneSearchNext = -100f;

    /// <summary>
    /// A side-step at range: each leg lasts a different time, now and then the same way again or a moment's stand.
    /// A leg ends early at a wall, a mate or an edge.
    /// </summary>
    private void Strafe(float now, ref AiPlan plan)
    {
        if (now >= _strafeUntil)
        {
            float leg = Difficulty.Skill >= AiSkill.Hard ? 0.45f + (Bot.Random.FRand() * 0.8f) : 0.9f + (Bot.Random.FRand() * 1.1f);
            float roll = Bot.Random.FRand();
            _strafeSide = _strafeSide == 0 ? (roll < 0.5f ? 1 : -1) : roll < 0.12f ? 0 : roll < 0.3f ? _strafeSide : -_strafeSide;
            _strafeUntil = now + (_strafeSide == 0 ? leg * 0.4f : leg) * Bot.Personality.Tempo;
            _strafeCheckAt = -100f;
        }

        if (_strafeSide != 0 && now >= _strafeCheckAt)
        {
            _strafeCheckAt = now + 0.15f;
            if (!OpenStep(SideYaw(_strafeSide), StrafeLook))
            {
                // The other way if that is open, else he stands and shoots.
                _strafeSide = OpenStep(SideYaw(-_strafeSide), StrafeLook) ? -_strafeSide : 0;
                if (_strafeSide == 0) _strafeUntil = now + 0.5f;
            }
        }

        if (_strafeSide < 0) plan.Keys.BT_Left = 1;
        else if (_strafeSide > 0) plan.Keys.BT_Right = 1;
    }

    private int SideYaw(int side) => (Pc.Rotation.Yaw + (side * 16384)) & 0xFFFF;

    /// <summary>His body has room and floor for <paramref name="length"/> uu along <paramref name="yaw"/>.</summary>
    private bool OpenStep(int yaw, float length)
    {
        FVector to = Feet + (new FRotator(0, yaw & 0xFFFF, 0).Vector() * length);
        World.ChargeWork(AiK.SweptTraceWork);
        return Follower.Clear(Feet, to, crouched: false) && !MateNearLine(Pawn.Location, Pawn.Location + (to - Feet), AiK.PawnRadius * 2f);
    }

    /// <summary>
    /// A mate is in the line to <paramref name="target"/>: the shortest step to a side, else the nearest floor on foot,
    /// from where the line is clear. The eyes stay on the spy. True while it has the keys.
    /// </summary>
    private bool ClearLane(FVector target, float now, ref AiPlan plan)
    {
        if (!TeammateInTheWay(target))
        {
            _laneUntil = -100f;
            return false;
        }

        if (now >= _laneUntil || (Feet - _lane).Size() < 25f)
        {
            if (now < _laneSearchNext) return false;
            _laneSearchNext = now + 0.4f;
            if (FindLane(target) is not { } lane) return false;
            _lane = lane;
            _laneUntil = now + LaneSeconds + ((lane - Feet).Size() / AiK.RunSpeed);
        }

        plan.Keys.BT_Down = plan.Keys.BT_Left = plan.Keys.BT_Right = 0;
        if ((Feet - _lane).Size() < 260f && Follower.Clear(Feet, _lane, crouched: false))
        {
            Follower.Clear();
            plan.Keys.BT_Up = 1;
            plan.MoveYaw = NavFollower.YawTo(Feet, _lane) & 0xFFFF;
            return true;
        }

        FRotator view = (target - AiSight.Eye(Pawn)).Rotation();
        MoveTo(_lane, now, ref plan, sneak: false, penalty: KeepToNear);
        if (OpeningWay) return true;
        plan.MoveYaw ??= plan.Yaw;
        plan.Yaw = view.Yaw & 0xFFFF;
        plan.Pitch = view.Pitch;
        plan.Tolerance = 65536;
        return true;
    }

    private FVector? FindLane(FVector target)
    {
        FVector eyeLift = AiSight.Eye(Pawn) - Feet;
        int toward = NavFollower.YawTo(Pawn.Location, target);
        int first = _strafeLeft ? -1 : 1;
        ReadOnlySpan<float> lengths = [90f, 160f, 240f];
        foreach (float length in lengths)
        {
            for (int k = 0; k < 4; k++)
            {
                // Square to the line first, then slanting forward.
                int yaw = toward + ((k % 2 == 0 ? first : -first) * (k < 2 ? 16384 : 9000));
                FVector step = Feet + (new FRotator(0, yaw & 0xFFFF, 0).Vector() * length);
                if (LaneFrom(step + eyeLift, target) && OpenStep(yaw, length) && !InBlast(step)) return step;
            }
        }

        return NearFloor(LaneWalk, floor =>
        {
            float range = (floor - target).Size();
            return range is > 160f and < 800f && !InBlast(floor) && LaneFrom(floor + eyeLift, target) ? 0f : null;
        });
    }

    private bool LaneFrom(FVector eye, FVector target) => !MateInLine(eye, target) && World.LineOpen(eye, target);
}
