using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using OpenScct.Net;
using OpenScct.Server;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Bots of one side looking after each other: healing in play, and sharing gadget charges through the Use menu.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class TeamSupportTests(ITestOutputHelper output)
{
    /// <summary>Both spies play: the hurt one has his own way to go, and is healed all the same.</summary>
    [Theory]
    [InlineData(true, 6UL)]
    [InlineData(true, 4UL)]
    [InlineData(true, 5UL)]
    [InlineData(false, 3UL)]
    [InlineData(false, 4UL)]
    [InlineData(false, 5UL)]
    public void AHurtMateIsHealedWhileBothPlay(bool spies, ulong seed)
    {
        using BotScene scene = BotScene.Start(spies ? 2 : 1, spies ? 1 : 2, AiDifficulty.For(AiSkill.Hard), seed);
        AiController hurt = spies ? scene.Spies[0] : scene.Mercs[0], helper = spies ? scene.Spies[1] : scene.Mercs[1];
        int full = SHealMateInteraction.DefaultHealth(hurt.Pawn!);
        hurt.Pawn!.Health = full * 2 / 5;
        scene.Release(hurt, helper);
        bool healed = scene.Until(() => hurt.Pawn is { } p && p.Health >= full || hurt.Pawn is null, 60f);
        scene.Step(0.5f);
        output.WriteLine($"after {scene.Now:F1} s: {hurt.Pawn?.Health}/{full}, helper {helper.Status}, hurt {hurt.Status}, held {hurt.TeamPlay.HeldTicks}");
        Assert.True(healed && hurt.Pawn?.Health >= full, $"{hurt.Pawn?.Health}/{full}: {helper.Status} | {hurt.Status}");
        Assert.True(helper.TeamPlay.Done[(int)TeamGoal.Heal] > 0, "somebody else healed him");
    }

    /// <summary>A spy who has just been hit neither heals his mate nor waits for him.</summary>
    [Fact]
    public void AHuntedSpyStopsForNobody()
    {
        using BotScene scene = BotScene.Start(2, 1, AiDifficulty.For(AiSkill.Hard), 4);
        AiController hurt = scene.Spies[0], helper = scene.Spies[1];
        hurt.Pawn!.Health = SHealMateInteraction.DefaultHealth(hurt.Pawn) * 2 / 5;
        scene.Release(hurt, helper);
        Assert.True(scene.Until(() => helper.TeamPlay.Goal == TeamGoal.Heal, 40f), helper.Status);
        helper.Pawn!.Health -= 10;
        scene.Step(0.3f);
        scene.Step(1f, () => Assert.True(helper.TeamPlay.Goal == TeamGoal.None, helper.Status));
    }

    /// <summary>A spy at a terminal ends his hack first, however hurt the mate beside him is.</summary>
    [Fact]
    public void ASpyDoesNotLeaveHisHackForAHurtMate()
    {
        using BotScene scene = BotScene.Start(2, 1, AiDifficulty.For(AiSkill.Hard), 10);
        scene.Release(scene.Spies[0], scene.Spies[1]);
        static bool AtWork(AiController bot) => bot.Brain is SpyAi { Goal: SpyAi.GHack, AtTerminal: true };
        Assert.True(scene.Until(() => scene.Spies.Any(AtWork), 90f), scene.Spies[0].Status + " / " + scene.Spies[1].Status);
        AiController hacker = scene.Spies.First(AtWork);
        AiController hurt = scene.Spies.First(s => !ReferenceEquals(s, hacker));
        hurt.Held = true;
        FVector at = NavFollower.Feet(hacker.Pawn!);
        var near = new List<int>();
        scene.World.SpyNav.NodesNear(at, 420f, near);
        int spot = near.First(n => scene.World.SpyNav.Node(n).Standing && (scene.World.SpyNav.Node(n).Floor - at).Size() > 200f &&
            MathF.Abs(scene.World.SpyNav.Node(n).Floor.Z - at.Z) < 20f);
        Assert.True(scene.Put(hurt, scene.World.SpyNav.Node(spot).Floor, 0));
        hurt.Pawn!.bSpyBulletOn = true;
        int ticks = 0;
        while (AtWork(hacker))
        {
            Assert.True(hacker.TeamPlay.Goal == TeamGoal.None, hacker.Status);
            scene.Match.Step();
            ticks++;
        }

        output.WriteLine($"{ticks} ticks, {hacker.Status}");
        Assert.True(ticks > Sim.Hz, $"{ticks} ticks");
    }

    [Theory]
    [InlineData(6UL)]
    [InlineData(7UL)]
    public void AMercGivesAChargeToAMateWhoHasNone(ulong seed)
    {
        using BotScene scene = BotScene.Start(1, 2, AiDifficulty.For(AiSkill.Hard), seed);
        SGadFragGrenade mine = Frag(scene.Mercs[0]), his = Frag(scene.Mercs[1]);
        his.Charge = 0;
        int before = mine.Charge;
        Assert.True(before >= 2, $"frags {before}");
        // Their mines are down and there is nothing else to do.
        scene.Release([.. scene.Mercs]);
        bool given = scene.Until(() => his.Charge > 0, 60f);
        output.WriteLine($"{scene.Mercs[0].Status}\n{scene.Mercs[1].Status}");
        Assert.True(given, $"mine {mine.Charge} his {his.Charge}: {scene.Mercs[0].Status} | {scene.Mercs[1].Status}");
        Assert.Equal(before - 1, mine.Charge);
        scene.Step(5f);
        Assert.Equal(1, his.Charge);
    }

    [Fact]
    public void AMercRefillsFromAMatesBackPack()
    {
        using BotScene scene = BotScene.Start(1, 2, AiDifficulty.For(AiSkill.Hard), 8);
        SBasePawn me = scene.Mercs[0].Pawn!, mate = scene.Mercs[1].Pawn!;
        SGadFragGrenade mine = Frag(scene.Mercs[0]);
        // Neither has a frag left, so nothing can be given; the mate's pack holds one for him.
        mine.Charge = 0;
        Frag(scene.Mercs[1]).Charge = 0;
        int slot = 0;
        for (SGadget? g = me.MyGadget; !ReferenceEquals(g, mine); g = g!.MyGadget)
            if (SBackPackInteraction.Refillable(g!)) slot++;
        mate.aBackPackOwner_A = me;
        mate.aNbChargesGad_Mate_A0 = slot == 0 ? 1 : 0;
        mate.aNbChargesGad_Mate_A1 = slot == 1 ? 1 : 0;
        mate.aNbChargesGad_Mate_A2 = slot == 2 ? 1 : 0;
        mate.aNbChargesGad_Mate_A3 = slot == 3 ? 1 : 0;
        scene.Release([.. scene.Mercs]);
        Assert.True(scene.Until(() => mine.Charge > 0, 60f), $"slot {slot}: {scene.Mercs[0].Status} | {scene.Mercs[1].Status}");
        Assert.True(scene.Until(() => scene.Mercs[0].TeamPlay.Done[(int)TeamGoal.Refill] == 1, 5f), scene.Mercs[0].Status);
        Assert.Equal(1, mine.Charge);
    }

    private static SGadFragGrenade Frag(AiController bot)
    {
        for (SGadget? g = bot.Pawn!.MyGadget; g is not null; g = g.MyGadget)
            if (g is SGadFragGrenade frag) return frag;
        throw new InvalidOperationException("no frags");
    }
}
