using System;
using System.Collections.Generic;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.SBase;

namespace OpenScct.Game.AI;

/// <summary>Getting out of the mercs' sight: where to, and what to do until that is known.</summary>
public sealed partial class SpyAi
{
    private const int MaxHideEyes = 4;

    private readonly FVector[] _hideEyes = new FVector[MaxHideEyes];
    private int _hideEyeCount;
    private FVector _hideSpot;
    private float _hideSpotAt = -100f;
    private bool _hasHideSpot;

    /// <summary>The next evasion looks for its own spot. The last one may be on the other side of the map.</summary>
    private void ForgetHideSpot()
    {
        _hasHideSpot = false;
        _hideSpotAt = -100f;
    }

    /// <summary>Where the spy runs to, when that is known (tests).</summary>
    internal FVector? HideSpot => _hasHideSpot ? _hideSpot : null;

    private bool AtHideSpot => _hasHideSpot && NavFollower.Horizontal(Feet - _hideSpot) < 40f && MathF.Abs(Feet.Z - _hideSpot.Z) < 60f;

    private void Evade(float now, ref AiPlan plan)
    {
        FVector threatEye = (_threat is not null ? Bot.Memory.Find(_threat)?.BelievedEye : null) ??
            Bot.Memory.Best()?.BelievedEye ?? Pawn.Location;
        CollectEyes(threatEye);

        bool there = AtHideSpot;
        if (now - _hideSpotAt > (there ? SpyAiK.HideStaySeconds : 1.5f) || now < _hideSpotAt)
        {
            if (FindHideSpot(threatEye) is { } spot)
            {
                _hideSpot = spot;
                _hideSpotAt = now;
                _hasHideSpot = true;
                there = AtHideSpot;
            }
            else if (!_hasHideSpot && StepAway(threatEye) is { } step)
            {
                // The sweep that says where he can walk is under way: a few steps out of the line meanwhile.
                _hideSpot = step;
                _hasHideSpot = true;
            }
        }

        if (there || !_hasHideSpot)
        {
            // There, or nowhere to go: low and still, with an eye on where he comes from.
            plan.Crouched = true;
            FVector watch = _leftTerminal is { } left && now < _awayUntil ? left.Location : threatEye;
            if ((watch - Pawn.Location).SizeSquared() > 100f * 100f) LookAt(watch, ref plan);
            return;
        }

        // Run unless the follower requires a crouch to fit through its escape route.
        plan.Crouched = false;
        if (!MoveTo(_hideSpot, now, ref plan, sneak: false, stealth: Difficulty.Stealth * 0.5f, WayCost(1f)))
        {
            plan.Crouched = true;
        }
    }

    /// <summary>The eyes to hide from: the threat first, then the other mercs believed near who can act.</summary>
    private void CollectEyes(FVector threatEye)
    {
        _hideEyes[0] = threatEye;
        _hideEyeCount = 1;
        float now = World.Now;
        foreach (AiContact c in Bot.Memory.Contacts)
        {
            if (_hideEyeCount == MaxHideEyes) return;
            if (ReferenceEquals(c.Pawn, _threat) || c.Confidence < 0.3f || DisabledFor(c.Pawn, now) > 2f ||
                (c.Position - Pawn.Location).SizeSquared() > 2500f * 2500f || (c.BelievedEye - threatEye).SizeSquared() < 50f * 50f) continue;
            _hideEyes[_hideEyeCount++] = c.BelievedEye;
        }
    }

    /// <summary>
    /// The best spot within 900 uu the spy can walk to: out of the line of every merc he knows of, dark, away from the
    /// threat, above it, and with more than one way out. Null while the sweep it reads is under way.
    /// </summary>
    private FVector? FindHideSpot(FVector threatEye)
    {
        NavGraph g = Follower.Graph;
        if (ReachableAround(900f, SpyAiK.HideSpotCost) is not { } nodes)
        {
            return null;
        }

        FVector best = Feet;
        float bestScore = float.MaxValue;
        int stride = Math.Max(1, nodes.Count / 48);
        FVector? near = _ambush && World.Now < _awayUntil ? _leftTerminal?.Location : null;
        for (int i = 0; i < nodes.Count; i += stride)
        {
            FVector floor = g.Node(nodes[i]).Floor;
            float light = (g.HasLight ? SvmMath.Max(0f, g.LightOf(nodes[i])) : 0.3f) + World.FlareLight(floor);
            float away = (floor - threatEye).Size();
            float score = light * 2f - away / 1500f + (floor - Pawn.Location).Size() / 1200f;
            // People look along the level: a spot well above them is found last.
            if (floor.Z - threatEye.Z > SpyAiK.HideAbove) score -= 0.3f;
            // Waiting for him by the terminal: near enough to reach his back.
            if (near is { } terminal) score += SvmMath.Max(0f, (floor - terminal).Size() - SpyAiK.AmbushRange) / 300f + (away / 1500f);
            if (score >= bestScore) continue;
            var body = floor + new FVector(0f, 0f, 60f);
            if (World.LineOpen(threatEye, body)) score += 3f;
            for (int e = 1; e < _hideEyeCount && score < bestScore; e++)
                if (World.LineOpen(_hideEyes[e], body)) score += 1.5f;
            if (score < bestScore && DeadEnd(body)) score += SpyAiK.DeadEndCost * Difficulty.Stealth;
            if (score < bestScore)
            {
                bestScore = score;
                best = floor;
            }
        }

        return best;
    }

    /// <summary>At most one of four ways from here is open: a merc who comes in has the spy cornered.</summary>
    private bool DeadEnd(FVector at)
    {
        int open = 0;
        for (int i = 0; i < 4; i++)
        {
            FVector way = new FRotator(0, 8192 + (i * 16384), 0).Vector();
            if (World.LineOpen(at, at + (way * SpyAiK.WayOutLength)) && ++open > 1) return false;
        }

        return true;
    }

    /// <summary>
    /// A near floor with a straight clear walk to it, away from the threat and out of its line when there is one. Needs
    /// no sweep of the graph.
    /// </summary>
    private FVector? StepAway(FVector threatEye)
    {
        NavGraph g = Follower.Graph;
        List<int> nodes = NodesAround(Pawn.Location, SpyAiK.StepAwayRange);
        FVector? best = null;
        FVector feet = Feet;
        float bestScore = float.MaxValue;
        int stride = Math.Max(1, nodes.Count / 24);
        for (int i = 0; i < nodes.Count; i += stride)
        {
            FVector floor = g.Node(nodes[i]).Floor;
            if (MathF.Abs(floor.Z - feet.Z) > 60f || (floor - feet).SizeSquared() < 100f * 100f) continue;
            float score = -(floor - threatEye).Size() / 400f + (World.LineOpen(threatEye, floor + new FVector(0f, 0f, 60f)) ? 2f : 0f);
            if (score < bestScore && Follower.Clear(feet, floor, crouched: true))
            {
                bestScore = score;
                best = floor;
            }
        }

        return best;
    }
}
