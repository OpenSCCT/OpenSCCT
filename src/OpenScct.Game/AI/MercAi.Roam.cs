using System;
using System.Collections.Generic;
using OpenScct.Core;

namespace OpenScct.Game.AI;

// Merc Deathmatch: there is nothing to guard. With no rival to go after, the merc walks the map from one end to another,
// looks round at each stop, and is drawn off by what he sees and hears as ever.
public sealed partial class MercAi
{
    /// <summary>A stop is at least this far to walk (uu).</summary>
    private const float RoamMinWalk = 1200f;

    /// <summary>How many of the last stops he remembers, and places looked at for each pick.</summary>
    private const int RoamMemory = 6, RoamDraws = 24;

    private readonly List<FVector> _roamed = new(RoamMemory + 1);
    private FVector? _roamTo;
    private float _roamGiveUpAt;
    private float _roamLookUntil = -1f;

    private void Roam(float now, ref AiPlan plan)
    {
        if (now < _roamLookUntil)
        {
            LookRound(now, ref plan, Pawn.Location + Pawn.Rotation.Vector() * 500f);
            return;
        }

        if (_roamTo is { } reached && NavFollower.Horizontal(Feet - reached) < 80f && MathF.Abs(Feet.Z - reached.Z) < 100f)
        {
            PostsReached++;
            _roamTo = null;
            _roamLookUntil = now + (1f + Bot.Random.FRand() * 1.5f) * Bot.Personality.Tempo * Traits.Factor(AiTrait.Holding);
            _lookAt = now;
            return;
        }

        if (_roamTo is null || now > _roamGiveUpAt) PickRoam(now);
        if (_roamTo is { } to && !MoveTo(to, now, ref plan, sneak: false)) _roamGiveUpAt = MathF.Min(_roamGiveUpAt, now + 1f);
    }

    /// <summary>The next stop: of some places drawn at random, the one farthest from where he has been lately.</summary>
    private void PickRoam(float now)
    {
        // The sweep is under way: the pick is made when it ends.
        if (WholeGraphCosts() is not { } costs) return;
        NavGraph graph = Follower.Graph;
        FVector? best = null;
        float bestScore = float.MinValue, walk = 0f;
        for (int i = 0; i < RoamDraws; i++)
        {
            int node = Bot.Random.Rand(graph.NodeCount);
            if (!float.IsFinite(costs[node]) || !graph.Node(node).Standing) continue;
            FVector floor = graph.Node(node).Floor;
            float score = MathF.Min(costs[node], RoamMinWalk) * 2f + World.Patrol.Interest(floor) * 180f * Bot.Personality.Curiosity;
            float fresh = 3000f;
            foreach (FVector been in _roamed) fresh = MathF.Min(fresh, (been - floor).Size());
            score += fresh;
            if (score <= bestScore) continue;
            bestScore = score;
            best = floor;
            walk = costs[node];
        }

        if (best is not { } to)
        {
            _roamGiveUpAt = now + 1f;
            return;
        }

        _roamTo = to;
        _roamGiveUpAt = now + 20f + walk / 100f;
        _roamed.Add(to);
        if (_roamed.Count > RoamMemory) _roamed.RemoveAt(0);
        _guardTorch = Bot.Random.FRand() < Difficulty.GadgetUse;
        _guardMotion = !_guardTorch && Bot.Random.FRand() < Difficulty.GadgetUse * Traits.Factor(AiTrait.Vision);
    }
}
