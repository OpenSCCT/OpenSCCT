using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Keeps the merc and teammates clear of live frags.</summary>
public sealed partial class MercAi
{
    /// <summary>Added to the blast radius (500 uu) when judging a floor, a step or a throw.</summary>
    private const float BlastMargin = 60f;

    /// <summary>How far ahead a moving frag is projected at its present speed (s).</summary>
    private const float BlastLead = 0.35f;

    /// <summary>Distance at which a teammate's frag is noticed on an open line (uu).</summary>
    private const float FragNoticeRange = 900f;

    /// <summary>Pause before another search after one that found no safe floor (s).</summary>
    private const float NoFloorSeconds = 0.6f;

    private readonly List<(FVector At, float Range)> _blasts = new();
    private readonly Dictionary<SProjFrag, float> _fragNoticed = new();
    private readonly List<SProjFrag> _fragGone = new();
    private FVector _blastExit;
    private float _blastExitUntil = -100f;
    private bool _blastExitClear;
    private bool _fleeing;

    /// <summary>How close to a spot behind cover the merc steps after the walk has ended (uu).</summary>
    private const float ExitReach = 4f;

    /// <summary>Records live frags: the merc's own at once, a teammate's after the reaction time.</summary>
    private void NoteFrags(float now)
    {
        _blasts.Clear();
        foreach (SProjFrag frag in World.Level.DynamicActors<SProjFrag>())
        {
            if (frag.bDeleteMe || frag.bExploding) continue;
            bool own = ReferenceEquals(frag.Owner, Pawn) || ReferenceEquals(frag.Instigator, Pawn);
            if (!_fragNoticed.TryGetValue(frag, out float since))
            {
                FVector eye = AiSight.Eye(Pawn);
                if (!own && ((frag.Location - eye).Size() > FragNoticeRange || !World.LineOpen(eye, frag.Location))) continue;
                _fragNoticed[frag] = since = now;
            }

            if (own || now - since >= Bot.ReactionTime * 0.6f)
            {
                // Project its roll. A fall ends on the floor and a roll at a wall.
                FVector on = frag.Location + (new FVector(frag.Velocity.X, frag.Velocity.Y, 0f) * BlastLead);
                _blasts.Add((World.LineOpen(frag.Location, on) ? on : frag.Location, frag.Range));
            }
        }

        if (_fragNoticed.Count == 0) return;
        _fragGone.Clear();
        foreach (SProjFrag frag in _fragNoticed.Keys)
        {
            if (frag.bDeleteMe || frag.bExploding) _fragGone.Add(frag);
        }

        foreach (SProjFrag frag in _fragGone) _fragNoticed.Remove(frag);
    }

    /// <summary>True when a known frag would hurt a pawn on <paramref name="floor"/>.</summary>
    private bool InBlast(FVector floor, float margin = BlastMargin)
    {
        FVector body = floor + new FVector(0f, 0f, 90f);
        foreach ((FVector at, float range) in _blasts)
        {
            if ((body - at).Size() >= range + margin) continue;
            // Cover must hide the whole body. The blast traces to the middle and to 0.9 of the half height above and
            // below it.
            FVector bang = at + new FVector(0f, 0f, 2f);
            if (World.LineOpen(bang, body) || World.LineOpen(bang, body + new FVector(0f, 0f, 81f)) ||
                World.LineOpen(bang, body - new FVector(0f, 0f, 81f))) return true;
        }

        return false;
    }

    /// <summary>Runs from a nearby frag or gets behind cover. True while it owns the keys.</summary>
    private bool FleeBlast(float now, ref AiPlan plan)
    {
        if (_blasts.Count == 0 || !InBlast(Feet))
        {
            if (_blasts.Count == 0) _blastExitUntil = -100f;
            return false;
        }

        if (now >= _blastExitUntil || _blastExitClear && InBlast(_blastExit, 0f))
        {
            // A two second fuse allows 700 uu of running. Without a clear floor take the farthest one, and look again
            // as the frag rolls.
            FVector? clear = NearFloor(900f, floor => InBlast(floor) ? null : 0f);
            _blastExitClear = clear is not null;
            _blastExitUntil = now + (_blastExitClear ? 2.5f : NoFloorSeconds);
            _blastExit = clear ?? NearFloor(900f, floor => MathF.Max(0f, 1200f - Nearest(floor))) ?? Feet;
        }

        _fleeing = true;
        MoveTo(_blastExit, now, ref plan, sneak: false, penalty: KeepToNear);
        _fleeing = false;
        // The walk ends up to 20 uu short, where narrow cover does not hide the whole body yet.
        if (_blastExitClear && Follower.Arrived && NavFollower.Horizontal(_blastExit - Pawn.Location) > ExitReach)
        {
            plan.Yaw = NavFollower.YawTo(Pawn.Location, _blastExit);
            plan.Tolerance = 3000;
            plan.Keys.BT_Up = 1;
            plan.Keys.FastSpeed = false;
        }

        return true;

        float Nearest(FVector floor)
        {
            float d = float.MaxValue;
            foreach ((FVector at, _) in _blasts) d = MathF.Min(d, (floor - at).Size());
            return d;
        }
    }

    /// <summary>Drops keys that would carry the merc from safe ground into a blast.</summary>
    private void KeepOffBlast(ref AiPlan plan)
    {
        if (_blasts.Count == 0 || !plan.Keys.Moving) return;
        int yaw = plan.MoveYaw ?? (Pc.Rotation.Yaw + (plan.Keys.BT_Up != 0 ? 0 : plan.Keys.BT_Down != 0 ? 32768 : plan.Keys.BT_Right != 0 ? 16384 : -16384));
        FVector next = Feet + (new FRotator(0, yaw & 0xFFFF, 0).Vector() * 90f);
        if (InBlast(Feet, 0f) || !InBlast(next)) return;
        plan.Keys.BT_Up = plan.Keys.BT_Down = plan.Keys.BT_Left = plan.Keys.BT_Right = 0;
    }

    /// <summary>True when a teammate could be in the blast, now or along their way.</summary>
    private bool MateNearBlast(SPAWNDEFENSE mate, FVector target, float reach, float seconds)
    {
        if ((mate.Location - target).SizeSquared() < reach * reach) return true;
        FVector velocity = new(mate.Velocity.X, mate.Velocity.Y, 0f);
        for (float t = 0.5f; t <= seconds && velocity.SizeSquared() > 50f * 50f; t += 0.5f)
        {
            if ((mate.Location + (velocity * t) - target).SizeSquared() < reach * reach) return true;
        }

        foreach (AiController other in World.Bots)
        {
            if (!ReferenceEquals(other.Pawn, mate) || other.Brain?.Follower is not { HasGoal: true } way) continue;
            float left = AiK.RunSpeed * seconds;
            FVector at = NavFollower.Feet(mate);
            for (int i = way.NextIndex; i < way.Path.Count && left > 0f; i++)
            {
                FVector point = way.Path[i].Point;
                left -= (point - at).Size();
                at = point;
                if ((point + new FVector(0f, 0f, 90f) - target).SizeSquared() < reach * reach) return true;
            }
        }

        return false;
    }
}
