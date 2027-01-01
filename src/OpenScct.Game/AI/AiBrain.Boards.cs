using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;
using OpenScct.Physics.Collision;

namespace OpenScct.Game.AI;

public abstract partial class AiBrain
{
    /// <summary>How far along the route to look for a way that has to be broken open (uu).</summary>
    private const float BoardLookAhead = 330f;

    /// <summary>Farthest distance to fire at boards from (uu).</summary>
    private const float BoardRange = 420f;

    /// <summary>Seconds at one way before the bot leaves it for another route.</summary>
    private const float BoardGiveUpSeconds = 9f;

    /// <summary>Time without an opening before the bot steps on and fires again (s), and how far (uu).</summary>
    private const float BoardShotSeconds = 3f, BoardStepOn = 70f;

    /// <summary>Steepest pitch the view may take, as a sine (about 60 degrees).</summary>
    private const float BoardSteepest = 0.87f;

    private NavOpening? _breaking;
    private FVector? _boardMissedFrom;
    private float _breakingAt;
    private float _breakingTick = -10f;

    /// <summary>True while a door or boards on the route own the keys.</summary>
    protected bool OpeningWay => Doors.Busy || BreakingBoards;

    /// <summary>Ways broken open (diagnostics).</summary>
    public int WaysOpened { get; private set; }

    /// <summary>True while the bot stands before boards to break them.</summary>
    protected bool BreakingBoards => _breaking is not null && World.Now - _breakingTick < 0.2f;

    /// <summary>
    /// Fires at <paramref name="aim"/> on the first of the boards, the view already turning to it.
    /// <paramref name="started"/> is true on the first tick before the boards.
    /// </summary>
    protected virtual void FireAtBoard(FVector aim, bool started, ref AiPlan plan) { }

    /// <summary>Stands before boards or a bullet-only door and breaks them. True while this owns the keys.</summary>
    private bool BreakOpen(float now, ref AiPlan plan)
    {
        if (!Follower.BreaksBoards) return false;
        IReadOnlyList<NavOpening> ways = World.ClosedWays(Spy);
        if (_breaking is { } done && !done.Closed)
        {
            _breaking = null;
            _boardMissedFrom = null;
            WaysOpened++;
            Follower.Resume();
        }

        if (ways.Count == 0 || Pawn.Physics != EPhysics.PHYS_Walking)
        {
            _breaking = null;
            return false;
        }

        if (_breaking is null || now - _breakingTick > 0.5f)
        {
            _breaking = WayAhead(ways);
            _breakingAt = now;
        }

        _breakingTick = now;
        if (_breaking is not { } way) return false;

        if (now - _breakingAt > BoardGiveUpSeconds)
        {
            _breaking = null;
            if (way.Link >= 0) World.MarkBadLink(Spy, way.Link);
            else World.MarkBadEdges(Spy, [way.Edge]);
            Follower.Replan(Pawn);
            return false;
        }

        if (now - _breakingAt > BoardShotSeconds) _boardMissedFrom = Pawn.Location;
        bool stepOn = _boardMissedFrom is { } from && (from - Pawn.Location).SizeSquared() < BoardStepOn * BoardStepOn;
        foreach (SGamePlayObject board in way.Boards)
        {
            if (stepOn || !NavOpening.Blocks(board) || !SeesBoard(board, out FVector aim)) continue;
            plan.Keys = default;
            plan.Crouched = false;
            LookAt(aim, ref plan);
            plan.Tolerance = 65536;
            FireAtBoard(aim, now - _breakingAt < 0.05f, ref plan);
            Follower.Resume();
            return true;
        }

        // Not in sight from here: keep walking. The time only counts at the boards.
        _breaking = null;
        return false;
    }

    private NavOpening? WayAhead(IReadOnlyList<NavOpening> ways)
    {
        IReadOnlyList<NavStep> path = Follower.Path;
        FVector at = Feet;
        float walked = 0f;
        for (int k = Follower.NextIndex; k < path.Count && walked < BoardLookAhead; k++)
        {
            foreach (NavOpening way in ways)
            {
                if (!way.CanBreak || !way.Closed) continue;
                if (way.Link >= 0 ? way.Link == path[k].Link : path[k].Link < 0 && Crosses(way, at, path[k].Point)) return way;
            }

            if (path[k].Link >= 0) break;
            walked += NavFollower.Horizontal(path[k].Point - at);
            at = path[k].Point;
        }

        return null;
    }

    /// <summary>True when one of the way's boards stops the step between two places.</summary>
    private bool Crosses(NavOpening way, FVector a, FVector b)
    {
        FVector lift = new(0f, 0f, Pawn.CollisionHeight);
        // Past a floor edge the board is met at walking height.
        b.Z = MathF.Max(a.Z, b.Z);
        return World.Collision.LineCheck(out FCheckResult hit, Pawn, b + lift, a + lift, new FVector(20f, 20f, Pawn.CollisionHeight * 0.7f),
                ETraceFlags.TRACE_Blocking | ETraceFlags.TRACE_Others) &&
            hit.Actor is SGamePlayObject board && Array.IndexOf(way.Boards, board) >= 0;
    }

    /// <summary>A point of the board that a shot from here reaches.</summary>
    private bool SeesBoard(SGamePlayObject board, out FVector aim)
    {
        FVector eye = AiSight.Eye(Pawn);
        FVector to = board.Location - eye;
        FVector across = new FVector(-to.Y, to.X, 0f).SafeNormal();
        ReadOnlySpan<float> sides = [0f, 24f, -24f, 48f, -48f], heights = [0f, 8f, -8f];
        foreach (float off in sides)
        {
            foreach (float up in heights)
            {
                aim = board.Location + across * off + new FVector(0f, 0f, up);
                if (MathF.Abs((aim - eye).SafeNormal().Z) > BoardSteepest) continue;
                if (World.Collision.LineCheck(out FCheckResult hit, Pawn, aim + (aim - eye).SafeNormal() * 40f, eye, default,
                        Combat.TraceHitZones.WorldFlags) &&
                    ReferenceEquals(hit.Actor, board) && (hit.Location - eye).Size() < BoardRange)
                {
                    aim = hit.Location;
                    return true;
                }
            }
        }

        aim = default;
        return false;
    }
}
