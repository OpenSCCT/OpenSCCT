using System;
using System.Collections.Generic;
using OpenScct.Core;

namespace OpenScct.Game.AI;

public sealed partial class SpyAi
{
    private enum SideStage : byte { Off, Direct, Round }

    private const float SideCell = 200f;

    private SideStage _side;
    private FVector? _sideGoal;
    private readonly HashSet<(int X, int Y, int Z)> _directWay = [];

    /// <summary>Ways planned round the direct one (tests and measurements).</summary>
    internal int SideRoutes { get; private set; }

    /// <summary>
    /// A long way to an objective is mostly not the direct one, which is where the mercs wait. The direct way is planned
    /// first. Its middle then costs extra and the route is planned again, so he goes round by whatever other way the map
    /// has, and stays on the direct one where it has none. Rolled once an objective; not in a hurry.
    /// </summary>
    private void SideRoute(FVector goal, bool hurry, float now)
    {
        if (_sideGoal is not { } old || (old - goal).SizeSquared() > 120f * 120f)
        {
            _sideGoal = goal;
            _directWay.Clear();
            bool round = !hurry && Rush < 0.6f && !HuntedAt(now) && (goal - Feet).SizeSquared() > SpyAiK.SideRouteEnd * SpyAiK.SideRouteEnd &&
                Bot.Random.FRand() < SvmMath.Lerp(SpyAiK.SideRouteLeast, SpyAiK.SideRouteMost, Difficulty.Stealth);
            _side = round ? SideStage.Direct : SideStage.Off;
        }

        if (hurry && _side != SideStage.Off)
        {
            _side = SideStage.Off;
            _directWay.Clear();
        }

        if (_side != SideStage.Direct || !Follower.HasGoal || Follower.Planning || Follower.Searching || Follower.Failed ||
            (Follower.Goal - goal).SizeSquared() > 60f * 60f || Follower.Path.Count == 0) return;
        float length = 0f;
        FVector at = Feet;
        for (int i = Follower.NextIndex; i < Follower.Path.Count; i++)
        {
            length += (Follower.Path[i].Point - at).Size();
            at = Follower.Path[i].Point;
        }

        if (length < SpyAiK.SideRouteMin)
        {
            _side = SideStage.Off;
            return;
        }

        float walked = 0f;
        at = Feet;
        for (int i = Follower.NextIndex; i < Follower.Path.Count; i++)
        {
            FVector point = Follower.Path[i].Point;
            walked += (point - at).Size();
            at = point;
            if (walked < SpyAiK.SideRouteStart || length - walked < SpyAiK.SideRouteEnd) continue;
            (int x, int y, int z) = SideCellOf(point);
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++) _directWay.Add((x + dx, y + dy, z));
        }

        _side = SideStage.Round;
        SideRoutes++;
        _replanRoute = true;
    }

    private bool OnDirectWay(FVector floor)
    {
        if (_side != SideStage.Round) return false;
        (int x, int y, int z) = SideCellOf(floor);
        return _directWay.Contains((x, y, z)) || _directWay.Contains((x, y, z + 1)) || _directWay.Contains((x, y, z - 1));
    }

    private static (int X, int Y, int Z) SideCellOf(FVector p) =>
        ((int)MathF.Floor(p.X / SideCell), (int)MathF.Floor(p.Y / SideCell), (int)MathF.Floor(p.Z / 160f));
}
