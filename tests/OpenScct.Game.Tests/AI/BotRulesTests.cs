using System;
using System.Collections.Generic;
using System.Linq;
using OpenScct.Core;
using OpenScct.Core.Engine;
using OpenScct.Game.AI;
using OpenScct.Game.SBase;
using Xunit;

namespace OpenScct.Game.Tests.AI;

/// <summary>Bots under a host's Alternate Mode rules: gadget restrictions and ability switches.</summary>
[Collection(AiMatchCollection.Name)]
public sealed class BotRulesTests
{
    private static Action<GameReplicationInfo> MercGadgets(params int[] options) => gri =>
        ((STeamInfo)gri.Teams[1]!).bDisallowedInv = (byte)options.Aggregate(0, (mask, o) => mask | 1 << o);

    private static List<string> Gear(SBasePawn pawn)
    {
        var names = new List<string>();
        for (SGadget? g = pawn.MyGadget; g is not null; g = g.MyGadget)
        {
            if (g is not SGadTorche && g is not SGadTorcheLaser) names.Add(g.GetType().Name);
        }

        return names;
    }

    /// <summary>Tasers only: the merc carries one, stuns a spy who comes near and the spy does not outlive it.</summary>
    [Theory]
    [InlineData("TestBox")]
    [InlineData("FAC05")]
    [InlineData("BNK11")]
    public void AMercLeftWithATaserUsesIt(string map)
    {
        int stunned = 0, killed = 0, shots = 0;
        var lines = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            using BotScene s = BotScene.Start(map: map, seed: 20 + (ulong)i, rules: MercGadgets(6));
            Assert.Equal(["SGadTazerLauncher"], Gear(s.Merc.Pawn!));
            Assert.True(s.Pair(180f, 300f, i));
            s.Seen();
            s.Release(s.Merc);
            SBasePawn spy = s.Spy.Pawn!;
            bool stun = false;
            s.Until(() => (stun |= spy.bStickyShocking) && spy.Health <= 0, 6f);
            shots += s.MercBrain.TaserShots;
            if (stun) stunned++;
            if (spy.Health <= 0) killed++;
            lines.Add($"{map} {i}: shots {s.MercBrain.TaserShots}, stunned {stun}, spy health {spy.Health}");
        }

        AiTestKit.SaveReport($"merc-taser-{map}", string.Join('\n', lines));
        Assert.True(stunned >= 4 && killed >= 5, string.Join('\n', lines));
    }

    [Fact]
    public void ATaserIsNotFiredThroughATeamMate()
    {
        using BotScene s = BotScene.Start(mercs: 2, rules: MercGadgets(6));
        Assert.True(s.Pair(170f, 230f, 1));
        SBasePawn merc = s.Merc.Pawn!, spy = s.Spy.Pawn!, mate = s.Mercs[1].Pawn!;
        FVector to = (spy.Location - merc.Location).SafeNormal(), side = new(-to.Y, to.X, 0f);
        Assert.True(mate.SetLocation(merc.Location + (to * 95f) + (side * 72f)));
        s.Seen();
        s.Release(s.Merc);
        bool mateHit = false;
        s.Step(3f, () => mateHit |= mate.bStickyShocking);
        Assert.False(mateHit);
    }

    /// <summary>A gadget that ran out comes back from the back pack.</summary>
    [Fact]
    public void AMercWithABackPackRefillsAnEmptyGadget()
    {
        using BotScene s = BotScene.Start(rules: MercGadgets(0, 1, 4, 5));
        Assert.Contains("SGadBackPack", Gear(s.Merc.Pawn!));
        s.Step(1f);
        SGadFragGrenade? frag = null;
        for (SGadget? g = s.Merc.Pawn!.MyGadget; g is not null; g = g.MyGadget) frag ??= g as SGadFragGrenade;
        frag!.Charge = 0;
        s.Release(s.Merc);
        Assert.True(s.Until(() => frag.Charge > 0, 30f), "no refill");
        Assert.Equal(1, s.MercBrain.Refills);
    }

    /// <summary>With every ability off a merc never gets one going and still fights with what he has.</summary>
    [Theory]
    [InlineData("TestBox")]
    [InlineData("FAC05")]
    public void ForbiddenAbilitiesAreNotTried(string map)
    {
        var asked = new List<string>();
        using BotScene s = BotScene.Start(map: map, rules: gri =>
        {
            gri.bAvlb_MERC_Berserk = gri.bAvlb_MERC_Charge = gri.bAvlb_MERC_Elbow = gri.bAvlb_MERC_EMFVision = false;
            gri.bAvlb_MERC_Laser = gri.bAvlb_MERC_MotiontrackingVision = gri.bAvlb_MERC_Torche = false;
            gri.bAvlb_SPY_Grab = gri.bAvlb_SPY_NightVision = gri.bAvlb_SPY_ThermalVision = false;
        });
        s.Release(s.Merc, s.Spy);
        s.Step(60f, () =>
        {
            foreach (AiController bot in new[] { s.Merc, s.Spy })
            {
                AiInput input = bot.LastInput;
                foreach (AiCommand c in new[] { input.Command1, input.Command2 })
                {
                    if (c is AiCommand.SwitchHeadset or AiCommand.GadTorcheSwitch or AiCommand.GadLaserSwitch) asked.Add($"{s.Now:F1} {c}");
                }
            }
        });
        Assert.Empty(asked);
        Assert.Equal(0, s.MercBrain.CloseStrikes);
    }
}
