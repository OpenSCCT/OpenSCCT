using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>A frag thrown at the spy: he sees or hears it land and runs out of its blast before the fuse ends.</summary>
public sealed partial class SpyAi
{
    private SProjFrag? _frag;
    private float _fragNoticedAt = -100f;
    private bool _fragHeeded;
    private FVector _fragAt;

    /// <summary>
    /// The live frag that would reach him, if he has noticed it: near with a line to it (it flies past or rings on the
    /// floor), after his reaction time. A careless spy misses some, decided once for each frag.
    /// </summary>
    private bool RunsFromFrag(float now)
    {
        SProjFrag? nearest = null;
        float best = SpyAiK.FragNoticeRange * SpyAiK.FragNoticeRange;
        foreach (SProjFrag frag in World.Level.DynamicActors<SProjFrag>())
        {
            float d = (frag.Location - Pawn.Location).SizeSquared();
            if (frag.bDeleteMe || frag.bExploding || d >= best) continue;
            if (!ReferenceEquals(frag, _frag) && !World.LineOpen(AiSight.Eye(Pawn), frag.Location)) continue;
            best = d;
            nearest = frag;
        }

        if (!ReferenceEquals(nearest, _frag))
        {
            _frag = nearest;
            _fragNoticedAt = now;
            _fragHeeded = nearest is not null && Bot.Random.FRand() < SpyAiK.FragHeed + ((1f - SpyAiK.FragHeed) * Difficulty.Stealth);
        }

        if (nearest is null || !_fragHeeded || now - _fragNoticedAt < Bot.ReactionTime) return false;
        // Where it rolls to in the next moment; a wall stops it.
        FVector on = nearest.Location + (new FVector(nearest.Velocity.X, nearest.Velocity.Y, 0f) * SpyAiK.FragLead);
        _fragAt = World.LineOpen(nearest.Location, on) ? on : nearest.Location;
        return BlastReaches(Feet);
    }

    /// <summary>He knows of a frag that is still to go off.</summary>
    private bool FragLive => _fragHeeded && _frag is { bDeleteMe: false, bExploding: false };

    private bool NearFrag(FVector floor, float margin)
    {
        float reach = (_frag?.Range ?? 0) + margin;
        return (floor + new FVector(0f, 0f, 90f) - _fragAt).SizeSquared() < reach * reach;
    }

    /// <summary>The blast of the frag he runs from hurts a body on <paramref name="floor"/>.</summary>
    private bool BlastReaches(FVector floor)
    {
        FVector body = floor + new FVector(0f, 0f, 90f), bang = _fragAt + new FVector(0f, 0f, 2f), up = new(0f, 0f, 81f);
        // The blast tries his middle and 0.9 of his half height above and below it.
        return NearFrag(floor, SpyAiK.FragMargin) &&
            (World.LineOpen(bang, body) || World.LineOpen(bang, body + up) || World.LineOpen(bang, body - up));
    }

    /// <summary>The nearest floor by the way to walk that the blast does not reach, not past the frag. Null when none is known yet.</summary>
    private FVector? BlastExit(FVector threatEye)
    {
        if (ReachableAround(900f, SpyAiK.HideSpotCost) is not { Count: > 0 } nodes || WholeGraphCosts() is not { } reach) return null;
        NavGraph g = Follower.Graph;
        FVector feet = Feet, toFrag = (_fragAt - feet).SafeNormal();
        FVector? best = null;
        float bestScore = float.MaxValue;
        int stride = Math.Max(1, nodes.Count / 96);
        for (int i = 0; i < nodes.Count; i += stride)
        {
            FVector floor = g.Node(nodes[i]).Floor;
            float score = reach[nodes[i]] + (SvmMath.Max(0f, (floor - feet).SafeNormal() | toFrag) * 600f);
            if (score >= bestScore || BlastReaches(floor)) continue;
            // Distance is surer than a corner: the frag may roll on round it.
            if (NearFrag(floor, SpyAiK.FragMargin)) score += 200f;
            if (World.LineOpen(threatEye, floor + new FVector(0f, 0f, 60f))) score += 150f;
            if (score >= bestScore) continue;
            bestScore = score;
            best = floor;
        }

        return best;
    }
}
