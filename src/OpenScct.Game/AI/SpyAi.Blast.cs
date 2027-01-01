using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Running from a frag: the spy sees or hears it land and leaves its blast before the fuse ends.</summary>
public sealed partial class SpyAi
{
    private SProjFrag? _frag;
    private float _fragNoticedAt = -100f;
    private bool _fragHeeded;
    private FVector _fragAt;

    /// <summary>True when a live frag would reach the spy and they have noticed it. Rolled once per frag.</summary>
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
        // Where it rolls in the next moment. A wall stops it.
        FVector on = nearest.Location + (new FVector(nearest.Velocity.X, nearest.Velocity.Y, 0f) * SpyAiK.FragLead);
        _fragAt = World.LineOpen(nearest.Location, on) ? on : nearest.Location;
        return BlastReaches(Feet);
    }

    /// <summary>True while a frag the spy knows of has not gone off.</summary>
    private bool FragLive => _fragHeeded && _frag is { bDeleteMe: false, bExploding: false };

    private bool NearFrag(FVector floor, float margin)
    {
        float reach = (_frag?.Range ?? 0) + margin;
        return (floor + new FVector(0f, 0f, 90f) - _fragAt).SizeSquared() < reach * reach;
    }

    /// <summary>True when the blast of the known frag would hurt a body on <paramref name="floor"/>.</summary>
    private bool BlastReaches(FVector floor)
    {
        FVector body = floor + new FVector(0f, 0f, 90f), bang = _fragAt + new FVector(0f, 0f, 2f), up = new(0f, 0f, 81f);
        // The blast tests the body's middle and 0.9 of the half height above and below it.
        return NearFrag(floor, SpyAiK.FragMargin) &&
            (World.LineOpen(bang, body) || World.LineOpen(bang, body + up) || World.LineOpen(bang, body - up));
    }

    /// <summary>The nearest floor by walking that is safe from the blast. Null while unknown.</summary>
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
            // Distance is safer than a corner, because the frag may roll around it.
            if (NearFrag(floor, SpyAiK.FragMargin)) score += 200f;
            if (World.LineOpen(threatEye, floor + new FVector(0f, 0f, 60f))) score += 150f;
            if (score >= bestScore) continue;
            bestScore = score;
            best = floor;
        }

        return best;
    }
}
