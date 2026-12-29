using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Game.AI;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>What makes one bot's round differ from the next (docs/AI.md, "Variety"), and that a seed still repeats.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class AiTasteTests
{
    [Fact]
    public void ATasteIsBoundedSmoothAndItsOwn()
    {
        var one = new AiTaste(1);
        var two = new AiTaste(2);
        float differs = 0f;
        for (int i = 0; i < 400; i++)
        {
            var p = new FVector(i * 37f - 7000f, i * 91f - 9000f, i * 3f);
            Assert.InRange(one.OfPlace(p, 110f), 0f, 1f);
            Assert.InRange(one.Of(i), 0f, 1f);
            Assert.Equal(one.At(p, 600f), new AiTaste(1).At(p, 600f));
            Assert.InRange(MathF.Abs(one.At(p, 600f) - one.At(p + new FVector(32f, 0f, 0f), 600f)), 0f, 0.15f);
            Assert.InRange(one.RouteCost(p, 32f, SpyAiK.RouteTaste), 0f, 32f * SpyAiK.RouteTaste);
            differs += MathF.Abs(one.At(p, 600f) - two.At(p, 600f));
        }

        Assert.True(differs / 400f > 0.1f, $"Two tastes differ by {differs / 400f} on average.");
    }

    private static uint[] Tastes(ulong seed)
    {
        using BotScene s = BotScene.Start(spies: 2, mercs: 2, seed: seed);
        return s.Spies.Concat(s.Mercs).Select(b => b.Taste.Seed).ToArray();
    }

    [Fact]
    public void EveryBotAndRoundHasItsTasteAndASeedRepeatsIt()
    {
        uint[] first = Tastes(9), again = Tastes(9), other = Tastes(10);
        Assert.Equal(first, again);
        Assert.Equal(8, first.Concat(other).Distinct().Count());
    }

    /// <summary>On a long way to an objective most spies leave the direct one, and they still get there.</summary>
    [Theory]
    [InlineData("MuseE")]
    public void SpiesGoRoundAndStillArrive(string map)
    {
        int round = 0, working = 0;
        for (ulong seed = 9; seed < 12; seed++)
        {
            using BotScene s = BotScene.Start(spies: 2, mercs: 1, map: map, seed: seed);
            foreach (AiController spy in s.Spies) spy.Held = false;
            var brains = s.Spies.Select(b => (SpyAi)b.Brain!).ToList();
            if (s.Until(() => brains.Any(b => b.AtTerminal), 60f)) working++;
            round += brains.Sum(b => b.SideRoutes);
        }

        Assert.True(round >= 2, $"{round} ways went round in three rounds.");
        Assert.True(working >= 2, $"A spy got to a terminal in {working} of three rounds.");
    }

    private static FVector? Mine(BotScene s)
    {
        foreach (SBase.SMines mine in s.World.Level.DynamicActors<SBase.SMines>()) return mine.Location;
        return null;
    }

    /// <summary>
    /// Among walls that serve, a merc's mines go to others from round to round, and none costs him more than the
    /// margin. TestBox is small: a handful of walls stand about its terminals.
    /// </summary>
    [Fact]
    public void AMercsMinesMoveFromRoundToRoundWithinTheMargin()
    {
        var spots = new HashSet<(int, int)>();
        for (ulong seed = 9; seed < 15; seed++)
        {
            using BotScene s = BotScene.Start(seed: seed);
            s.Merc.Held = false;
            s.Until(() => Mine(s) is not null, 40f);
            if (s.MercBrain.TrapPicks == 0) continue;
            Assert.InRange(s.MercBrain.TrapScoreLoss / s.MercBrain.TrapPicks, 0f, 420f);
            if (Mine(s) is { } at) spots.Add(((int)MathF.Floor(at.X / 120f), (int)MathF.Floor(at.Y / 120f)));
        }

        Assert.True(spots.Count >= 3, $"Six rounds, mines at {spots.Count} spots only.");
    }
}
