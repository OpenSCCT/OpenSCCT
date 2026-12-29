using System;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

// Crawlspaces: down before the mouth, in, along the way and out at the far end. A crawling spy can do nothing else, so
// once he is in he goes on to an end, whatever became of the route.
public sealed partial class NavFollower
{
    /// <summary>How long getting in, and a stretch without headway inside, may take (s).</summary>
    private const float CrawlInSeconds = 5f, CrawlStuckSeconds = 2.5f;

    private NavCrawlWay? _crawl;
    private int _crawlNext;
    private int _crawlWay;
    private float _crawlLeft;
    private float _crawlMovedAt;

    private NavCommand TraverseCrawl(SBasePawn pawn, float now, NavStep step, NavLink link)
    {
        if (!_world.Crawls.TryGetValue(step.Link, out NavCrawlWay? way)) return Fail(pawn, link, step);
        if (_phase == TPhase.None) Enter(TPhase.Approach, now);
        var cmd = new NavCommand { Busy = true, Tolerance = 2500 };
        FVector at = pawn.Location;
        if (_phase == TPhase.Approach)
        {
            float off = Horizontal(link.Start - at);
            if (off > 14f)
            {
                cmd.Yaw = YawTo(at, link.Start);
                cmd.Keys.BT_Up = 1;
                cmd.Keys.FastSpeed = off > 100f;
                return now - _phaseAt > 8f ? Fail(pawn, link, step) : cmd;
            }

            Enter(TPhase.Press, now);
        }

        cmd.Crouched = true;
        cmd.Yaw = YawTo(at, way.Points[1] + (way.Points[2] - way.Points[1]).SafeNormal() * 40f);
        if (pawn.bIsCrouched)
        {
            cmd.Keys.BT_Up = 1;
            cmd.Keys.FastSpeed = true;
            _crawl = way;
            _crawlNext = 1;
            _crawlWay = 1;
            _crawlLeft = float.MaxValue;
        }

        return now - _phaseAt > CrawlInSeconds ? Fail(pawn, link, step) : cmd;
    }

    /// <summary>
    /// True while the pawn crawls, with the keys that take it on to the end of its way. When it has just come out the
    /// walk goes on from there.
    /// </summary>
    public bool Crawls(SBasePawn pawn, float now, out NavCommand cmd)
    {
        ArgumentNullException.ThrowIfNull(pawn);
        cmd = default;
        if (!pawn.IsCrawling)
        {
            if (_crawl is { } done && _phase != TPhase.Press)
            {
                _crawl = null;
                if (_hasGoal && !Failed) LinkPassed(pawn, _crawlWay > 0 ? done.Link : -1);
            }

            return false;
        }

        if (_phase == TPhase.Press) _phase = TPhase.None;
        if (_crawl is null && !PickCrawl(pawn)) return false;
        FVector[] points = _crawl!.Points;
        FVector feet = Feet(pawn);
        while (true)
        {
            FVector leg = points[_crawlNext] - points[_crawlNext - _crawlWay];
            float left = (points[_crawlNext] - feet) | leg.SafeNormal();
            bool last = _crawlWay > 0 ? _crawlNext == points.Length - 1 : _crawlNext == 0;
            if (left > 6f || last)
            {
                if (left < _crawlLeft - 4f)
                {
                    _crawlLeft = left;
                    _crawlMovedAt = now;
                }

                break;
            }

            _crawlNext += _crawlWay;
            _crawlLeft = float.MaxValue;
        }

        // Somebody lies in the way, or the space is shut: back to the other end.
        if (now - _crawlMovedAt > CrawlStuckSeconds)
        {
            _crawlNext -= _crawlWay;
            _crawlWay = -_crawlWay;
            _crawlLeft = float.MaxValue;
            _crawlMovedAt = now;
            _world.MarkBadLink(_spy, _crawl.Link);
        }

        FVector target = points[_crawlNext];
        if (_crawlNext == 0 || _crawlNext == points.Length - 1) target += (target - points[_crawlNext - _crawlWay]).SafeNormal() * 60f;
        cmd = new NavCommand { Busy = true, Tolerance = 9000, Yaw = YawTo(feet, target), Crouched = true };
        cmd.Keys.BT_Up = 1;
        cmd.Keys.FastSpeed = true;
        ResetClock();
        return true;
    }

    /// <summary>The pawn is in a crawlspace without a way of its own: the way it lies on whose end is nearest to the goal.</summary>
    private bool PickCrawl(SBasePawn pawn)
    {
        FVector feet = Feet(pawn);
        float best = float.MaxValue;
        foreach (NavCrawlWay way in _world.Crawls.Values)
        {
            for (int k = 1; k < way.Points.Length; k++)
            {
                FVector a = way.Points[k - 1], leg = way.Points[k] - a;
                float t = Math.Clamp(((feet - a) | leg) / MathF.Max(leg.SizeSquared(), 1f), 0f, 1f);
                float off = (a + leg * t - feet).Size();
                float cost = off * 20f + (_hasGoal ? (way.Points[^1] - _goal).Size() : (way.Points[^1] - feet).Size());
                if (cost >= best) continue;
                best = cost;
                _crawl = way;
                _crawlNext = k;
            }
        }

        _crawlWay = 1;
        _crawlLeft = float.MaxValue;
        return _crawl is not null;
    }
}
